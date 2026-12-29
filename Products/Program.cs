using System.Diagnostics;
using System.Security.Claims;
using Azure.Identity;
using Elastic.Ingest.Elasticsearch;
using Elastic.Ingest.Elasticsearch.DataStreams;
using Elastic.Serilog.Sinks;
using Elastic.Transport;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.OData;
using Microsoft.Extensions.Azure;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.OData.ModelBuilder;
using MongoDB.Driver;
using MongoDB.Driver.Core.Extensions.DiagnosticSources;
using OpenTelemetry.Instrumentation.AspNetCore;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Products;
using Products.Authorization;
using Products.Extensions;
using Products.HealthChecks;
using Products.HostedServices;
using Products.Logging;
using Products.Models;
using Products.OpenApi;
using Serilog;

Log.Logger = new LoggerConfiguration().WriteTo.Console().CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);
    var mongoClientSettings = new MongoClientSettings();
    string mongoDatabaseName = builder.Configuration.GetRequired<string>(MongoSettingKeys.DatabaseName),
        mongoServerHost = builder.Configuration.GetRequired<string>(MongoSettingKeys.ServerHost);
    var mongoServerPort = builder.Configuration.GetRequired<int>(MongoSettingKeys.ServerPort);
    var mongoUseTls = builder.Configuration.GetRequired<bool>(MongoSettingKeys.UseTls);
    var oidcAuthority = builder.Configuration.GetRequired<Uri>(SettingKeys.OidcAuthority);
    string mongoDbUsername = builder.Configuration.GetRequired<string>(MongoSettingKeys.Username),
        mongoDbPassword = builder.Configuration.GetRequired<string>(MongoSettingKeys.Password);
    if (builder.Environment.IsProduction())
    {
        var defaultAzureCredentialOptionsSection = builder.Configuration.GetRequiredSection(nameof(DefaultAzureCredentialOptions));
        var defaultAzureCredentialOptions = defaultAzureCredentialOptionsSection.Get<DefaultAzureCredentialOptions>() ?? throw new InvalidOperationException($"Invalid '{nameof(DefaultAzureCredentialOptions)}' section.");
        var tokenCredential = new DefaultAzureCredential(defaultAzureCredentialOptions);
        Uri blobUri = builder.Configuration.GetRequired<Uri>(SettingKeys.BlobUri),
            dataProtectionKeyIdentifier = builder.Configuration.GetRequired<Uri>(SettingKeys.DataProtectionKeyIdentifier),
            elasticsearchNode = builder.Configuration.GetRequired<Uri>(SettingKeys.ElasticsearchNode);
        var applicationName = builder.Configuration.GetRequired<string>(SettingKeys.WebsiteSiteName);
        mongoClientSettings.ApplicationName = applicationName;
        mongoClientSettings.ClusterConfigurator = cb => cb.Subscribe(new DiagnosticsActivityEventSubscriber());
        builder.Services.Configure<AspNetCoreTraceInstrumentationOptions>(options =>
            options.Filter = context => !context.Request.Path.StartsWithSegments(HostingConstants.HealthRoute, StringComparison.OrdinalIgnoreCase));
        builder.Logging.AddOpenTelemetry(openTelemetryLoggerOptions =>
        {
            openTelemetryLoggerOptions.IncludeFormattedMessage = true;
            openTelemetryLoggerOptions.IncludeScopes = true;
        });
        var elasticsearchUsername = builder.Configuration.GetRequired<string>(SettingKeys.ElasticsearchUsername);
        var elasticsearchPassword = builder.Configuration.GetRequired<string>(SettingKeys.ElasticsearchPassword);
        builder.Services
            .AddSerilog((serviceProvider, loggerConfiguration) => loggerConfiguration
                .ReadFrom.Configuration(builder.Configuration)
                .ReadFrom.Services(serviceProvider)
                .Enrich.WithProperty(nameof(IHostEnvironment.ApplicationName), applicationName)
                .WriteTo.Elasticsearch(
                    [elasticsearchNode],
                    elasticsearchSinkOptions =>
                    {
                        elasticsearchSinkOptions.DataStream = new DataStreamName(HostingConstants.LogDataStreamType, HostingConstants.LogDataStreamDataset, nameof(Products));
                        elasticsearchSinkOptions.BootstrapMethod = BootstrapMethod.Failure;
                        elasticsearchSinkOptions.TextFormatting.MapCustom = (ecsDocument, _) =>
                        {
                            ecsDocument.Service ??= new Elastic.CommonSchema.Service();
                            ecsDocument.Service.Name = applicationName;
                            return ecsDocument;
                        };
                    },
                    transportConfiguration =>
                    {
                        var header = new BasicAuthentication(elasticsearchUsername, elasticsearchPassword);
                        transportConfiguration.Authentication(header);
                    }))
            .AddOpenTelemetry()
            .ConfigureResource(resourceBuilder => resourceBuilder
                .AddService(applicationName, null, typeof(Program).Assembly.GetName().Version?.ToString() ?? HostingConstants.UnversionedAssembly)
                .AddAttributes(new Dictionary<string, object>
                {
                    [HostingConstants.DeploymentEnvironmentAttribute] = builder.Environment.EnvironmentName.ToLowerInvariant()
                }))
            .WithMetrics(meterProviderBuilder => meterProviderBuilder
                .AddMeter(HostingConstants.HostingMeterName)
                .AddMeter(Telemetry.Metrics.MeterName)
                .AddRuntimeInstrumentation()
                .AddOtlpExporter(o => o.Endpoint = new Uri(builder.Configuration.GetRequired<string>(SettingKeys.AlloyEndpoint))))
            .WithTracing(tracerProviderBuilder => tracerProviderBuilder
                .SetSampler(new AlwaysOnSampler())
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddSource(HostingConstants.MongoActivitySourceName)
                .AddOtlpExporter(o => o.Endpoint = new Uri(builder.Configuration.GetRequired<string>(SettingKeys.AlloyEndpoint))))
            .Services
            .AddDataProtection()
            .SetApplicationName(applicationName)
            .PersistKeysToAzureBlobStorage(blobUri, tokenCredential)
            .ProtectKeysWithAzureKeyVault(dataProtectionKeyIdentifier, tokenCredential).Services
            .AddAzureClientsCore(true);
    }
    else
    {
        builder.Services
            .AddSerilog((serviceProvider, loggerConfiguration) => loggerConfiguration
                .ReadFrom.Configuration(builder.Configuration)
                .ReadFrom.Services(serviceProvider))
            .AddDataProtection()
            .UseEphemeralDataProtectionProvider();
    }

    builder.Services.AddOpenApi(openApiOptions =>
    {
        openApiOptions.AddDocumentTransformer<ODataQueryParameterTransformer>();
    });

    var mongoInternalIdentity = new MongoInternalIdentity(mongoDatabaseName, mongoDbUsername);
    var passwordEvidence = new PasswordEvidence(mongoDbPassword);
    mongoClientSettings.Credential = new MongoCredential(HostingConstants.MongoCredentialMechanism, mongoInternalIdentity, passwordEvidence);
    mongoClientSettings.Server = new MongoServerAddress(mongoServerHost, mongoServerPort);
    mongoClientSettings.UseTls = mongoUseTls;
    var mongoClient = new MongoClient(mongoClientSettings);
    builder.Services.AddSingleton<IMongoClient>(mongoClient);
    var mongoDatabase = mongoClient.GetDatabase(mongoDatabaseName);
    builder.Services.AddSingleton(mongoDatabase);
    CatalogProductClassMap.Register();
    InventoryItemClassMap.Register();
    var telemetryOptions = builder.Configuration.GetRequiredSection(nameof(TelemetryOptions)).Get<TelemetryOptions>() ?? throw new InvalidOperationException($"Invalid '{nameof(TelemetryOptions)}' section.");
    builder.Services.AddSingleton(Options.Create(telemetryOptions));
    builder.Services.AddSingleton<Telemetry>();
    builder.Services.AddHostedService<CatalogProductIndexInitializer>();
    builder.Services.AddHostedService<InventoryItemIndexInitializer>();
    builder.Services.AddControllers().AddOData(oDataOptions =>
    {
        var modelBuilder = new ODataConventionModelBuilder();
        modelBuilder.EntitySet<CatalogProduct>(CatalogProduct.EntitySetName);
        modelBuilder.EntitySet<InventoryItem>(InventoryItem.EntitySetName);
        modelBuilder.EntityType<CatalogProduct>().Ignore(c => c.MatchKey);
        modelBuilder.Ignore<AddToInventoryRequest>();
        modelBuilder.Ignore<CreateCatalogProductRequest>();
        modelBuilder.Ignore<CreateInventoryItemRequest>();
        var model = modelBuilder.GetEdmModel();
        oDataOptions.Select();
        oDataOptions.Filter();
        oDataOptions.OrderBy();
        oDataOptions.Expand();
        oDataOptions.Count();
        oDataOptions.SetMaxTop(HostingConstants.LargestODataPage);
        oDataOptions.AddRouteComponents(HostingConstants.ODataRoute, model);
    }).Services
        .AddEndpointsApiExplorer()
        .AddHealthChecks()
        .AddCheck<MongoDbHealthCheck>(MongoDbHealthCheck.Name, tags: [MongoDbHealthCheck.Tag]).Services
        .AddAuthentication()
        .AddJwtBearer(jwtBearerOptions =>
        {
            jwtBearerOptions.Authority = oidcAuthority.ToString();
            jwtBearerOptions.TokenValidationParameters.ValidateAudience = false;
            jwtBearerOptions.MapInboundClaims = false;
        }).Services
        .AddAuthorizationBuilder()
        .AddPolicy(nameof(Products), policy =>
        {
            policy.RequireAuthenticatedUser();
            policy.RequireClaim(OpenIdConnectParameterNames.Scope, ProductClaims.ProductsScope);
        }).Services
        .Configure<ForwardedHeadersOptions>(forwardedHeadersOptions =>
        {
            forwardedHeadersOptions.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            forwardedHeadersOptions.KnownIPNetworks.Clear();
            forwardedHeadersOptions.KnownProxies.Clear();
        });

    var app = builder.Build();
    app.UseForwardedHeaders();
    app.UseSerilogRequestLogging(options =>
    {
        options.GetLevel = RequestLogLevel.Of;
        options.EnrichDiagnosticContext = (diagnosticContext, _) =>
        {
            if (Activity.Current is null)
            {
                return;
            }

            diagnosticContext.Set(nameof(Activity.TraceId), Activity.Current.TraceId.ToString());
            diagnosticContext.Set(nameof(Activity.SpanId), Activity.Current.SpanId.ToString());
        };
    });
    if (app.Environment.IsDevelopment())
    {
        app.UseDeveloperExceptionPage();
        app.UseODataRouteDebug();
    }
    else
    {
        app.UseHsts();
    }

    app.UseHttpsRedirection();
    app.UseAuthentication();
    app.Use((ctx, next) =>
    {
        CallerTrace.Tag(Activity.Current, ctx.User);
        return next(ctx);
    });
    app.UseAuthorization();
    app.Use((ctx, next) =>
    {
        if (ctx.User.Identity?.IsAuthenticated != true)
        {
            return next(ctx);
        }

        using (Serilog.Context.LogContext.PushProperty(HostingConstants.UserIdLogProperty, ctx.User.FindFirstValue(JwtRegisteredClaimNames.Sub)))
        using (Serilog.Context.LogContext.PushProperty(HostingConstants.UserEmailLogProperty, ctx.User.FindFirstValue(JwtRegisteredClaimNames.Email)))
        {
            return next(ctx);
        }
    });
    app.MapOpenApi();
    app.MapHealthChecks(HostingConstants.HealthRoute).DisableHttpMetrics();
    app.MapControllers();
    await app.RunAsync();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    Log.Fatal(ex, HostingConstants.TerminatedUnexpectedly);
}
finally
{
    await Log.CloseAndFlushAsync();
}

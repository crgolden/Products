namespace Products.OpenApi;

using System.Net.Http;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using Products.Models;
using static System.Net.Mime.MediaTypeNames;

public class ODataQueryParameterTransformer : IOpenApiDocumentTransformer
{
    internal const string CatalogProductsPath = "/odata/CatalogProducts";

    internal const string InventoryItemsPath = "/odata/InventoryItems";

    internal const string AddToInventoryPath = "/inventory/items";

    internal const string RetiredProductsPath = "/odata/Products";

    internal const string BearerSecuritySchemeName = "Bearer";

    internal const string BearerSchemeValue = "bearer";

    internal const string BearerTokenFormat = "JWT";

    internal const string FilterQueryOption = "$filter";

    internal const string SelectQueryOption = "$select";

    internal const string OrderByQueryOption = "$orderby";

    internal const string TopQueryOption = "$top";

    internal const string SkipQueryOption = "$skip";

    internal const string CountQueryOption = "$count";

    internal const string ExpandQueryOption = "$expand";

    internal const string OkStatusCode = "200";

    internal const string CollectionValueProperty = "value";

    internal const string UuidFormat = "uuid";

    internal const string DateTimeFormat = "date-time";

    internal const string DecimalFormat = "decimal";

    internal const string UriFormat = "uri";

    internal static readonly string[] ListQueryOptions =
    [
        FilterQueryOption,
        SelectQueryOption,
        OrderByQueryOption,
        TopQueryOption,
        SkipQueryOption,
        CountQueryOption,
        ExpandQueryOption,
    ];

    private const string CreatedStatusCode = "201";

    private const string BadRequestStatusCode = "400";

    private const string UnauthorizedStatusCode = "401";

    private const string OkDescription = "OK";

    private const string CreatedDescription = "Created";

    private const string BadRequestDescription = "Bad Request";

    private const string UnauthorizedDescription = "Unauthorized";

    private const string BearerDescription = "JWT Bearer token issued by the OIDC authority.";

    private const string BrowseCatalogSummary = "Browse the public product catalog (anonymous)";

    private const string ListInventorySummary = "Get the signed-in owner's inventory items";

    private const string AddToInventorySummary =
        "Add an item to the signed-in owner's inventory, creating the catalog product if none matches";

    private static readonly HashSet<OpenApiTagReference> CatalogTags =
    [
        new OpenApiTagReference(CatalogProduct.EntitySetName),
    ];

    private static readonly HashSet<OpenApiTagReference> InventoryTags =
    [
        new OpenApiTagReference(InventoryItem.EntitySetName),
    ];

    private static readonly List<IOpenApiParameter> ListParameters =
    [
        MakeQueryParam(FilterQueryOption, "Filters results using OData filter syntax, e.g. Name eq 'Widget'"),
        MakeQueryParam(SelectQueryOption, "Selects a subset of properties, e.g. Id,Name,Price"),
        MakeQueryParam(OrderByQueryOption, "Orders results, e.g. Price desc"),
        MakeQueryParam(TopQueryOption, "Limits the number of results returned (max 100)"),
        MakeQueryParam(SkipQueryOption, "Skips the specified number of results"),
        MakeQueryParam(CountQueryOption, "Includes a total count of matching results when set to true"),
        MakeQueryParam(ExpandQueryOption, "Expands related entities inline"),
    ];

    public Task TransformAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        EnsureSecurity(document);
        EnsurePaths(document);
        return Task.CompletedTask;
    }

    private static void EnsureSecurity(OpenApiDocument document)
    {
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();

        if (!document.Components.SecuritySchemes.ContainsKey(BearerSecuritySchemeName))
        {
            document.Components.SecuritySchemes[BearerSecuritySchemeName] = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = BearerSchemeValue,
                BearerFormat = BearerTokenFormat,
                Description = BearerDescription,
            };
        }

        document.Security ??= new List<OpenApiSecurityRequirement>();
        if (document.Security.Count == 0)
        {
            document.Security.Add(new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference(BearerSecuritySchemeName)] = new List<string>(),
            });
        }
    }

    private static void EnsurePaths(OpenApiDocument document)
    {
        if (!document.Paths.ContainsKey(CatalogProductsPath))
        {
            document.Paths[CatalogProductsPath] = BuildCatalogListPath();
        }

        if (!document.Paths.ContainsKey(InventoryItemsPath))
        {
            document.Paths[InventoryItemsPath] = BuildInventoryListPath();
        }

        if (!document.Paths.ContainsKey(AddToInventoryPath))
        {
            document.Paths[AddToInventoryPath] = BuildAddToInventoryPath();
        }
    }

    private static OpenApiPathItem BuildCatalogListPath()
    {
        return new OpenApiPathItem
        {
            Operations = new Dictionary<HttpMethod, OpenApiOperation>
            {
                [HttpMethod.Get] = new OpenApiOperation
                {
                    Tags = CatalogTags,
                    Summary = BrowseCatalogSummary,
                    Parameters = new List<IOpenApiParameter>(ListParameters),
                    Security = new List<OpenApiSecurityRequirement>(),
                    Responses = new OpenApiResponses
                    {
                        [OkStatusCode] = JsonResponse(CollectionOf(CatalogProductSchema())),
                    },
                },
            },
        };
    }

    private static OpenApiPathItem BuildInventoryListPath()
    {
        return new OpenApiPathItem
        {
            Operations = new Dictionary<HttpMethod, OpenApiOperation>
            {
                [HttpMethod.Get] = new OpenApiOperation
                {
                    Tags = InventoryTags,
                    Summary = ListInventorySummary,
                    Parameters = new List<IOpenApiParameter>(ListParameters),
                    Responses = new OpenApiResponses
                    {
                        [OkStatusCode] = JsonResponse(CollectionOf(InventoryItemSchema())),
                        [UnauthorizedStatusCode] = new OpenApiResponse { Description = UnauthorizedDescription },
                    },
                },
            },
        };
    }

    private static OpenApiPathItem BuildAddToInventoryPath()
    {
        return new OpenApiPathItem
        {
            Operations = new Dictionary<HttpMethod, OpenApiOperation>
            {
                [HttpMethod.Post] = new OpenApiOperation
                {
                    Tags = InventoryTags,
                    Summary = AddToInventorySummary,
                    RequestBody = JsonBody(AddToInventoryRequestSchema()),
                    Responses = new OpenApiResponses
                    {
                        [CreatedStatusCode] = JsonResponse(InventoryItemSchema(), CreatedDescription),
                        [BadRequestStatusCode] = new OpenApiResponse { Description = BadRequestDescription },
                        [UnauthorizedStatusCode] = new OpenApiResponse { Description = UnauthorizedDescription },
                    },
                },
            },
        };
    }

    private static OpenApiSchema CatalogProductSchema()
    {
        return new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                [SchemaPropertyNames.Id] = new OpenApiSchema { Type = JsonSchemaType.String, Format = UuidFormat },
                [SchemaPropertyNames.Name] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null },
                [SchemaPropertyNames.Brand] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null },
                [SchemaPropertyNames.ModelNumber] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null },
                [SchemaPropertyNames.Category] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null },
                [SchemaPropertyNames.ManualUrl] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null },
                [SchemaPropertyNames.MsrpPrice] = new OpenApiSchema { Type = JsonSchemaType.Number | JsonSchemaType.Null, Format = DecimalFormat },
                [SchemaPropertyNames.CreatedAt] = new OpenApiSchema { Type = JsonSchemaType.String, Format = DateTimeFormat },
                [SchemaPropertyNames.UpdatedAt] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null, Format = DateTimeFormat },
            },
        };
    }

    private static OpenApiSchema InventoryItemSchema()
    {
        return new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                [SchemaPropertyNames.Id] = new OpenApiSchema { Type = JsonSchemaType.String, Format = UuidFormat },
                [SchemaPropertyNames.OwnerId] = new OpenApiSchema { Type = JsonSchemaType.String, Format = UuidFormat, ReadOnly = true },
                [SchemaPropertyNames.CatalogProductId] = new OpenApiSchema { Type = JsonSchemaType.String, Format = UuidFormat },
                [SchemaPropertyNames.SerialNumber] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null },
                [SchemaPropertyNames.PurchaseDate] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null, Format = DateTimeFormat },
                [SchemaPropertyNames.PricePaid] = new OpenApiSchema { Type = JsonSchemaType.Number | JsonSchemaType.Null, Format = DecimalFormat },
                [SchemaPropertyNames.Description] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null },
                [SchemaPropertyNames.CreatedAt] = new OpenApiSchema { Type = JsonSchemaType.String, Format = DateTimeFormat },
                [SchemaPropertyNames.UpdatedAt] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null, Format = DateTimeFormat },
            },
        };
    }

    private static OpenApiSchema AddToInventoryRequestSchema()
    {
        return new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                [SchemaPropertyNames.Name] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null },
                [SchemaPropertyNames.Brand] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null },
                [SchemaPropertyNames.ModelNumber] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null },
                [SchemaPropertyNames.Category] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null },
                [SchemaPropertyNames.ManualUrl] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null, Format = UriFormat },
                [SchemaPropertyNames.MsrpPrice] = new OpenApiSchema { Type = JsonSchemaType.Number | JsonSchemaType.Null, Format = DecimalFormat },
                [SchemaPropertyNames.SerialNumber] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null },
                [SchemaPropertyNames.PurchaseDate] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null, Format = DateTimeFormat },
                [SchemaPropertyNames.PricePaid] = new OpenApiSchema { Type = JsonSchemaType.Number | JsonSchemaType.Null, Format = DecimalFormat },
                [SchemaPropertyNames.Description] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null },
            },
        };
    }

    private static OpenApiSchema CollectionOf(OpenApiSchema itemSchema)
    {
        return new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                [CollectionValueProperty] = new OpenApiSchema { Type = JsonSchemaType.Array, Items = itemSchema },
            },
        };
    }

    private static OpenApiResponse JsonResponse(OpenApiSchema schema, string description = OkDescription)
    {
        return new OpenApiResponse
        {
            Description = description,
            Content = new Dictionary<string, IOpenApiMediaType>
            {
                [Application.Json] = new OpenApiMediaType { Schema = schema },
            },
        };
    }

    private static OpenApiRequestBody JsonBody(OpenApiSchema schema)
    {
        return new OpenApiRequestBody
        {
            Required = true,
            Content = new Dictionary<string, IOpenApiMediaType>
            {
                [Application.Json] = new OpenApiMediaType { Schema = schema },
            },
        };
    }

    private static OpenApiParameter MakeQueryParam(string name, string description)
    {
        return new OpenApiParameter
        {
            Name = name,
            In = ParameterLocation.Query,
            Required = false,
            Description = description,
            Schema = new OpenApiSchema { Type = JsonSchemaType.String },
        };
    }
}

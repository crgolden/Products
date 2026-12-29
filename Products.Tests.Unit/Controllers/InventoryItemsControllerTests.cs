namespace Products.Tests.Unit.Controllers;

using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OData.Deltas;
using Microsoft.AspNetCore.OData.Query;
using Microsoft.AspNetCore.OData.Results;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.OData.ModelBuilder;
using MongoDB.Driver;
using Moq;
using Products.Controllers;
using Products.HostedServices;
using Products.Models;

[Trait("Category", "Unit")]
public class InventoryItemsControllerTests
{
    private const long NothingDeleted = 0;

    private const long OneDeleted = 1;

    private readonly Mock<IMongoCollection<InventoryItem>> _mockCollection;
    private readonly InventoryItemsController _controller;

    public InventoryItemsControllerTests()
    {
        _mockCollection = new Mock<IMongoCollection<InventoryItem>>(MockBehavior.Strict);
        var mockDatabase = new Mock<IMongoDatabase>(MockBehavior.Strict);
        mockDatabase
            .Setup(d => d.GetCollection<InventoryItem>(InventoryItemIndexInitializer.CollectionName, null))
            .Returns(_mockCollection.Object);
        _controller = new InventoryItemsController(mockDatabase.Object);
    }

    [Fact]
    public void Get_ReturnsUnauthorized_WhenThereIsNoSubClaim()
    {
        // Arrange
        _controller.ControllerContext = MakeControllerContext(userId: null);

        // Act
        var result = _controller.Get(EmptyQueryOptions());

        // Assert
        Assert.IsType<UnauthorizedResult>(result.Result);
    }

    [Fact]
    public void Get_ReturnsUnauthorized_WhenTheSubClaimIsNotAGuid()
    {
        // Arrange
        _controller.ControllerContext = MakeControllerContextWithSubject(Generated.NewMalformedGuid());

        // Act
        var result = _controller.Get(EmptyQueryOptions());

        // Assert
        Assert.IsType<UnauthorizedResult>(result.Result);
    }

    [Fact]
    public async Task GetByKey_ReturnsUnauthorized_WhenThereIsNoSubClaim()
    {
        // Arrange
        _controller.ControllerContext = MakeControllerContext(userId: null);
        var itemId = Guid.NewGuid();

        // Act
        var result = await _controller.Get(itemId, TestContext.Current.CancellationToken);

        // Assert
        Assert.IsType<UnauthorizedResult>(result.Result);
    }

    [Fact]
    public async Task Post_StoresTheItemUnderTheCallersOwnerId()
    {
        // Arrange
        var ownerId = Guid.NewGuid();
        var catalogProductId = Guid.NewGuid();
        _controller.ControllerContext = MakeControllerContext(ownerId);
        SetupInsertSucceeds();
        var request = new CreateInventoryItemRequest
        {
            CatalogProductId = catalogProductId,
            SerialNumber = Generated.NewModelNumber(),
        };

        // Act
        var result = await _controller.Post(request, TestContext.Current.CancellationToken);

        // Assert
        var created = Assert.IsType<CreatedODataResult<InventoryItem>>(result);
        Assert.Equal(ownerId, created.Entity.OwnerId);
    }

    [Fact]
    public async Task Post_StoresTheRequestedCatalogProductId()
    {
        // Arrange
        var catalogProductId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        _controller.ControllerContext = MakeControllerContext(ownerId);
        SetupInsertSucceeds();
        var request = new CreateInventoryItemRequest { CatalogProductId = catalogProductId };

        // Act
        var result = await _controller.Post(request, TestContext.Current.CancellationToken);

        // Assert
        var created = Assert.IsType<CreatedODataResult<InventoryItem>>(result);
        Assert.Equal(catalogProductId, created.Entity.CatalogProductId);
    }

    [Fact]
    public async Task Post_ReturnsBadRequestAndStoresNothing_WhenTheCatalogProductIdIsMissing()
    {
        // Arrange
        var ownerId = Guid.NewGuid();
        _controller.ControllerContext = MakeControllerContext(ownerId);
        var request = new CreateInventoryItemRequest { SerialNumber = Generated.NewModelNumber() };

        // Act
        var result = await _controller.Post(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.IsType<BadRequestObjectResult>(result);
        _mockCollection.Verify(
            c => c.InsertOneAsync(
                It.IsAny<InventoryItem>(),
                It.IsAny<InsertOneOptions>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Post_ReturnsUnauthorized_WhenThereIsNoSubClaim()
    {
        // Arrange
        _controller.ControllerContext = MakeControllerContext(userId: null);
        var catalogProductId = Guid.NewGuid();
        var request = new CreateInventoryItemRequest { CatalogProductId = catalogProductId };

        // Act
        var result = await _controller.Post(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.IsType<UnauthorizedResult>(result);
    }

    [Fact]
    public async Task Patch_ReturnsNotFound_WhenTheItemBelongsToAnotherOwner()
    {
        // Arrange
        var signedInOwnerId = Guid.NewGuid();
        _controller.ControllerContext = MakeControllerContext(signedInOwnerId);
        SetupFindReturns([]);
        var itemId = Guid.NewGuid();

        // Act
        var result = await _controller.Patch(
            itemId,
            new Delta<InventoryItem>(),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task Delete_ReturnsNotFound_WhenNothingMatchedTheOwnerScopedFilter()
    {
        // Arrange
        var signedInOwnerId = Guid.NewGuid();
        _controller.ControllerContext = MakeControllerContext(signedInOwnerId);
        SetupDeleteReturns(NothingDeleted);

        var itemId = Guid.NewGuid();

        // Act
        var result = await _controller.Delete(itemId, TestContext.Current.CancellationToken);

        // Assert
        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task Delete_ReturnsNoContent_WhenTheOwnerScopedFilterMatched()
    {
        // Arrange
        var signedInOwnerId = Guid.NewGuid();
        _controller.ControllerContext = MakeControllerContext(signedInOwnerId);
        SetupDeleteReturns(OneDeleted);

        var itemId = Guid.NewGuid();

        // Act
        var result = await _controller.Delete(itemId, TestContext.Current.CancellationToken);

        // Assert
        Assert.IsType<NoContentResult>(result);
    }

    private static ODataQueryOptions<InventoryItem> EmptyQueryOptions()
    {
        var modelBuilder = new ODataConventionModelBuilder();
        modelBuilder.EntitySet<InventoryItem>(InventoryItemIndexInitializer.CollectionName);
        var context = new ODataQueryContext(modelBuilder.GetEdmModel(), typeof(InventoryItem), null);
        return new ODataQueryOptions<InventoryItem>(context, new DefaultHttpContext().Request);
    }

    private static ControllerContext MakeControllerContext(Guid? userId) =>
        MakeControllerContextWithSubject(userId?.ToString());

    private static ControllerContext MakeControllerContextWithSubject(string? subject)
    {
        var claims = subject is null
            ? []
            : new[] { new Claim(JwtRegisteredClaimNames.Sub, subject) };
        var identity = new ClaimsIdentity(
            claims,
            authenticationType: subject is null ? null : JwtBearerDefaults.AuthenticationScheme);
        var httpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) };
        return new ControllerContext { HttpContext = httpContext };
    }

    private void SetupInsertSucceeds() =>
        _mockCollection
            .Setup(c => c.InsertOneAsync(
                It.IsAny<InventoryItem>(),
                It.IsAny<InsertOneOptions>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

    private void SetupDeleteReturns(long deletedCount) =>
        _mockCollection
            .Setup(c => c.DeleteOneAsync(
                It.IsAny<FilterDefinition<InventoryItem>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DeleteResult.Acknowledged(deletedCount));

    private void SetupFindReturns(IList<InventoryItem> items)
    {
        var mockCursor = new Mock<IAsyncCursor<InventoryItem>>(MockBehavior.Strict);
        mockCursor
            .SetupSequence(c => c.MoveNextAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(items.Count > 0)
            .ReturnsAsync(false);
        mockCursor
            .Setup(c => c.Current)
            .Returns(items);
        mockCursor.Setup(c => c.Dispose());
        _mockCollection
            .Setup(c => c.FindAsync(
                It.IsAny<FilterDefinition<InventoryItem>>(),
                It.IsAny<FindOptions<InventoryItem, InventoryItem>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(mockCursor.Object);
    }
}

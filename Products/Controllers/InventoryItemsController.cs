namespace Products.Controllers;

using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OData.Deltas;
using Microsoft.AspNetCore.OData.Query;
using Microsoft.AspNetCore.OData.Results;
using Microsoft.AspNetCore.OData.Routing.Controllers;
using Microsoft.IdentityModel.JsonWebTokens;
using MongoDB.AspNetCore.OData;
using MongoDB.Driver;
using Products.HostedServices;
using Products.Models;

[Authorize(Policy = nameof(Products))]
public class InventoryItemsController : ODataController
{
    private readonly IMongoCollection<InventoryItem> _inventoryItems;

    public InventoryItemsController(IMongoDatabase database)
    {
        _inventoryItems = database.GetCollection<InventoryItem>(InventoryItemIndexInitializer.CollectionName);
    }

    private Guid? CurrentUserId =>
        User.FindFirstValue(JwtRegisteredClaimNames.Sub) is { } s && Guid.TryParse(s, out var g) ? g : null;

    [HttpGet]
    [MongoEnableQuery(HandleNullPropagation = HandleNullPropagationOption.False)]
    [MaterializeODataList]
    public ActionResult<IQueryable<InventoryItem>> Get(ODataQueryOptions<InventoryItem> queryOptions)
    {
        if (CurrentUserId is not { } ownerId)
        {
            return Unauthorized();
        }

        return Ok(MongoTopZeroGuard.WithoutAServerSideLimitOfZero(
            _inventoryItems.AsQueryable().Where(i => i.OwnerId == ownerId),
            queryOptions));
    }

    [HttpGet]
    [EnableQuery]
    public async Task<ActionResult<SingleResult<InventoryItem>>> Get(
        [FromRoute] Guid key,
        CancellationToken cancellationToken)
    {
        if (CurrentUserId is not { } ownerId)
        {
            return Unauthorized();
        }

        var cursor = await _inventoryItems.FindAsync(
            i => i.Id == key && i.OwnerId == ownerId,
            cancellationToken: cancellationToken);
        var items = await cursor.ToListAsync(cancellationToken);
        return Ok(SingleResult.Create(items.AsQueryable()));
    }

    [HttpPost]
    public async Task<IActionResult> Post(
        [FromBody] CreateInventoryItemRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid || request.CatalogProductId is not { } catalogProductId)
        {
            return BadRequest(ModelState);
        }

        if (CurrentUserId is not { } ownerId)
        {
            return Unauthorized();
        }

        var inventoryItem = new InventoryItem
        {
            Id = Guid.NewGuid(),
            OwnerId = ownerId,
            CatalogProductId = catalogProductId,
            CreatedAt = DateTimeOffset.UtcNow,
            SerialNumber = request.SerialNumber,
            PurchaseDate = request.PurchaseDate,
            PricePaid = request.PricePaid,
            Description = request.Description,
        };
        await _inventoryItems.InsertOneAsync(inventoryItem, cancellationToken: cancellationToken);
        return Created(inventoryItem);
    }

    [HttpPatch]
    public async Task<IActionResult> Patch(
        [FromRoute] Guid key,
        [FromBody] Delta<InventoryItem> delta,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        if (CurrentUserId is not { } ownerId)
        {
            return Unauthorized();
        }

        var cursor = await _inventoryItems.FindAsync(
            i => i.Id == key && i.OwnerId == ownerId,
            cancellationToken: cancellationToken);
        var existing = await cursor.FirstOrDefaultAsync(cancellationToken);
        if (existing is null)
        {
            return NotFound();
        }

        var createdAt = existing.CreatedAt;
        var catalogProductId = existing.CatalogProductId;
        delta.Patch(existing);

        existing.Id = key;
        existing.OwnerId = ownerId;
        existing.CreatedAt = createdAt;
        existing.CatalogProductId = catalogProductId;
        existing.UpdatedAt = DateTimeOffset.UtcNow;
        await _inventoryItems.ReplaceOneAsync(i => i.Id == key, existing, cancellationToken: cancellationToken);
        return Updated(existing);
    }

    [HttpDelete]
    public async Task<IActionResult> Delete(
        [FromRoute] Guid key,
        CancellationToken cancellationToken)
    {
        if (CurrentUserId is not { } ownerId)
        {
            return Unauthorized();
        }

        var result = await _inventoryItems.DeleteOneAsync(
            i => i.Id == key && i.OwnerId == ownerId,
            cancellationToken);

        return result.DeletedCount == 0 ? NotFound() : NoContent();
    }
}

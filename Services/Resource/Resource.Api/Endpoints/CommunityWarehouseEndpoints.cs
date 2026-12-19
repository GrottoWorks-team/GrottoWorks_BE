using BuildingBlocks.Security;
using BuildingBlocks.Web;
using Resource.Api.Common;
using Resource.Api.Requests;
using Resource.Application.Contributions;
using Resource.Application.Inventory;
using Resource.Domain.Inventory;

namespace Resource.Api.Endpoints;

/// <summary>F-RES-21: parish warehouse balances and the two-step hand-down to work areas (tag Materials).</summary>
public static class CommunityWarehouseEndpoints
{
    private static readonly string[] InventoryReaders = [GrottoWorksRoles.Parish, GrottoWorksRoles.Community];
    private static readonly string[] DistributionReaders =
        [GrottoWorksRoles.Parish, GrottoWorksRoles.Community, GrottoWorksRoles.MaterialOfficer];

    public static void MapCommunityInventoryEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/community-inventory/opening-stock", RecordOpeningStockAsync)
            .WithName("recordCommunityOpeningStock")
            .WithTags("Materials")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Community))
            .Accepts<ParishOpeningStockRequest>("application/json")
            .Produces<ApiResponse<ParishInventoryTransactionDto>>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity);

        app.MapPost("/api/v1/community-inventory/receipts", async (
            ParishOpeningStockRequest request, HttpContext context, RecordCommunityReceiptCommandHandler handler, CancellationToken ct) =>
            Results.Json(ApiResults.Ok(await handler.HandleAsync(new RecordCommunityReceiptCommand(
                request.SeasonId!.Value, request.MaterialId!.Value, request.Quantity!.Value, request.TransactionDate, Text.Clean(request.Note)), ct), context), statusCode: 201))
            .WithName("recordCommunityReceipt").WithTags("Materials")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Community));

        app.MapGet("/api/v1/community-inventory", ListAsync)
            .WithName("listCommunityInventory")
            .WithTags("Materials")
            .RequireAuthorization(policy => policy.RequireRole(InventoryReaders))
            .Produces<PagedResponse<ParishInventoryBalanceDto>>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        app.MapGet("/api/v1/community-inventory/history", HistoryAsync)
            .WithName("getCommunityMaterialHistory")
            .WithTags("Materials")
            .RequireAuthorization(policy => policy.RequireRole(InventoryReaders))
            .Produces<ApiResponse<IReadOnlyList<ParishInventoryTransactionDto>>>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        app.MapPost("/api/v1/community-inventory-adjustments", AdjustAsync)
            .WithName("createCommunityInventoryAdjustment")
            .WithTags("Materials")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Community))
            .Accepts<ParishInventoryAdjustmentRequest>("application/json")
            .Produces<ApiResponse<ParishInventoryTransactionDto>>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity);

    }

    private static async Task<IResult> RecordOpeningStockAsync(
        ParishOpeningStockRequest request,
        HttpContext httpContext,
        RecordCommunityOpeningStockCommandHandler handler,
        CancellationToken cancellationToken)
    {
        var transaction = await handler.HandleAsync(
            new RecordCommunityOpeningStockCommand(
                request.SeasonId!.Value,
                request.MaterialId!.Value,
                request.Quantity!.Value,
                request.TransactionDate,
                Text.Clean(request.Note)),
            cancellationToken);
        return Results.Json(ApiResults.Ok(transaction, httpContext), statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> ListAsync(
        HttpContext httpContext,
        ListCommunityInventoryQueryHandler handler,
        CancellationToken cancellationToken)
    {
        var reader = new QueryReader(httpContext.Request.Query, "page", "size", "seasonId", "materialId", "parishId", "communityId");
        var (page, size) = reader.Paging();
        var result = await handler.HandleAsync(
            new ListCommunityInventoryQuery(
                reader.Guid("seasonId") ?? throw MissingSeason(),
                reader.Guid("materialId"),
                page,
                size,
                reader.Guid("parishId"), reader.Guid("communityId")),
            cancellationToken);
        return Results.Ok(ApiResults.Page(result.Items, result.TotalItems, page, size, httpContext));
    }

    private static async Task<IResult> HistoryAsync(
        HttpContext httpContext,
        GetCommunityMaterialHistoryQueryHandler handler,
        CancellationToken cancellationToken)
    {
        var reader = new QueryReader(httpContext.Request.Query, "seasonId", "materialId", "from", "to", "parishId", "communityId");
        var history = await handler.HandleAsync(
            new CommunityMaterialHistoryQuery(
                reader.Guid("seasonId") ?? throw MissingSeason(),
                reader.Guid("materialId") ?? throw MissingMaterial(),
                reader.DateTime("from"),
                reader.DateTime("to"),
                reader.Guid("parishId"), reader.Guid("communityId")),
            cancellationToken);
        return Results.Ok(ApiResults.Ok(history, httpContext));
    }

    private static async Task<IResult> AdjustAsync(
        ParishInventoryAdjustmentRequest request,
        HttpContext httpContext,
        CreateCommunityAdjustmentCommandHandler handler,
        CancellationToken cancellationToken)
    {
        var transaction = await handler.HandleAsync(
            new CreateCommunityAdjustmentCommand(
                request.SeasonId!.Value,
                request.MaterialId!.Value,
                request.Type!.Value,
                request.Quantity!.Value,
                request.TransactionDate,
                request.Reason),
            cancellationToken);
        return Results.Json(ApiResults.Ok(transaction, httpContext), statusCode: StatusCodes.Status201Created);
    }

    private static Resource.Domain.DomainRuleException MissingSeason() =>
        Resource.Domain.DomainRuleException.Validation("SEASON_REQUIRED", "'seasonId' is required.");

    private static Resource.Domain.DomainRuleException MissingMaterial() =>
        Resource.Domain.DomainRuleException.Validation("MATERIAL_REQUIRED", "'materialId' is required.");
}

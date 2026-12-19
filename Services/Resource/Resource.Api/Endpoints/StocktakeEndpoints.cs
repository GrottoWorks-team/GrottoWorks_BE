using BuildingBlocks.Security;
using BuildingBlocks.Web;
using Resource.Api.Common;
using Resource.Api.Requests;
using Resource.Application.Inventory;
using Resource.Domain.Inventory;

namespace Resource.Api.Endpoints;

/// <summary>
/// F-RES-22 physical counts (end-of-season snapshot + variance): a work area or the parish warehouse. Counting is done
/// by the material officer or the parish committee; only the parish committee approves and only an approved count posts
/// ledger corrections.
/// </summary>
public static class StocktakeEndpoints
{
    // 03/12/2026: only the parish warehouse is counted at end of season; work areas hand surplus back with a
    // material return, so the material officer no longer writes stocktakes.
    private static readonly string[] Writers = [GrottoWorksRoles.Parish];
    private static readonly string[] Readers =
        [GrottoWorksRoles.Parish, GrottoWorksRoles.Leader, GrottoWorksRoles.MaterialOfficer, GrottoWorksRoles.Admin];

    public static void MapStocktakeEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/stocktakes").WithTags("Materials");

        group.MapGet("", ListAsync)
            .WithName("listStocktakes")
            .RequireAuthorization(policy => policy.RequireRole(Readers))
            .Produces<PagedResponse<StocktakeDto>>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost("", OpenAsync)
            .WithName("openStocktake")
            .RequireAuthorization(policy => policy.RequireRole(Writers))
            .Accepts<OpenStocktakeRequest>("application/json")
            .Produces<ApiResponse<StocktakeDto>>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapGet("/{stocktakeId:guid}", GetAsync)
            .WithName("getStocktake")
            .RequireAuthorization(policy => policy.RequireRole(Readers))
            .Produces<ApiResponse<StocktakeDto>>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPatch("/{stocktakeId:guid}", UpdateAsync)
            .WithName("updateStocktake")
            .RequireAuthorization(policy => policy.RequireRole(Writers))
            .Accepts<UpdateStocktakeRequest>("application/json")
            .Produces<ApiResponse<StocktakeDto>>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity);

        // P2-4 (01/12/2026): thêm vật tư “ngoài sổ” (tồn hệ thống 0) để kiểm kê ghi nhận hàng có thực.
        group.MapPost("/{stocktakeId:guid}/items", AddItemAsync)
            .WithName("addStocktakeItem")
            .RequireAuthorization(policy => policy.RequireRole(Writers))
            .Accepts<AddStocktakeItemRequest>("application/json")
            .Produces<ApiResponse<StocktakeDto>>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPost("/{stocktakeId:guid}/submit", SubmitAsync)
            .WithName("submitStocktake")
            .RequireAuthorization(policy => policy.RequireRole(Writers))
            .Accepts<VersionedCommandRequest>("application/json")
            .Produces<ApiResponse<StocktakeDto>>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity);

        // 07/12/2026: kho tổng "lưu thật" thẳng từ bản nháp (không cần bước duyệt của người thứ hai).
        group.MapPost("/{stocktakeId:guid}/finalize", FinalizeAsync)
            .WithName("finalizeStocktake")
            .RequireAuthorization(policy => policy.RequireRole(Writers))
            .Accepts<VersionedCommandRequest>("application/json")
            .Produces<ApiResponse<StocktakeDto>>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPost("/{stocktakeId:guid}/approve", ApproveAsync)
            .WithName("approveStocktake")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Parish))
            .Accepts<ApproveStocktakeRequest>("application/json")
            .Produces<ApiResponse<StocktakeDto>>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed);

        group.MapPost("/{stocktakeId:guid}/reject", RejectAsync)
            .WithName("rejectStocktake")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Parish))
            .Accepts<ReasonCommandRequest>("application/json")
            .Produces<ApiResponse<StocktakeDto>>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity);
    }

    private static async Task<IResult> ListAsync(
        HttpContext httpContext,
        ListStocktakesQueryHandler handler,
        CancellationToken cancellationToken)
    {
        var reader = new QueryReader(httpContext.Request.Query, "page", "size", "seasonId", "workAreaId", "status", "parishId");
        var (page, size) = reader.Paging();
        var result = await handler.HandleAsync(
            new ListStocktakesQuery(
                reader.Guid("seasonId"),
                reader.Guid("workAreaId"),
                reader.Enum<StocktakeStatus>("status"),
                page,
                size,
                reader.Guid("parishId")),
            cancellationToken);
        return Results.Ok(ApiResults.Page(result.Items, result.TotalItems, page, size, httpContext));
    }

    private static async Task<IResult> OpenAsync(
        OpenStocktakeRequest request,
        HttpContext httpContext,
        OpenStocktakeCommandHandler handler,
        CancellationToken cancellationToken)
    {
        var stocktake = await handler.HandleAsync(
            new OpenStocktakeCommand(request.SeasonId!.Value, request.WorkAreaId, Text.Clean(request.Note)),
            cancellationToken);
        return Results.Json(ApiResults.Ok(stocktake, httpContext), statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> GetAsync(
        Guid stocktakeId,
        HttpContext httpContext,
        GetStocktakeQueryHandler handler,
        CancellationToken cancellationToken) =>
        Results.Ok(ApiResults.Ok(await handler.HandleAsync(stocktakeId, cancellationToken), httpContext));

    private static async Task<IResult> UpdateAsync(
        Guid stocktakeId,
        UpdateStocktakeRequest request,
        HttpContext httpContext,
        UpdateStocktakeCountsCommandHandler handler,
        CancellationToken cancellationToken)
    {
        var updated = await handler.HandleAsync(
            new UpdateStocktakeCountsCommand(
                stocktakeId,
                VersionHeader.Resolve(request.Version, httpContext, "STOCKTAKE_VERSION_MISMATCH"),
                request.Items!.Select(item => new StocktakeCountInput(
                    item.ItemId!.Value,
                    item.CountedUsable,
                    item.CountedDamaged,
                    item.CountedLost,
                    Text.Clean(item.VarianceReason))).ToList()),
            cancellationToken);
        return Results.Ok(ApiResults.Ok(updated, httpContext));
    }

    private static async Task<IResult> SubmitAsync(
        Guid stocktakeId,
        VersionedCommandRequest request,
        HttpContext httpContext,
        SubmitStocktakeCommandHandler handler,
        CancellationToken cancellationToken) =>        Results.Ok(ApiResults.Ok(
            await handler.HandleAsync(
                new SubmitStocktakeCommand(
                    stocktakeId,
                    VersionHeader.Resolve(request.Version, httpContext, "STOCKTAKE_VERSION_MISMATCH")),
                cancellationToken),
            httpContext));

    /// <summary>07/12/2026: kho tổng "lưu thật" một phiên đang nháp — khoá số + ghi điều chỉnh sổ kho.</summary>
    private static async Task<IResult> FinalizeAsync(
        Guid stocktakeId,
        VersionedCommandRequest request,
        HttpContext httpContext,
        FinalizeStocktakeCommandHandler handler,
        CancellationToken cancellationToken) =>
        Results.Ok(ApiResults.Ok(
            await handler.HandleAsync(
                new FinalizeStocktakeCommand(
                    stocktakeId,
                    VersionHeader.Resolve(request.Version, httpContext, "STOCKTAKE_VERSION_MISMATCH")),
                cancellationToken),
            httpContext));

    private static async Task<IResult> AddItemAsync(
        Guid stocktakeId,
        AddStocktakeItemRequest request,
        HttpContext httpContext,
        AddStocktakeItemCommandHandler handler,
        CancellationToken cancellationToken) =>
        Results.Ok(ApiResults.Ok(
            await handler.HandleAsync(
                new AddStocktakeItemCommand(
                    stocktakeId,
                    VersionHeader.Resolve(request.Version, httpContext, "STOCKTAKE_VERSION_MISMATCH"),
                    request.MaterialId!.Value),
                cancellationToken),
            httpContext));

    private static async Task<IResult> ApproveAsync(
        Guid stocktakeId,
        ApproveStocktakeRequest request,
        HttpContext httpContext,
        ApproveStocktakeCommandHandler handler,
        CancellationToken cancellationToken) =>
        Results.Ok(ApiResults.Ok(
            await handler.HandleAsync(
                new ApproveStocktakeCommand(
                    stocktakeId,
                    VersionHeader.Resolve(request.Version, httpContext, "STOCKTAKE_VERSION_MISMATCH"),
                    Text.Clean(request.SelfApprovalReason)),
                cancellationToken),
            httpContext));

    private static async Task<IResult> RejectAsync(
        Guid stocktakeId,
        ReasonCommandRequest request,
        HttpContext httpContext,
        RejectStocktakeCommandHandler handler,
        CancellationToken cancellationToken) =>
        Results.Ok(ApiResults.Ok(
            await handler.HandleAsync(
                new RejectStocktakeCommand(
                    stocktakeId,
                    VersionHeader.Resolve(request.Version, httpContext, "STOCKTAKE_VERSION_MISMATCH"),
                    Text.Clean(request.Reason)),
                cancellationToken),
            httpContext));
}

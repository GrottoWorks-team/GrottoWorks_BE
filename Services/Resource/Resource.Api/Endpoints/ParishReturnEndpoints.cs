using BuildingBlocks.Security;
using BuildingBlocks.Web;
using Resource.Api.Common;
using Resource.Api.Requests;
using Resource.Application.Inventory;
using Resource.Domain.Inventory;

namespace Resource.Api.Endpoints;

/// <summary>
/// F-RES-23 returns of unused stock from a work area to the parish warehouse (the reverse of a distribution). The
/// material officer sends it (03/12/2026: only MO creates/cancels), the parish confirms receipt; only the usable part
/// enters the warehouse.
/// </summary>
public static class ParishReturnEndpoints
{
    private static readonly string[] Writers = [GrottoWorksRoles.MaterialOfficer];
    private static readonly string[] Readers =
        [GrottoWorksRoles.Parish, GrottoWorksRoles.Leader, GrottoWorksRoles.MaterialOfficer, GrottoWorksRoles.Admin];

    public static void MapParishReturnEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/parish-returns").WithTags("Materials");

        group.MapGet("", ListAsync)
            .WithName("listParishReturns")
            .RequireAuthorization(policy => policy.RequireRole(Readers))
            .Produces<PagedResponse<ParishReturnDto>>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost("", CreateAsync)
            .WithName("createParishReturn")
            .RequireAuthorization(policy => policy.RequireRole(Writers))
            .Accepts<CreateParishReturnRequest>("application/json")
            .Produces<ApiResponse<ParishReturnDto>>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapGet("/{returnId:guid}", GetAsync)
            .WithName("getParishReturn")
            .RequireAuthorization(policy => policy.RequireRole(Readers))
            .Produces<ApiResponse<ParishReturnDto>>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/{returnId:guid}/confirm-receipt", ConfirmAsync)
            .WithName("confirmParishReturnReceipt")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Parish))
            .Accepts<ConfirmParishReturnRequest>("application/json")
            .Produces<ApiResponse<ParishReturnDto>>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPost("/{returnId:guid}/cancel", CancelAsync)
            .WithName("cancelParishReturn")
            .RequireAuthorization(policy => policy.RequireRole(Writers))
            .Accepts<ReasonCommandRequest>("application/json")
            .Produces<ApiResponse<ParishReturnDto>>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity);
    }

    private static async Task<IResult> ListAsync(
        HttpContext httpContext,
        ListParishReturnsQueryHandler handler,
        CancellationToken cancellationToken)
    {
        var reader = new QueryReader(httpContext.Request.Query, "page", "size", "seasonId", "workAreaId", "status", "parishId");
        var (page, size) = reader.Paging();
        var result = await handler.HandleAsync(
            new ParishReturnFilter(
                page,
                size,
                reader.Guid("seasonId"),
                reader.Guid("workAreaId"),
                reader.Enum<ParishReturnStatus>("status"),
                reader.Guid("parishId")),
            cancellationToken);
        return Results.Ok(ApiResults.Page(result.Items, result.TotalItems, page, size, httpContext));
    }

    private static async Task<IResult> CreateAsync(
        CreateParishReturnRequest request,
        HttpContext httpContext,
        CreateParishReturnCommandHandler handler,
        CancellationToken cancellationToken)
    {
        var parishReturn = await handler.HandleAsync(
            new CreateParishReturnCommand(
                request.SeasonId!.Value,
                request.SourceWorkAreaId!.Value,
                request.Items!.Select(item => new ParishReturnLineInput(item.MaterialId!.Value, item.Quantity)).ToList(),
                Text.Clean(request.Note)),
            cancellationToken);
        return Results.Json(ApiResults.Ok(parishReturn, httpContext), statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> GetAsync(
        Guid returnId,
        HttpContext httpContext,
        GetParishReturnQueryHandler handler,
        CancellationToken cancellationToken) =>
        Results.Ok(ApiResults.Ok(await handler.HandleAsync(returnId, cancellationToken), httpContext));

    private static async Task<IResult> ConfirmAsync(
        Guid returnId,
        ConfirmParishReturnRequest request,
        HttpContext httpContext,
        ConfirmParishReturnCommandHandler handler,
        CancellationToken cancellationToken)
    {
        var parishReturn = await handler.HandleAsync(
            new ConfirmParishReturnCommand(
                returnId,
                VersionHeader.Resolve(request.Version, httpContext, "PARISH_RETURN_VERSION_MISMATCH"),
                request.Items!.Select(item => new ParishReturnReceiptLineInput(
                    item.ItemId!.Value, item.UsableQuantity ?? 0, item.UnusableQuantity ?? 0)).ToList(),
                Text.Clean(request.Note)),
            cancellationToken);
        return Results.Ok(ApiResults.Ok(parishReturn, httpContext));
    }

    private static async Task<IResult> CancelAsync(
        Guid returnId,
        ReasonCommandRequest request,
        HttpContext httpContext,
        CancelParishReturnCommandHandler handler,
        CancellationToken cancellationToken)
    {
        var parishReturn = await handler.HandleAsync(
            new CancelParishReturnCommand(
                returnId,
                VersionHeader.Resolve(request.Version, httpContext, "PARISH_RETURN_VERSION_MISMATCH"),
                Text.Clean(request.Reason)),
            cancellationToken);
        return Results.Ok(ApiResults.Ok(parishReturn, httpContext));
    }
}

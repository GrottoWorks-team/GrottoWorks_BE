using BuildingBlocks.Security;
using BuildingBlocks.Web;
using Resource.Api.Common;
using Resource.Api.Requests;
using Resource.Application.Contributions;
using Resource.Application.Inventory;
using Resource.Domain.Inventory;

namespace Resource.Api.Endpoints;

/// <summary>F-RES-21: parish warehouse balances and the two-step hand-down to work areas (tag Materials).</summary>
public static class CommunityDistributionEndpoints
{
    private static readonly string[] InventoryReaders = [GrottoWorksRoles.Parish, GrottoWorksRoles.Community];
    private static readonly string[] DistributionReaders =
        [GrottoWorksRoles.Parish, GrottoWorksRoles.Community, GrottoWorksRoles.MaterialOfficer];

    public static void MapCommunityDistributionEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/community-distributions").WithTags("Materials");

        group.MapGet("/supplement-candidates", async (Guid workAreaId, ListCommunitySupplementCandidatesHandler handler,
            HttpContext context, CancellationToken ct) => Results.Ok(ApiResults.Ok(await handler.HandleAsync(workAreaId, ct), context)))
            .WithName("listCommunitySupplementCandidates")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Community))
            .Produces<ApiResponse<IReadOnlyList<CommunitySupplementCandidateDto>>>()
            .ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);

        group.MapGet("", ListDistributionsAsync)
            .WithName("listCommunityDistributions")
            .RequireAuthorization(policy => policy.RequireRole(DistributionReaders))
            .Produces<PagedResponse<ParishDistributionDto>>()
            .ProducesProblem(StatusCodes.Status400BadRequest);

        group.MapGet("/{distributionId:guid}", GetDistributionAsync)
            .WithName("getCommunityDistribution")
            .RequireAuthorization(policy => policy.RequireRole(DistributionReaders))
            .Produces<ApiResponse<ParishDistributionDto>>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("", CreateDistributionAsync)
            .WithName("createCommunityDistribution")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Community))
            .Accepts<CreateParishDistributionRequest>("application/json")
            .Produces<ApiResponse<ParishDistributionDto>>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPost("/{distributionId:guid}/confirm-receipt", ConfirmReceiptAsync)
            .WithName("confirmCommunityDistributionReceipt")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.MaterialOfficer))
            .Accepts<ConfirmParishDistributionRequest>("application/json")
            .Produces<ApiResponse<ParishDistributionDto>>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPost("/{distributionId:guid}/cancel", CancelAsync)
            .WithName("cancelCommunityDistribution")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Community))
            .Accepts<CancelParishDistributionRequest>("application/json")
            .Produces<ApiResponse<ParishDistributionDto>>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity);
    }

    private static async Task<IResult> ListDistributionsAsync(
        HttpContext httpContext,
        ListCommunityDistributionsQueryHandler handler,
        CancellationToken cancellationToken)
    {
        var reader = new QueryReader(httpContext.Request.Query, "page", "size", "seasonId", "workAreaId", "status", "parishId", "communityId");
        var (page, size) = reader.Paging();
        var result = await handler.HandleAsync(
            new CommunityDistributionFilter(page, size, reader.Guid("seasonId"), reader.Guid("workAreaId"),
                reader.Enum<ParishDistributionStatus>("status"), reader.Guid("parishId"), reader.Guid("communityId")),
            cancellationToken);
        return Results.Ok(ApiResults.Page(result.Items, result.TotalItems, page, size, httpContext));
    }

    private static async Task<IResult> GetDistributionAsync(
        Guid distributionId,
        HttpContext httpContext,
        GetCommunityDistributionQueryHandler handler,
        CancellationToken cancellationToken) =>
        Results.Ok(ApiResults.Ok(await handler.HandleAsync(distributionId, cancellationToken, new QueryReader(httpContext.Request.Query, "communityId").Guid("communityId")), httpContext));

    private static async Task<IResult> CreateDistributionAsync(
        CreateParishDistributionRequest request,
        HttpContext httpContext,
        CreateCommunityDistributionCommandHandler handler,
        CancellationToken cancellationToken)
    {
        var distribution = await handler.HandleAsync(
            new CreateCommunityDistributionCommand(
                request.SeasonId!.Value,
                request.TargetWorkAreaId!.Value,
                request.Items!.Select(item => new DistributionLineInput(item.MaterialId!.Value, item.Quantity!.Value)).ToList(),
                Text.Clean(request.Note),
                request.Kind ?? (request.PurchaseRequestId is null ? ParishDistributionKind.Initial : ParishDistributionKind.Supplement),
                request.PurchaseRequestId),
            cancellationToken);
        return Results.Json(ApiResults.Ok(distribution, httpContext), statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> ConfirmReceiptAsync(
        Guid distributionId,
        ConfirmParishDistributionRequest request,
        HttpContext httpContext,
        ConfirmCommunityDistributionCommandHandler handler,
        CancellationToken cancellationToken)
    {
        var distribution = await handler.HandleAsync(
            new ConfirmCommunityDistributionCommand(
                distributionId,
                VersionHeader.Resolve(request.Version, httpContext, "PARISH_DISTRIBUTION_VERSION_MISMATCH"),
                request.Items!.Select(item => new DistributionReceiptLineInput(
                    item.ItemId!.Value, item.UsableQuantity!.Value, item.UnusableQuantity ?? 0)).ToList(),
                Text.Clean(request.Note)),
            cancellationToken);
        return Results.Ok(ApiResults.Ok(distribution, httpContext));
    }

    private static async Task<IResult> CancelAsync(
        Guid distributionId,
        CancelParishDistributionRequest request,
        HttpContext httpContext,
        CancelCommunityDistributionCommandHandler handler,
        CancellationToken cancellationToken)
    {
        var distribution = await handler.HandleAsync(
            new CancelCommunityDistributionCommand(
                distributionId,
                VersionHeader.Resolve(request.Version, httpContext, "PARISH_DISTRIBUTION_VERSION_MISMATCH"),
                request.Reason),
            cancellationToken);
        return Results.Ok(ApiResults.Ok(distribution, httpContext));
    }

}

using BuildingBlocks.Security;
using BuildingBlocks.Web;
using Reporting.Api.Requests;
using Reporting.Application.Finance;

namespace Reporting.Api.Endpoints;

/// <summary>
/// F-RPT-07 "công bố chi thu": the parish freezes the money statement of a season (money received, purchase cost,
/// self-purchases, parish purchases) as a draft and publishes it; a published statement is immutable and readable by
/// every member of the parish.
/// </summary>
public static class FinanceStatementEndpoints
{
    private static readonly string[] Readers =
        [GrottoWorksRoles.Parish, GrottoWorksRoles.Leader, GrottoWorksRoles.MaterialOfficer];

    public static void MapFinanceStatementEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/seasons/{seasonId:guid}/finance-statement").WithTags("Reports");

        group.MapGet("", GetAsync)
            .WithName("getFinanceStatement")
            .RequireAuthorization(policy => policy.RequireRole(Readers))
            .Produces<ApiResponse<FinanceStatementDto>>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("", SaveDraftAsync)
            .WithName("saveFinanceStatementDraft")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Parish))
            .Accepts<SaveFinanceStatementRequest>("application/json")
            .Produces<ApiResponse<FinanceStatementDto>>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPost("/publish", PublishAsync)
            .WithName("publishFinanceStatement")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Parish))
            .Produces<ApiResponse<FinanceStatementDto>>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        // Read-only statement for every member of the parish (leader, material officer, volunteer).
        group.MapGet("/public", GetPublishedAsync)
            .WithName("getPublishedFinanceStatement")
            .RequireAuthorization()
            .Produces<ApiResponse<FinanceStatementDto>>()
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<IResult> GetAsync(
        Guid seasonId,
        HttpContext httpContext,
        GetFinanceStatementQueryHandler handler,
        CancellationToken cancellationToken) =>
        Results.Ok(ApiResults.Ok(await handler.HandleAsync(seasonId, cancellationToken), httpContext));

    private static async Task<IResult> SaveDraftAsync(
        Guid seasonId,
        SaveFinanceStatementRequest request,
        HttpContext httpContext,
        SaveFinanceDraftCommandHandler handler,
        CancellationToken cancellationToken) =>
        Results.Ok(ApiResults.Ok(
            await handler.HandleAsync(new SaveFinanceDraftCommand(seasonId, request.Note), cancellationToken),
            httpContext));

    private static async Task<IResult> PublishAsync(
        Guid seasonId,
        HttpContext httpContext,
        PublishFinanceStatementCommandHandler handler,
        CancellationToken cancellationToken) =>
        Results.Ok(ApiResults.Ok(
            await handler.HandleAsync(new PublishFinanceStatementCommand(seasonId), cancellationToken),
            httpContext));

    private static async Task<IResult> GetPublishedAsync(
        Guid seasonId,
        HttpContext httpContext,
        GetPublishedFinanceStatementQueryHandler handler,
        CancellationToken cancellationToken) =>
        Results.Ok(ApiResults.Ok(await handler.HandleAsync(seasonId, cancellationToken), httpContext));
}

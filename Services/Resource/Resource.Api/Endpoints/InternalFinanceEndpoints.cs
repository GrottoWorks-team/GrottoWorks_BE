using BuildingBlocks.Web;
using Microsoft.AspNetCore.Mvc;
using Resource.Api.Common;
using Resource.Application.Inventory;

namespace Resource.Api.Endpoints;

/// <summary>Internal (API-key) totals Reporting needs for the season finance statement (F-RPT-07).</summary>
public static class InternalFinanceEndpoints
{
    public static void MapInternalFinanceEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/internal/finance-totals", GetAsync).WithName("internalGetFinanceTotals")
            .AllowAnonymous().AddEndpointFilter<InternalApiKeyFilter>().ExcludeFromDescription()
            .Produces<ApiResponse<InternalFinanceTotalsDto>>()
            .Produces<ProblemDetails>(400).Produces<ProblemDetails>(401);
    }

    private static async Task<IResult> GetAsync(
        [FromQuery] Guid parishId,
        [FromQuery] Guid seasonId,
        InternalFinanceQueries queries,
        HttpContext context,
        CancellationToken cancellationToken) =>
        Results.Ok(ApiResults.Ok(await queries.HandleAsync(parishId, seasonId, cancellationToken), context));
}

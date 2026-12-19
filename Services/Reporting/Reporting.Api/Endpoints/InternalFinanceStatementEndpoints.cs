using BuildingBlocks.Web;
using Microsoft.EntityFrameworkCore;
using Reporting.Api.Common;
using Reporting.Domain.Finance;
using Reporting.Infrastructure.Data;

namespace Reporting.Api.Endpoints;

/// <summary>
/// 07/12/2026 — điều kiện chốt mùa: ParishCoordination cần biết quyết toán chi thu của mùa đã được CÔNG BỐ chưa.
/// Service-to-service only (<c>X-Internal-Api-Key</c>), không có route ở gateway, ẩn khỏi OpenAPI.
/// </summary>
public static class InternalFinanceStatementEndpoints
{
    public static void MapInternalFinanceStatementEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/internal/seasons/{seasonId:guid}/finance-statement-status", GetStatusAsync)
            .AllowAnonymous()
            .AddEndpointFilter<InternalApiKeyFilter>()
            .ExcludeFromDescription()
            .WithName("internalGetFinanceStatementStatus");
    }

    private static async Task<IResult> GetStatusAsync(
        Guid seasonId,
        ReportingDbContext db,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var statement = await db.SeasonFinanceStatements
            .AsNoTracking()
            .Where(row => row.SeasonId == seasonId)
            .Select(row => new { row.Status })
            .FirstOrDefaultAsync(cancellationToken);

        var published = statement?.Status == FinanceStatementStatus.Published;
        var status = statement is null ? null : (published ? "PUBLISHED" : "DRAFT");

        return Results.Ok(ApiResults.Ok(new { published, status }, httpContext));
    }
}

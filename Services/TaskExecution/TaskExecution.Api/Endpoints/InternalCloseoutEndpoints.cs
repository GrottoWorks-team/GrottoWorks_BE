using BuildingBlocks.Web;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaskExecution.Api.Common;
using TaskExecution.Domain.Support;
using TaskExecution.Infrastructure.Data;
using TaskState = TaskExecution.Domain.Tasks.TaskStatus;

namespace TaskExecution.Api.Endpoints;

/// <summary>
/// 07/12/2026 — số liệu chốt mùa cho ParishCoordination: còn nhiệm vụ chưa xong hay yêu cầu hỗ trợ chưa đóng không.
/// Nội bộ, gọi bằng <c>X-Internal-Api-Key</c>.
/// </summary>
public static class InternalCloseoutEndpoints
{
    public sealed record SeasonCloseoutDto(int OpenTasks, int OpenSupportRequests);

    public static void MapInternalCloseoutEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/internal/seasons/{seasonId:guid}/closeout", GetAsync)
            .WithName("internalGetSeasonCloseout")
            .AllowAnonymous()
            .AddEndpointFilter<InternalApiKeyFilter>()
            .ExcludeFromDescription();
    }

    private static async Task<IResult> GetAsync(
        Guid seasonId,
        HttpContext httpContext,
        // 07/12/2026: thiếu [FromServices] → Minimal API suy luận DbContext là body và ném
        // InvalidOperationException lúc dựng endpoint (API không khởi động được).
        [FromServices] TaskExecutionDbContext db,
        CancellationToken cancellationToken)
    {
        var areaIds = await db.WorkAreaScopes
            .Where(scope => scope.SeasonId == seasonId)
            .Select(scope => scope.WorkAreaId)
            .ToListAsync(cancellationToken);

        var openTasks = areaIds.Count == 0
            ? 0
            : await db.Tasks.CountAsync(
                task => areaIds.Contains(task.WorkAreaId) &&
                        task.Status != TaskState.Completed &&
                        task.Status != TaskState.Cancelled,
                cancellationToken);

        var openSupport = await db.SupportRequests.CountAsync(
            request => request.SeasonId == seasonId &&
                       request.Status != SupportRequestStatus.Closed &&
                       request.Status != SupportRequestStatus.Cancelled &&
                       request.Status != SupportRequestStatus.Fulfilled,
            cancellationToken);

        return Results.Ok(ApiResults.Ok(new SeasonCloseoutDto(openTasks, openSupport), httpContext));
    }
}

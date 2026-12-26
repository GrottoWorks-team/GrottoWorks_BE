using System.ComponentModel.DataAnnotations;
using BuildingBlocks.Web;
using TaskExecution.Api.Common;
using TaskExecution.Application.Scopes;
using TaskExecution.Domain.Scopes;

namespace TaskExecution.Api.Endpoints;

/// <summary>Terminal write-lock acknowledgement for ParishCoordination; ordinary scope updates remain broker-only.</summary>
public static class InternalSeasonArchiveLockEndpoints
{
    public sealed class ArchiveLockRequest
    {
        [Required] public Guid? ParishId { get; init; }
        [Required] public DateOnly? StartDate { get; init; }
        [Required] public DateOnly? EndDate { get; init; }
        [Range(1, long.MaxValue)] public long Version { get; init; }
    }

    public static void MapInternalSeasonArchiveLockEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPut("/internal/seasons/{seasonId:guid}/archive-lock", async (
            Guid seasonId, ArchiveLockRequest request, ApplySeasonScopeSnapshotHandler handler,
            HttpContext context, CancellationToken cancellationToken) =>
        {
            var (scope, _) = await handler.HandleAsync(new SeasonScopeSnapshot(
                seasonId, request.ParishId!.Value, request.StartDate!.Value, request.EndDate!.Value,
                SeasonScopeStatus.Archived, request.Version), cancellationToken);
            return Results.Ok(ApiResults.Ok(scope, context));
        })
        .WithName("internalConfirmSeasonArchiveLock")
        .AllowAnonymous()
        .AddEndpointFilter<InternalApiKeyFilter>()
        .ExcludeFromDescription()
        .ProducesProblem(StatusCodes.Status401Unauthorized);
    }
}

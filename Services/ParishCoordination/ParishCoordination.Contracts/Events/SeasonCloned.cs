namespace ParishCoordination.Contracts.Events;

/// <summary>One source → target pair produced by <c>cloneSeason</c>.</summary>
public sealed record ClonedWorkArea(Guid SourceWorkAreaId, Guid TargetWorkAreaId);

/// <summary>
/// <c>planning.season.cloned</c> (02/12/2026) — published in the same transaction as the new season and its work areas.
/// Consumers (Resource, Readiness) copy their work-area data (material estimate, readiness checklist + items) from the
/// source area to the target area, so a cloned season starts with the same plan as the season it was copied from.
/// </summary>
public sealed record SeasonClonedPayload(
    Guid SeasonId,
    Guid SourceSeasonId,
    Guid ParishId,
    IReadOnlyList<ClonedWorkArea> Areas)
{
    public const string EventType = "planning.season.cloned";

    public const int Version = 1;
}

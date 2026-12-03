namespace ParishCoordination.Domain.Enums;

/// <summary>
/// 03/12/2026: a season that is already READY can still be cleaning up. End-of-season dismantling
/// (F-TSK-24) does not make the season "running" again, so it is tracked as a separate phase instead
/// of moving <see cref="SeasonStatus"/> back to ACTIVE.
/// </summary>
public enum SeasonPhase
{
    /// <summary>Normal execution: building, checking readiness, finishing work areas.</summary>
    Execution,

    /// <summary>Every work area is READY and at least one end-of-season dismantling task is still open.</summary>
    Cleanup
}

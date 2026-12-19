namespace Reporting.Domain.Scope;

/// <summary>
/// <c>season_scope</c> (projection, spec §2.2): the state of a ParishCoordination season. Kept on its own because the season
/// snapshot can arrive before any of its work areas (Parish delivers the season first), and a work-area snapshot without
/// <c>seasonStatus</c> takes the state from here. Older snapshots (<see cref="SourceVersion"/>) are ignored.
/// </summary>
public sealed class SeasonScope
{
    private SeasonScope()
    {
    }

    public Guid SeasonId { get; private set; }

    public SeasonStatus Status { get; private set; }

    public long SourceVersion { get; private set; }

    /// <summary>03/12/2026: ngân sách dự kiến của mùa — nguồn cho dòng “Ngân sách” ở quyết toán.</summary>
    public decimal? EstimatedBudget { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static SeasonScope Create(Guid seasonId, SeasonStatus status, long? version, DateTimeOffset now,
        decimal? estimatedBudget = null) =>
        new()
        {
            SeasonId = seasonId, Status = status, SourceVersion = version ?? 0,
            EstimatedBudget = estimatedBudget, UpdatedAt = now.ToUniversalTime()
        };

    /// <summary>
    /// Returns false when <paramref name="version"/> is equal to or older than the stored one. An update without version (manual feed)
    /// applies only while no versioned Parish snapshot has been stored, so it can never roll Parish's state back.
    /// </summary>
    public bool Apply(SeasonStatus status, long? version, DateTimeOffset now, decimal? estimatedBudget = null)
    {
        if (version is { } value ? value <= SourceVersion : SourceVersion > 0)
        {
            return false;
        }

        Status = status;
        // Task snapshots carry no budget: keep the last known value instead of clearing it.
        if (estimatedBudget.HasValue) EstimatedBudget = estimatedBudget;
        SourceVersion = version ?? SourceVersion;
        UpdatedAt = now.ToUniversalTime();
        return true;
    }
}

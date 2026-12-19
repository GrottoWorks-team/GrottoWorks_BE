using ParishCoordination.Domain.Enums;

namespace ParishCoordination.Domain.Entities;

public sealed class Season
{
    private Season()
    {
    }

    public static Season Create(
        Guid parishId,
        Guid createdByUserId,
        string name,
        int seasonYear,
        DateOnly startDate,
        DateOnly endDate,
        string? description,
        decimal? estimatedBudget,
        DateTimeOffset createdAtUtc)
    {
        return Create(
            Guid.NewGuid(),
            parishId,
            createdByUserId,
            name,
            seasonYear,
            startDate,
            endDate,
            SeasonStatus.Planning,
            description,
            estimatedBudget,
            createdAtUtc);
    }
    public static Season Create(
        Guid id,
        Guid parishId,
        Guid createdByUserId,
        string name,
        int seasonYear,
        DateOnly startDate,
        DateOnly endDate,
        SeasonStatus status,
        string? description,
        decimal? estimatedBudget,
        DateTimeOffset createdAtUtc)
    {
        return new Season
        {
            Id = id,
            ParishId = parishId,
            CreatedByUserId = createdByUserId,
            Name = name,
            SeasonYear = seasonYear,
            StartDate = startDate,
            EndDate = endDate,
            Status = status,
            Description = description,
            EstimatedBudget = estimatedBudget,
            CreatedAt = createdAtUtc,
            Version = 1
        };
    }

    public void Update(
        string name,
        int seasonYear,
        DateOnly startDate,
        DateOnly endDate,
        string? description,
        decimal? estimatedBudget,
        DateTimeOffset updatedAtUtc)
    {
        Name = name;
        SeasonYear = seasonYear;
        StartDate = startDate;
        EndDate = endDate;
        Description = description;
        EstimatedBudget = estimatedBudget;
        UpdatedAt = updatedAtUtc;
        Version++;
    }

    public void Activate(DateTimeOffset updatedAtUtc)
    {
        if (Status is not SeasonStatus.Planning)
        {
            throw new InvalidOperationException(
                "Only a season in PLANNING status can be activated.");
        }

        Status = SeasonStatus.Active;
        UpdatedAt = updatedAtUtc;
        Version++;
    }

    public void Complete(DateTimeOffset updatedAtUtc)
    {
        if (Status is not SeasonStatus.Ready)
        {
            throw new InvalidOperationException(
                "Only a season in READY status can be completed.");
        }

        Status = SeasonStatus.Completed;
        Phase = SeasonPhase.Execution;
        UpdatedAt = updatedAtUtc;
        Version++;
    }

    /// <summary>
    /// P1-2 (01/12/2026): the parish states that the end-of-season steps are done (stocktake approved, returns received,
    /// borrowed items back, money statement published). Only a settled COMPLETED season can be archived, because
    /// ARCHIVED makes every service read-only.
    /// </summary>
    public void Settle(Guid settledByUserId, DateTimeOffset updatedAtUtc)
    {
        if (Status is not SeasonStatus.Completed)
        {
            throw new InvalidOperationException("Only a season in COMPLETED status can be settled.");
        }

        SettledAt = updatedAtUtc.ToUniversalTime();
        SettledByUserId = settledByUserId;
        UpdatedAt = updatedAtUtc;
        Version++;
    }

    public bool ReconcileReadiness(IReadOnlyCollection<WorkAreaStatus> areaStatuses, DateTimeOffset now, bool cleanupOpen = false)
    {
        if (Status is not (SeasonStatus.Active or SeasonStatus.Ready)) return false;
        var target = areaStatuses.Count > 0 && areaStatuses.All(status => status == WorkAreaStatus.Ready)
            ? SeasonStatus.Ready : SeasonStatus.Active;
        // 03/12/2026 (F-TSK-24): dọn dẹp cuối mùa là một pha riêng, không đẩy mùa về ACTIVE.
        var phase = cleanupOpen && target == SeasonStatus.Ready ? SeasonPhase.Cleanup : SeasonPhase.Execution;
        if (Status == target && Phase == phase) return false;
        Status = target;
        Phase = phase;
        UpdatedAt = now;
        Version++;
        return true;
    }

    /// <summary>
    /// 03/12/2026: a DISMANTLE task opens/closes without touching any work-area status, so the lifecycle
    /// processor refreshes the phase on its own. Only a READY season can be in the CLEANUP phase.
    /// </summary>
    public bool ReconcileCleanupPhase(bool cleanupOpen, DateTimeOffset now)
    {
        if (Status is not (SeasonStatus.Active or SeasonStatus.Ready)) return false;
        var phase = cleanupOpen && Status == SeasonStatus.Ready ? SeasonPhase.Cleanup : SeasonPhase.Execution;
        if (Phase == phase) return false;
        Phase = phase;
        UpdatedAt = now;
        Version++;
        return true;
    }

    public void CompleteWorkAreas(IReadOnlyCollection<WorkArea> areas, DateTimeOffset now)
    {
        if (Status != SeasonStatus.Completed || areas.Count == 0 ||
            areas.Any(area => area.SeasonId != Id || area.Status != WorkAreaStatus.Ready))
            throw new InvalidOperationException("Season completion requires every Work Area to be READY.");
        foreach (var area in areas) area.Complete(now);
    }

    public void Archive(DateTimeOffset updatedAtUtc)
    {
        if (Status is not SeasonStatus.Completed)
        {
            throw new InvalidOperationException(
                "Only a season in COMPLETED status can be archived.");
        }

        if (SettledAt is null)
        {
            throw new InvalidOperationException(
                "A completed season must be settled before it can be archived.");
        }

        Status = SeasonStatus.Archived;
        UpdatedAt = updatedAtUtc;
        Version++;
    }

    public Guid Id { get; private set; }

    public Guid ParishId { get; private set; }

    public Guid CreatedByUserId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public int SeasonYear { get; private set; }

    public DateOnly StartDate { get; private set; }

    public DateOnly EndDate { get; private set; }

    public SeasonStatus Status { get; private set; }

    /// <summary>03/12/2026: CLEANUP while the parish is dismantling a READY season; status stays READY.</summary>
    public SeasonPhase Phase { get; private set; } = SeasonPhase.Execution;

    public string? Description { get; private set; }

    public decimal? EstimatedBudget { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    /// <summary>When the parish confirmed the end-of-season settlement (P1-2, 01/12/2026).</summary>
    public DateTimeOffset? SettledAt { get; private set; }

    public Guid? SettledByUserId { get; private set; }

    public int Version { get; private set; } = 1;
}

using Resource.Domain;
using Resource.Domain.Scope;

namespace Resource.Application.Scope;

/// <param name="Version">Source season version (Parish snapshot); null when the sender has none.</param>
/// <param name="ParishId">Owning parish when the sender knows it; used by the parish warehouse scope check.</param>
public sealed record SeasonStatusChange(Guid SeasonId, SeasonStatus Status, long? Version = null, Guid? ParishId = null);

public sealed record WorkAreaScopeDto(
    Guid WorkAreaId,
    Guid SeasonId,
    Guid ParishId,
    string Name,
    WorkAreaStatus Status,
    SeasonStatus SeasonStatus,
    Guid? CommunityId,
    Guid? LeaderUserId,
    Guid? MaterialOfficerUserId,
    long Version)
{
    public static WorkAreaScopeDto From(WorkAreaScope scope) =>
        new(scope.WorkAreaId, scope.SeasonId, scope.ParishId, scope.Name, scope.Status, scope.SeasonStatus,
            scope.CommunityId, scope.LeaderUserId, scope.MaterialOfficerUserId, scope.SourceVersion);
}

/// <summary>
/// F-RES-01: applies a work-area snapshot to the projection. Called today by the internal sync endpoint and,
/// once ParishCoordination publishes <c>planning.work-area.*</c>, by the MassTransit consumer — same code path,
/// idempotent (stale versions are ignored).
/// </summary>
public sealed class ApplyWorkAreaSnapshotHandler(IWorkAreaScopeStore store)
{
    public async Task<(WorkAreaScopeDto Scope, bool Applied)> HandleAsync(
        WorkAreaSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var existing = await store.GetAsync(snapshot.WorkAreaId, cancellationToken);
        // Parent and child versions advance independently. A known season always owns its status,
        // even when a newer area snapshot embeds an older parent status.
        var season = await store.GetSeasonAsync(snapshot.SeasonId, cancellationToken);
        // An area snapshot is often the first record that names the parish of the season.
        season?.ApplyParish(snapshot.ParishId);
        snapshot = snapshot with
        {
            SeasonStatus = season?.Status ?? snapshot.SeasonStatus ?? existing?.SeasonStatus ?? SeasonStatus.Planning
        };

        if (existing is null)
        {
            var created = WorkAreaScope.FromSnapshot(snapshot, now);
            store.Add(created);
            await store.SaveChangesAsync(cancellationToken);
            return (WorkAreaScopeDto.From(created), true);
        }

        var applied = existing.Apply(snapshot, now);
        if (applied)
        {
            await store.SaveChangesAsync(cancellationToken);
        }

        return (WorkAreaScopeDto.From(existing), applied);
    }
}

/// <summary>F-RES-01: <c>planning.season.activated/completed/archived</c> → season state of every projected work area.</summary>
public sealed class ApplySeasonStatusHandler(IWorkAreaScopeStore store)
{
    public async Task<int> HandleAsync(SeasonStatusChange change, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var season = await store.GetSeasonAsync(change.SeasonId, cancellationToken);
        if (season is null)
        {
            store.AddSeason(SeasonScope.Create(change.SeasonId, change.ParishId, change.Status, change.Version, now));
        }
        else
        {
            if (change.ParishId is { } parishId)
            {
                season.ApplyParish(parishId);
            }

            if (!season.Apply(change.Status, change.Version, now))
            {
                return 0;
            }
        }

        var scopes = await store.ListBySeasonAsync(change.SeasonId, cancellationToken);
        foreach (var scope in scopes)
        {
            scope.ApplySeasonStatus(change.Status, now);
        }

        await store.SaveChangesAsync(cancellationToken);
        return scopes.Count;
    }
}

/// <summary>Reads and checks the work-area scope of the caller (spec §2.1 "Authorization": role + scope).</summary>
public sealed class WorkAreaAccess(IWorkAreaScopeStore store, BuildingBlocks.Security.ICurrentUser currentUser)
{
    public bool IsMaterialOfficer => currentUser.Role == BuildingBlocks.Security.GrottoWorksRoles.MaterialOfficer;

    public async Task<IReadOnlyCollection<Guid>?> ManagedAreaIdsAsync(Guid? seasonId, CancellationToken cancellationToken = default)
    {
        if (!IsMaterialOfficer) return null;
        return (await store.ListByParishAsync(RequireParish(), seasonId, cancellationToken))
            .Where(CanReadManagedArea).Select(area => area.WorkAreaId).ToList();
    }

    public bool CanReadManagedArea(WorkAreaScope scope) => IsVisible(scope) &&
        (currentUser.Role != BuildingBlocks.Security.GrottoWorksRoles.MaterialOfficer || scope.MaterialOfficerUserId == currentUser.UserId);

    public async Task<WorkAreaScope> ForManagementReadAsync(Guid workAreaId, CancellationToken cancellationToken = default)
    {
        var scope = await ForReadAsync(workAreaId, cancellationToken);
        if (!CanReadManagedArea(scope))
            throw DomainRuleException.NotFound("WORK_AREA_NOT_FOUND", "The work area does not exist or is outside your management scope.");
        return scope;
    }

    /// <summary>Any authenticated user of the same parish (ADMIN: any parish). Other parishes see 404.</summary>
    public async Task<WorkAreaScope> ForReadAsync(Guid workAreaId, CancellationToken cancellationToken = default)
    {
        var scope = await store.GetAsync(workAreaId, cancellationToken);
        if (scope is null || !IsVisible(scope))
        {
            throw DomainRuleException.NotFound("WORK_AREA_NOT_FOUND", "The work area does not exist or is outside your parish.");
        }

        return scope;
    }

    /// <summary>The material officer assigned to this work area, while the season is not archived (BR-23, BR-07).</summary>
    public async Task<WorkAreaScope> ForMaterialOfficerWriteAsync(Guid workAreaId, CancellationToken cancellationToken = default)
    {
        var scope = await ForReadAsync(workAreaId, cancellationToken);

        if (scope.MaterialOfficerUserId != currentUser.UserId)
        {
            throw DomainRuleException.Forbidden(
                "WORK_AREA_SCOPE_DENIED",
                "Only the material officer assigned to this work area can change its materials.");
        }

        EnsureSeasonOpen(scope);
        return scope;
    }

    /// <summary>
    /// 05/12/2026: like <see cref="ForMaterialOfficerWriteAsync"/> but still allowed after the season is COMPLETED — for the
    /// end-of-season flows that finish a season (parish returns, stocktakes, material-report verification, receipts).
    /// Only an ARCHIVED season is read-only.
    /// </summary>
    public async Task<WorkAreaScope> ForMaterialOfficerCloseoutAsync(Guid workAreaId, CancellationToken cancellationToken = default)
    {
        var scope = await ForReadAsync(workAreaId, cancellationToken);

        if (scope.MaterialOfficerUserId != currentUser.UserId)
        {
            throw DomainRuleException.Forbidden(
                "WORK_AREA_SCOPE_DENIED",
                "Only the material officer assigned to this work area can change its materials.");
        }

        EnsureWritable(scope);
        return scope;
    }

    /// <summary>The leader assigned to this work area, while the season is not archived (BR-29, BR-07).</summary>
    public async Task<WorkAreaScope> ForLeaderWriteAsync(Guid workAreaId, CancellationToken cancellationToken = default)
    {
        var scope = await ForReadAsync(workAreaId, cancellationToken);

        if (scope.LeaderUserId != currentUser.UserId)
        {
            throw DomainRuleException.Forbidden(
                "WORK_AREA_SCOPE_DENIED",
                "Only the leader assigned to this work area can decide on it.");
        }

        EnsureSeasonOpen(scope);
        return scope;
    }

    public static void EnsureWritable(WorkAreaScope scope)
    {
        if (scope.IsReadOnly)
        {
            throw new DomainRuleException("SEASON_READ_ONLY", "The season is archived; its data is read-only.");
        }
    }

    /// <summary>
    /// 05/12/2026: a COMPLETED season keeps its planning data read-only too (no new estimates, allocations, purchases,
    /// donations, tasks…). End-of-season flows must use the closeout variants / <see cref="EnsureWritable"/> instead.
    /// </summary>
    public static void EnsureSeasonOpen(WorkAreaScope scope)
    {
        if (scope.SeasonStatus is SeasonStatus.Archived)
        {
            throw new DomainRuleException("SEASON_READ_ONLY", "The season is archived; its data is read-only.");
        }

        if (scope.SeasonStatus is SeasonStatus.Completed)
        {
            throw new DomainRuleException(
                "SEASON_CLOSED",
                "The season is completed; its planning data is read-only.",
                DomainErrorKind.Conflict);
        }
    }

    public bool IsVisible(WorkAreaScope scope) =>
        currentUser.Role == BuildingBlocks.Security.GrottoWorksRoles.Admin || scope.ParishId == currentUser.ParishId;

    /// <summary>The caller's parish (ADMIN may pass any parish explicitly).</summary>
    public Guid RequireParish(Guid? requestedParishId = null)
    {
        if (currentUser.Role == BuildingBlocks.Security.GrottoWorksRoles.Admin && requestedParishId is { } any)
        {
            return any;
        }

        return currentUser.ParishId
            ?? throw DomainRuleException.Forbidden("PARISH_SCOPE_REQUIRED", "Your account is not attached to a parish.");
    }
}

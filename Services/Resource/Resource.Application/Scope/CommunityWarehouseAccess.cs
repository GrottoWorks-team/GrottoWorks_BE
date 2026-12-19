using BuildingBlocks.Security;
using Resource.Domain;
using Resource.Domain.Scope;

namespace Resource.Application.Scope;

public sealed class CommunityWarehouseAccess(IWorkAreaScopeStore scopes, ICurrentUser currentUser)
{
    public Guid RequireWriteParish()
    {
        if (currentUser.Role != GrottoWorksRoles.Community)
        {
            throw DomainRuleException.Forbidden(
                "COMMUNITY_SCOPE_REQUIRED",
                "Only the community committee can change its warehouse.");
        }

        _ = CommunityId;
        return currentUser.ParishId
            ?? throw DomainRuleException.Forbidden("COMMUNITY_SCOPE_REQUIRED", "Your account must be attached to a parish.");
    }

    public Guid CommunityId => currentUser.CommunityId is { } id && id != Guid.Empty
        ? id : throw DomainRuleException.Forbidden("COMMUNITY_SCOPE_REQUIRED", "A community is required.");

    public async Task<Guid> RequireReadCommunityAsync(Guid? requested = null, CancellationToken cancellationToken = default)
    {
        if (currentUser.Role == GrottoWorksRoles.Parish)
        {
            if (requested is not { } id || id == Guid.Empty)
                throw DomainRuleException.Validation("COMMUNITY_REQUIRED", "Choose a community warehouse.");
            var parishId = RequireReadParish();
            var areas = await scopes.ListByParishAsync(parishId, null, cancellationToken);
            if (!areas.Any(area => area.CommunityId == id))
                throw DomainRuleException.NotFound("COMMUNITY_NOT_FOUND", "The community does not exist in this parish's scope snapshots.");
            return id;
        }
        RequireWriteParish();
        if (requested is { } other && other != CommunityId)
            throw DomainRuleException.Forbidden("COMMUNITY_SCOPE_REQUIRED", "This warehouse belongs to another community.");
        return CommunityId;
    }

    public Guid RequireReadParish(Guid? requestedParishId = null)
    {
        if (currentUser.Role is not (GrottoWorksRoles.Community or GrottoWorksRoles.Parish))
            throw DomainRuleException.Forbidden("COMMUNITY_SCOPE_REQUIRED", "Community warehouse access is required.");
        return currentUser.ParishId
            ?? throw DomainRuleException.Forbidden("COMMUNITY_SCOPE_REQUIRED", "A parish is required.");
    }

    public async Task<(SeasonScope Season, Guid ParishId)> RequireWritableSeasonAsync(
        Guid seasonId,
        CancellationToken cancellationToken = default)
    {
        var parishId = RequireWriteParish();
        var season = await ReadSeasonAsync(seasonId, parishId, cancellationToken);
        if (season.Status == SeasonStatus.Archived)
        {
            throw new DomainRuleException("SEASON_READ_ONLY", "The season is archived; its data is read-only.");
        }

        // 05/12/2026: COMPLETED cũng là đã chốt — không tạo mới tồn đầu kỳ/điều chỉnh/phiếu mua/phân bổ.
        if (season.Status == SeasonStatus.Completed)
        {
            throw new DomainRuleException(
                "SEASON_CLOSED",
                "The season is completed; the community warehouse is read-only.",
                DomainErrorKind.Conflict);
        }

        return (season, parishId);
    }

    /// <summary>
    /// 05/12/2026: for the end-of-season flows that finish a season (parish returns, stocktakes) — only an ARCHIVED
    /// season is read-only, a COMPLETED one still accepts the closeout.
    /// </summary>
    public async Task<(SeasonScope Season, Guid ParishId)> RequireCloseoutSeasonAsync(
        Guid seasonId,
        CancellationToken cancellationToken = default)
    {
        var parishId = RequireWriteParish();
        var season = await ReadSeasonAsync(seasonId, parishId, cancellationToken);
        if (season.Status == SeasonStatus.Archived)
        {
            throw new DomainRuleException("SEASON_READ_ONLY", "The season is archived; its data is read-only.");
        }

        return (season, parishId);
    }

    public Task<SeasonScope> RequireReadableSeasonAsync(
        Guid seasonId,
        Guid parishId,
        CancellationToken cancellationToken = default) =>
        ReadSeasonAsync(seasonId, parishId, cancellationToken);

    public async Task<WorkAreaScope> RequireTargetAreaAsync(
        Guid workAreaId,
        Guid parishId,
        Guid seasonId,
        CancellationToken cancellationToken = default)
    {
        var scope = await scopes.GetAsync(workAreaId, cancellationToken);
        if (scope is null || scope.ParishId != parishId || scope.SeasonId != seasonId)
        {
            throw DomainRuleException.NotFound(
                "WORK_AREA_NOT_FOUND",
                "The work area does not exist in this parish and season.");
        }

        if (scope.CommunityId != CommunityId)
            throw DomainRuleException.Forbidden("COMMUNITY_SCOPE_REQUIRED", "The work area belongs to another community.");
        WorkAreaAccess.EnsureWritable(scope);
        return scope;
    }

    private async Task<SeasonScope> ReadSeasonAsync(Guid seasonId, Guid parishId, CancellationToken cancellationToken)
    {
        var season = await scopes.GetSeasonAsync(seasonId, cancellationToken)
            ?? throw DomainRuleException.NotFound("SEASON_NOT_FOUND", "The season does not exist.");
        if (season.ParishId is { } owner && owner != parishId)
        {
            throw DomainRuleException.NotFound("SEASON_NOT_FOUND", "The season does not exist in this parish.");
        }

        return season;
    }
}

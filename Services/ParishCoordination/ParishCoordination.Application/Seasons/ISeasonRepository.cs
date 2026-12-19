using ParishCoordination.Domain.Entities;

namespace ParishCoordination.Application.Seasons;

public interface ISeasonRepository
{
    Task<Season?> GetByIdAsync(
        Guid seasonId,
        CancellationToken cancellationToken = default);

    Task<Season?> GetByIdForUpdateAsync(
        Guid seasonId,
        CancellationToken cancellationToken = default);

    Task<bool> ExistsByNameAsync(
        Guid parishId,
        string name,
        CancellationToken cancellationToken = default,
        Guid? excludeSeasonId = null);

    Task<bool> ExistsByYearAsync(
        Guid parishId,
        int seasonYear,
        CancellationToken cancellationToken = default,
        Guid? excludeSeasonId = null);

    Task<bool> HasOverlappingActiveSeasonAsync(
        Guid parishId,
        DateOnly startDate,
        DateOnly endDate,
        Guid excludeSeasonId,
        CancellationToken cancellationToken = default);

    void Add(Season season);

    /// <summary>Stages <c>planning.season.cloned</c> so Resource/Readiness copy the work-area data (02/12/2026).</summary>
    Task StageSeasonClonedAsync(
        Season season,
        Guid sourceSeasonId,
        IReadOnlyList<(Guid SourceWorkAreaId, Guid TargetWorkAreaId)> areas,
        CancellationToken cancellationToken = default);

    Task SaveChangesAsync(CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<Season> Items, long TotalItems)> GetPagedAsync(
        Guid? parishId,
        int page,
        int size,
        string? sort,
        CancellationToken cancellationToken = default);
}

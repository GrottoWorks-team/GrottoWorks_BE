using ParishCoordination.Domain.Entities;

namespace ParishCoordination.Application.WorkAreas;

public sealed record WorkAreaActivationReadiness(
    int TotalWorkAreas,
    int IncompleteAssignments);

public interface IWorkAreaRepository
{
    void Add(WorkArea workArea);

    Task<bool> HasUserResponsibilitiesAsync(Guid userId, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Responsibility lookup is not implemented.");

    Task<(IReadOnlyList<WorkArea> Items, long TotalItems)> GetPagedByCommunityAsync(
        Guid seasonId, Guid communityId, int page, int size, string? sort, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Community-scoped paging is not implemented.");

    Task SaveChangesAsync(CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<WorkArea> Items, long TotalItems)> GetPagedByMaterialOfficerAsync(
        Guid seasonId, Guid materialOfficerId, int page, int size, string? sort, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Material-officer-scoped paging is not implemented.");


    Task<(IReadOnlyList<WorkArea> Items, long TotalItems)> GetPagedBySeasonIdAsync(
        Guid seasonId,
        int page,
        int size,
        string? sort,
        CancellationToken cancellationToken = default);

    Task<WorkArea?> GetByIdAsync(
        Guid workAreaId,
        CancellationToken cancellationToken = default);

    Task<WorkArea?> GetByIdForUpdateAsync(
        Guid workAreaId,
        CancellationToken cancellationToken = default);

    Task<WorkAreaActivationReadiness> GetActivationReadinessAsync(
        Guid seasonId,
        CancellationToken cancellationToken = default);
}

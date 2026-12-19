using Microsoft.EntityFrameworkCore;
using ParishCoordination.Application.WorkAreas.Scenes;
using ParishCoordination.Domain.Entities;
using ParishCoordination.Infrastructure.Data;

namespace ParishCoordination.Infrastructure.Repositories;

/// <summary>02/12/2026 (3D phase B): lưu scene 3D của khu vực + lịch sử phiên bản.</summary>
public sealed class WorkAreaSceneRepository(ParishCoordinationDbContext dbContext) : IWorkAreaSceneRepository
{
    public Task<WorkAreaScene?> GetAsync(Guid workAreaId, CancellationToken cancellationToken = default) =>
        dbContext.WorkAreaScenes
            .AsNoTracking()
            .FirstOrDefaultAsync(scene => scene.WorkAreaId == workAreaId, cancellationToken);

    public Task<WorkAreaScene?> GetForUpdateAsync(Guid workAreaId, CancellationToken cancellationToken = default) =>
        dbContext.WorkAreaScenes
            .FirstOrDefaultAsync(scene => scene.WorkAreaId == workAreaId, cancellationToken);

    public void Add(WorkAreaScene scene) => dbContext.WorkAreaScenes.Add(scene);

    public async Task<int> NextVersionNoAsync(Guid workAreaId, CancellationToken cancellationToken = default)
    {
        var last = await dbContext.SceneVersions
            .Where(version => version.WorkAreaId == workAreaId)
            .Select(version => (int?)version.VersionNo)
            .MaxAsync(cancellationToken);
        return (last ?? 0) + 1;
    }

    public void AddVersion(SceneVersion version) => dbContext.SceneVersions.Add(version);

    public async Task<IReadOnlyList<SceneVersion>> ListVersionsAsync(
        Guid workAreaId,
        CancellationToken cancellationToken = default) =>
        await dbContext.SceneVersions
            .AsNoTracking()
            .Where(version => version.WorkAreaId == workAreaId)
            .ToListAsync(cancellationToken);

    public Task<SceneVersion?> GetVersionAsync(Guid versionId, CancellationToken cancellationToken = default) =>
        dbContext.SceneVersions
            .AsNoTracking()
            .FirstOrDefaultAsync(version => version.Id == versionId, cancellationToken);

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new SceneConcurrencyException(exception);
        }
    }
}

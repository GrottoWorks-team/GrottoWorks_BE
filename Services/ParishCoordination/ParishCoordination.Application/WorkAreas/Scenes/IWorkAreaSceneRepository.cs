using ParishCoordination.Domain.Entities;

namespace ParishCoordination.Application.WorkAreas.Scenes;

public sealed class SceneConcurrencyException(Exception inner) : Exception("The work area scene was updated by another request.", inner);

public interface IWorkAreaSceneRepository
{
    Task<WorkAreaScene?> GetAsync(Guid workAreaId, CancellationToken cancellationToken = default);

    Task<WorkAreaScene?> GetForUpdateAsync(Guid workAreaId, CancellationToken cancellationToken = default);

    void Add(WorkAreaScene scene);

    Task<int> NextVersionNoAsync(Guid workAreaId, CancellationToken cancellationToken = default);

    void AddVersion(SceneVersion version);

    Task<IReadOnlyList<SceneVersion>> ListVersionsAsync(Guid workAreaId, CancellationToken cancellationToken = default);

    Task<SceneVersion?> GetVersionAsync(Guid versionId, CancellationToken cancellationToken = default);

    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}

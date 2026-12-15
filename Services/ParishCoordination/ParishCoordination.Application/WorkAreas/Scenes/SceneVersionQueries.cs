using BuildingBlocks.Security;
using BuildingBlocks.Web.Exceptions;
using Microsoft.AspNetCore.Http;
using ParishCoordination.Application.Seasons;

namespace ParishCoordination.Application.WorkAreas.Scenes;

/// <summary>Danh sách phiên bản đã lưu của scene (mới nhất trước) — dùng cho màn "Lịch sử thiết kế".</summary>
public sealed class ListSceneVersionsQueryHandler(
    IWorkAreaRepository workAreas,
    ISeasonRepository seasons,
    IWorkAreaSceneRepository scenes,
    ICurrentUser currentUser)
{
    public async Task<IReadOnlyList<SceneVersionSummaryDto>> HandleAsync(
        Guid workAreaId,
        CancellationToken cancellationToken = default)
    {
        var workArea = await workAreas.GetByIdAsync(workAreaId, cancellationToken)
            ?? throw new DomainException("WORK_AREA_NOT_FOUND", "The work area does not exist.", StatusCodes.Status404NotFound);

        var season = await seasons.GetByIdAsync(workArea.SeasonId, cancellationToken)
            ?? throw new DomainException("SEASON_NOT_FOUND", "The season does not exist.", StatusCodes.Status404NotFound);

        ParishAccess.EnsureSameParish(currentUser, season.ParishId);
        WorkAreaAccess.EnsureCanRead(currentUser, workArea);

        var versions = await scenes.ListVersionsAsync(workAreaId, cancellationToken);
        return versions
            .OrderByDescending(version => version.VersionNo)
            .Select(SceneVersionSummaryDto.From)
            .ToArray();
    }
}

/// <summary>Đọc một ảnh chụp scene bất biến (bản đã duyệt vẫn mở lại được sau khi sửa tiếp).</summary>
public sealed class GetSceneVersionQueryHandler(
    IWorkAreaSceneRepository scenes,
    IWorkAreaRepository workAreas,
    ISeasonRepository seasons,
    ICurrentUser currentUser)
{
    public async Task<SceneVersionDto> HandleAsync(Guid versionId, CancellationToken cancellationToken = default)
    {
        var version = await scenes.GetVersionAsync(versionId, cancellationToken)
            ?? throw new DomainException("SCENE_VERSION_NOT_FOUND", "The scene version does not exist.", StatusCodes.Status404NotFound);

        var workArea = await workAreas.GetByIdAsync(version.WorkAreaId, cancellationToken)
            ?? throw new DomainException("WORK_AREA_NOT_FOUND", "The work area does not exist.", StatusCodes.Status404NotFound);

        var season = await seasons.GetByIdAsync(workArea.SeasonId, cancellationToken)
            ?? throw new DomainException("SEASON_NOT_FOUND", "The season does not exist.", StatusCodes.Status404NotFound);

        ParishAccess.EnsureSameParish(currentUser, season.ParishId);
        WorkAreaAccess.EnsureCanRead(currentUser, workArea);

        return SceneVersionDto.From(version);
    }
}

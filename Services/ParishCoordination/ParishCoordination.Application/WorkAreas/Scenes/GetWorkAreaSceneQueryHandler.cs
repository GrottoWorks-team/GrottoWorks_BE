using BuildingBlocks.Security;
using BuildingBlocks.Web.Exceptions;
using Microsoft.AspNetCore.Http;
using ParishCoordination.Application.Seasons;

namespace ParishCoordination.Application.WorkAreas.Scenes;

/// <summary>
/// 02/12/2026 (3D phase B): đọc scene đã lưu của một khu vực.
/// Mọi vai trò trong cùng giáo xứ đều đọc được (trưởng khu, ban hành giáo, TNV xem lớp của mình);
/// khác giáo xứ → 403.
/// </summary>
public sealed class GetWorkAreaSceneQueryHandler(
    IWorkAreaRepository workAreas,
    ISeasonRepository seasons,
    IWorkAreaSceneRepository scenes,
    ICurrentUser currentUser)
{
    /// <summary>Trả null khi khu vực chưa từng lưu scene.</summary>
    public async Task<WorkAreaSceneDto?> HandleAsync(Guid workAreaId, CancellationToken cancellationToken = default)
    {
        var workArea = await workAreas.GetByIdAsync(workAreaId, cancellationToken)
            ?? throw new DomainException("WORK_AREA_NOT_FOUND", "The work area does not exist.", StatusCodes.Status404NotFound);

        var season = await seasons.GetByIdAsync(workArea.SeasonId, cancellationToken)
            ?? throw new DomainException("SEASON_NOT_FOUND", "The season does not exist.", StatusCodes.Status404NotFound);

        ParishAccess.EnsureSameParish(currentUser, season.ParishId);
        WorkAreaAccess.EnsureCanRead(currentUser, workArea);

        var scene = await scenes.GetAsync(workAreaId, cancellationToken);
        return scene is null ? null : WorkAreaSceneDto.From(scene);
    }
}

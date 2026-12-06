using System.Security.Cryptography;
using System.Text;
using BuildingBlocks.Security;
using BuildingBlocks.Web.Exceptions;
using Microsoft.AspNetCore.Http;
using ParishCoordination.Application.Seasons;
using ParishCoordination.Domain.Entities;
using ParishCoordination.Domain.Enums;

namespace ParishCoordination.Application.WorkAreas.Scenes;

public sealed record SaveWorkAreaSceneCommand(
    Guid WorkAreaId,
    int SchemaVersion,
    SceneDocumentDto Scene,
    string? Note,
    int? ExpectedRevision);

public enum SaveSceneOutcome
{
    Success,
    WorkAreaNotFound,
    SeasonArchived,
    RevisionConflict
}

public sealed record SaveWorkAreaSceneResult(
    SaveSceneOutcome Outcome,
    WorkAreaSceneDto? Scene = null,
    int CurrentRevision = 0,
    Guid? UpdatedByUserId = null,
    DateTimeOffset? UpdatedAt = null,
    bool VersionCreated = false)
{
    public static SaveWorkAreaSceneResult Success(WorkAreaSceneDto scene, bool versionCreated) =>
        new(SaveSceneOutcome.Success, scene, scene.Revision, scene.UpdatedByUserId, scene.UpdatedAt, versionCreated);

    public static SaveWorkAreaSceneResult NotFound() => new(SaveSceneOutcome.WorkAreaNotFound);

    public static SaveWorkAreaSceneResult Archived() => new(SaveSceneOutcome.SeasonArchived);

    public static SaveWorkAreaSceneResult Conflict(
        int currentRevision,
        Guid? updatedByUserId,
        DateTimeOffset? updatedAt) =>
        new(SaveSceneOutcome.RevisionConflict, null, currentRevision, updatedByUserId, updatedAt);
}

/// <summary>
/// 02/12/2026 (3D phase B): lưu scene của khu vực như một transaction — upsert bản hiện tại, ghi
/// thêm một <see cref="SceneVersion"/> bất biến khi nội dung thực sự đổi, và trả `revision` mới.
///
/// Quy tắc:
/// • Chỉ **trưởng khu của chính khu vực đó** (hoặc ADMIN/PARISH cùng giáo xứ) được sửa.
/// • `If-Match` lệch `Revision` → 409 `SCENE_REVISION_CONFLICT` kèm `currentRevision` (không tự ghi đè).
/// • Nội dung không đổi (cùng `contentHash`) → không tăng revision, không tạo version.
/// </summary>
public sealed class SaveWorkAreaSceneCommandHandler(
    IWorkAreaRepository workAreas,
    ISeasonRepository seasons,
    IWorkAreaSceneRepository scenes,
    ICurrentUser currentUser)
{
    public async Task<SaveWorkAreaSceneResult> HandleAsync(
        SaveWorkAreaSceneCommand command,
        CancellationToken cancellationToken = default)
    {
        var workArea = await workAreas.GetByIdAsync(command.WorkAreaId, cancellationToken);
        if (workArea is null)
        {
            return SaveWorkAreaSceneResult.NotFound();
        }

        var season = await seasons.GetByIdAsync(workArea.SeasonId, cancellationToken)
            ?? throw new DomainException("SEASON_NOT_FOUND", "The season does not exist.", StatusCodes.Status404NotFound);

        ParishAccess.EnsureSameParish(currentUser, season.ParishId);
        EnsureCanEditScene(workArea.LeaderUserId);

        if (season.Status is SeasonStatus.Archived or SeasonStatus.Completed)
        {
            return SaveWorkAreaSceneResult.Archived();
        }

        SceneDocumentRules.EnsureValid(command.Scene);

        var sceneJson = SceneDocumentRules.Serialize(command.Scene);
        var contentHash = Hash(sceneJson);
        var now = DateTimeOffset.UtcNow;
        var existing = await scenes.GetForUpdateAsync(command.WorkAreaId, cancellationToken);

        if (existing is null)
        {
            var created = WorkAreaScene.Create(
                command.WorkAreaId,
                command.SchemaVersion,
                sceneJson,
                contentHash,
                currentUser.UserId,
                now);
            scenes.Add(created);
            scenes.AddVersion(SceneVersion.Create(
                Guid.NewGuid(),
                command.WorkAreaId,
                1,
                command.SchemaVersion,
                sceneJson,
                contentHash,
                command.Note,
                currentUser.UserId,
                now));
            await scenes.SaveChangesAsync(cancellationToken);
            return SaveWorkAreaSceneResult.Success(WorkAreaSceneDto.From(created), versionCreated: true);
        }

        if (command.ExpectedRevision.HasValue && command.ExpectedRevision.Value != existing.Revision)
        {
            return SaveWorkAreaSceneResult.Conflict(existing.Revision, existing.UpdatedByUserId, existing.UpdatedAt);
        }

        if (existing.HasSameContent(contentHash))
        {
            // Bấm Lưu nhiều lần không tạo rác lịch sử.
            return SaveWorkAreaSceneResult.Success(WorkAreaSceneDto.From(existing), versionCreated: false);
        }

        existing.Apply(
            command.SchemaVersion,
            sceneJson,
            contentHash,
            currentUser.UserId,
            now);
        scenes.AddVersion(SceneVersion.Create(
            Guid.NewGuid(),
            command.WorkAreaId,
            await scenes.NextVersionNoAsync(command.WorkAreaId, cancellationToken),
            command.SchemaVersion,
            sceneJson,
            contentHash,
            command.Note,
            currentUser.UserId,
            now));

        try
        {
            await scenes.SaveChangesAsync(cancellationToken);
        }
        catch (SceneConcurrencyException)
        {
            var current = await scenes.GetAsync(command.WorkAreaId, cancellationToken);
            return SaveWorkAreaSceneResult.Conflict(
                current?.Revision ?? existing.Revision,
                current?.UpdatedByUserId,
                current?.UpdatedAt);
        }

        return SaveWorkAreaSceneResult.Success(WorkAreaSceneDto.From(existing), versionCreated: true);
    }

    private void EnsureCanEditScene(Guid? leaderUserId)
    {
        var role = currentUser.Role;
        if (string.Equals(role, GrottoWorksRoles.Admin, StringComparison.Ordinal) ||
            string.Equals(role, GrottoWorksRoles.Parish, StringComparison.Ordinal))
        {
            return;
        }

        if (string.Equals(role, GrottoWorksRoles.Leader, StringComparison.Ordinal) &&
            leaderUserId == currentUser.UserId)
        {
            return;
        }

        throw new DomainException(
            "WORK_AREA_ACCESS_DENIED",
            "Only the assigned leader can edit this work area's design.",
            StatusCodes.Status403Forbidden);
    }

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}

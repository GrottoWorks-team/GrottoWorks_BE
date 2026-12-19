using ParishCoordination.Domain.Entities;

namespace ParishCoordination.Application.WorkAreas.Scenes;

/// <summary>Scene hiện tại của khu vực (đã lưu) — `revision` là giá trị dùng cho `If-Match`.</summary>
public sealed record WorkAreaSceneDto(
    Guid WorkAreaId,
    int Revision,
    int SchemaVersion,
    string ContentHash,
    SceneDocumentDto Scene,
    Guid UpdatedByUserId,
    DateTimeOffset UpdatedAt)
{
    public static WorkAreaSceneDto From(WorkAreaScene scene) =>
        new(
            scene.WorkAreaId,
            scene.Revision,
            scene.SchemaVersion,
            scene.ContentHash,
            SceneDocumentRules.TryParse(scene.SceneJson) ?? new SceneDocumentDto(1, [], []),
            scene.UpdatedByUserId,
            scene.UpdatedAt);
}

/// <summary>Metadata một phiên bản đã lưu (không kèm scene để danh sách nhẹ).</summary>
public sealed record SceneVersionSummaryDto(
    Guid Id,
    Guid WorkAreaId,
    int VersionNo,
    int SchemaVersion,
    string ContentHash,
    string? Note,
    Guid CreatedByUserId,
    DateTimeOffset CreatedAt)
{
    public static SceneVersionSummaryDto From(SceneVersion version) =>
        new(
            version.Id,
            version.WorkAreaId,
            version.VersionNo,
            version.SchemaVersion,
            version.ContentHash,
            version.Note,
            version.CreatedByUserId,
            version.CreatedAt);
}

/// <summary>Ảnh chụp bất biến kèm scene đầy đủ.</summary>
public sealed record SceneVersionDto(
    Guid Id,
    Guid WorkAreaId,
    int VersionNo,
    int SchemaVersion,
    string ContentHash,
    string? Note,
    Guid CreatedByUserId,
    DateTimeOffset CreatedAt,
    SceneDocumentDto Scene)
{
    public static SceneVersionDto From(SceneVersion version) =>
        new(
            version.Id,
            version.WorkAreaId,
            version.VersionNo,
            version.SchemaVersion,
            version.ContentHash,
            version.Note,
            version.CreatedByUserId,
            version.CreatedAt,
            SceneDocumentRules.TryParse(version.SceneJson) ?? new SceneDocumentDto(1, [], []));
}

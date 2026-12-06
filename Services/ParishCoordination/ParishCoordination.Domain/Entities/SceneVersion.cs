namespace ParishCoordination.Domain.Entities;

/// <summary>
/// 02/12/2026 (3D phase B): một **ảnh chụp bất biến** của scene 3D tại thời điểm Lưu — để bản đã duyệt
/// luôn tái tạo được dù khu vực tiếp tục được sửa. Không sao chép file `.glb`; scene chỉ giữ
/// `assetId` tham chiếu tới catalog model.
/// </summary>
public sealed class SceneVersion
{
    private SceneVersion()
    {
    }

    public Guid Id { get; private set; }

    public Guid WorkAreaId { get; private set; }

    /// <summary>Số thứ tự tăng dần trong một khu vực (1, 2, 3...).</summary>
    public int VersionNo { get; private set; }

    public int SchemaVersion { get; private set; }

    public string SceneJson { get; private set; } = "{}";

    public string ContentHash { get; private set; } = string.Empty;

    /// <summary>Ghi chú của người lưu (vd "Trước khi thi công phần móng").</summary>
    public string? Note { get; private set; }

    public Guid CreatedByUserId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static SceneVersion Create(
        Guid id,
        Guid workAreaId,
        int versionNo,
        int schemaVersion,
        string sceneJson,
        string contentHash,
        string? note,
        Guid createdByUserId,
        DateTimeOffset createdAt) =>
        new()
        {
            Id = id,
            WorkAreaId = workAreaId,
            VersionNo = versionNo,
            SchemaVersion = schemaVersion,
            SceneJson = sceneJson,
            ContentHash = contentHash,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            CreatedByUserId = createdByUserId,
            CreatedAt = createdAt.ToUniversalTime()
        };
}

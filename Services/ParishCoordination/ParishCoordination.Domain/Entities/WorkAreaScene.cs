namespace ParishCoordination.Domain.Entities;

/// <summary>
/// 02/12/2026 (3D phase B): bản thiết kế 3D **đã lưu** của một khu vực công tác — đúng một dòng/khu vực.
///
/// Trước đây trình dựng 3D chỉ lưu trong `localStorage` của từng trình duyệt: trưởng khu dựng trên máy này
/// thì máy khác (và app TNV) không thấy. Aggregate này là nguồn sự thật trên server:
/// • <see cref="SceneJson"/> giữ tài liệu scene hiện tại (layers + items), cột `jsonb`.
/// • <see cref="Revision"/> là giá trị `If-Match`; mỗi lần lưu thật sự thay đổi nội dung thì tăng 1.
/// • <see cref="ContentHash"/> để bỏ qua lần lưu không đổi nội dung (không spam version).
/// Lịch sử bất biến nằm ở <see cref="SceneVersion"/>.
/// </summary>
public sealed class WorkAreaScene
{
    private WorkAreaScene()
    {
    }

    public Guid WorkAreaId { get; private set; }

    /// <summary>`schemaVersion` của tài liệu JSON (xem `SCENE_SCHEMA_VERSION` bên FE).</summary>
    public int SchemaVersion { get; private set; }

    /// <summary>Tài liệu scene dạng JSON (cột `jsonb`).</summary>
    public string SceneJson { get; private set; } = "{}";

    /// <summary>SHA-256 (hex) của <see cref="SceneJson"/> đã chuẩn hoá.</summary>
    public string ContentHash { get; private set; } = string.Empty;

    /// <summary>Bộ đếm dùng cho `If-Match`/ETag — không phải số phiên bản lịch sử.</summary>
    public int Revision { get; private set; }

    public Guid UpdatedByUserId { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static WorkAreaScene Create(
        Guid workAreaId,
        int schemaVersion,
        string sceneJson,
        string contentHash,
        Guid updatedByUserId,
        DateTimeOffset updatedAt) =>
        new()
        {
            WorkAreaId = workAreaId,
            SchemaVersion = schemaVersion,
            SceneJson = sceneJson,
            ContentHash = contentHash,
            Revision = 1,
            UpdatedByUserId = updatedByUserId,
            UpdatedAt = updatedAt.ToUniversalTime()
        };

    /// <summary>Ghi nội dung mới (chỉ gọi sau khi đã kiểm `Revision` và thấy nội dung khác).</summary>
    public void Apply(
        int schemaVersion,
        string sceneJson,
        string contentHash,
        Guid updatedByUserId,
        DateTimeOffset updatedAt)
    {
        SchemaVersion = schemaVersion;
        SceneJson = sceneJson;
        ContentHash = contentHash;
        UpdatedByUserId = updatedByUserId;
        UpdatedAt = updatedAt.ToUniversalTime();
        Revision++;
    }

    /// <summary>true khi nội dung gửi lên trùng bản đang lưu → không tạo version mới.</summary>
    public bool HasSameContent(string contentHash) =>
        string.Equals(ContentHash, contentHash, StringComparison.Ordinal);
}

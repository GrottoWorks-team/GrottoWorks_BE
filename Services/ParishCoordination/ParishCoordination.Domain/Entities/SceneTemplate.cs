namespace ParishCoordination.Domain.Entities;

public enum SceneTemplateStatus
{
    Draft,
    Published,
    Deprecated
}

/// <summary>Lỗi quy tắc của template — Application dịch sang `DomainException` 422.</summary>
public sealed class SceneTemplateRuleException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>
/// 03/12/2026: **template công trình dùng chung** — một scene nhiều lớp (layers + items) do trưởng khu
/// dựng xong rồi chia sẻ lên hệ thống để khu vực khác áp dụng lại.
///
/// Khác với <see cref="WorkAreaScene"/> (bản thiết kế của đúng một khu vực, gắn chặt với khu vực đó):
/// • <see cref="SceneJson"/> là bản sao độc lập — sửa template không ảnh hưởng khu vực đã áp dụng, và
///   sửa khu vực không đổi template.
/// • `Published` = dùng chung cho mọi giáo xứ; `Draft` chỉ người tạo thấy; `Deprecated` ngừng cho áp mới.
/// • <see cref="LayerCount"/>/<see cref="ItemCount"/> lưu sẵn để danh sách không phải parse JSON.
/// </summary>
public sealed class SceneTemplate
{
    public const int MaxNameLength = 120;
    public const int MaxDescriptionLength = 500;

    private SceneTemplate()
    {
    }

    public Guid Id { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public string? Description { get; private set; }

    public int SchemaVersion { get; private set; }

    /// <summary>Tài liệu scene (layers + items) dạng JSON, cột `jsonb`.</summary>
    public string SceneJson { get; private set; } = "{}";

    /// <summary>SHA-256 (hex) của <see cref="SceneJson"/> — chặn chia sẻ trùng nội dung.</summary>
    public string ContentHash { get; private set; } = string.Empty;

    public int LayerCount { get; private set; }

    public int ItemCount { get; private set; }

    public SceneTemplateStatus Status { get; private set; }

    /// <summary>Khu vực nguồn (nếu có) — chỉ để truy vết, không ràng buộc khoá ngoại.</summary>
    public Guid? SourceWorkAreaId { get; private set; }

    /// <summary>Giáo xứ của người chia sẻ — để hiển thị nguồn và lọc theo giáo xứ khi cần.</summary>
    public Guid? SourceParishId { get; private set; }

    public Guid CreatedByUserId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? PublishedAt { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public static SceneTemplate Create(
        Guid id,
        string name,
        string? description,
        int schemaVersion,
        string sceneJson,
        string contentHash,
        int layerCount,
        int itemCount,
        Guid? sourceWorkAreaId,
        Guid? sourceParishId,
        Guid createdByUserId,
        bool publish,
        DateTimeOffset createdAt)
    {
        if (id == Guid.Empty || createdByUserId == Guid.Empty)
        {
            throw new SceneTemplateRuleException(
                "SCENE_TEMPLATE_IDENTITY_INVALID",
                "Template and creator IDs are required.");
        }

        if (string.IsNullOrWhiteSpace(sceneJson))
        {
            throw new SceneTemplateRuleException("SCENE_TEMPLATE_SCENE_REQUIRED", "A scene document is required.");
        }

        if (layerCount <= 0 || itemCount <= 0)
        {
            throw new SceneTemplateRuleException(
                "SCENE_TEMPLATE_EMPTY",
                "A shared template must contain at least one layer and one item.");
        }

        var now = createdAt.ToUniversalTime();
        return new SceneTemplate
        {
            Id = id,
            Name = NormalizeName(name),
            Description = NormalizeDescription(description),
            SchemaVersion = schemaVersion,
            SceneJson = sceneJson,
            ContentHash = contentHash,
            LayerCount = layerCount,
            ItemCount = itemCount,
            Status = publish ? SceneTemplateStatus.Published : SceneTemplateStatus.Draft,
            SourceWorkAreaId = sourceWorkAreaId,
            SourceParishId = sourceParishId,
            CreatedByUserId = createdByUserId,
            CreatedAt = now,
            PublishedAt = publish ? now : null
        };
    }

    /// <summary>Chỉ đổi được tên/mô tả; nội dung scene là bất biến sau khi tạo (chia sẻ lại = tạo bản mới).</summary>
    public void Rename(string name, string? description, DateTimeOffset updatedAt)
    {
        Name = NormalizeName(name);
        Description = NormalizeDescription(description);
        UpdatedAt = updatedAt.ToUniversalTime();
    }

    public void Publish(DateTimeOffset at)
    {
        if (Status is SceneTemplateStatus.Published)
        {
            return;
        }

        Status = SceneTemplateStatus.Published;
        PublishedAt ??= at.ToUniversalTime();
        UpdatedAt = at.ToUniversalTime();
    }

    public void Deprecate(DateTimeOffset at)
    {
        if (Status is SceneTemplateStatus.Deprecated)
        {
            return;
        }

        Status = SceneTemplateStatus.Deprecated;
        UpdatedAt = at.ToUniversalTime();
    }

    public bool IsVisibleTo(Guid userId, bool isAdmin) =>
        Status is SceneTemplateStatus.Published || isAdmin || CreatedByUserId == userId;

    private static string NormalizeName(string? name)
    {
        var value = (name ?? string.Empty).Trim();
        if (value.Length is 0 or > MaxNameLength)
        {
            throw new SceneTemplateRuleException(
                "SCENE_TEMPLATE_NAME_INVALID",
                $"The template name must be 1-{MaxNameLength} characters.");
        }

        return value;
    }

    private static string? NormalizeDescription(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            return null;
        }

        var value = description.Trim();
        if (value.Length > MaxDescriptionLength)
        {
            throw new SceneTemplateRuleException(
                "SCENE_TEMPLATE_DESCRIPTION_INVALID",
                $"The description must be at most {MaxDescriptionLength} characters.");
        }

        return value;
    }
}

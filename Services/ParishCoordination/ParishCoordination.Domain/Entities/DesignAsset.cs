
namespace ParishCoordination.Domain.Entities;

public enum DesignAssetStatus
{
    Draft,
    Published,
    Deprecated
}

/// <summary>
/// 02/12/2026 (3D giai đoạn C): một mẫu model 3D trong catalog dùng chung do ADMIN quản lý.
///
/// • <see cref="Code"/> là mã ổn định — chính là `SceneItem.assetId` trong bản thiết kế, nên
///   đổi tên/ảnh không làm hỏng scene đã lưu.
/// • File `.glb` và ảnh thumbnail nằm ở file service (`purpose = DesignAsset`); entity chỉ giữ id.
/// • `Published` là bất biến: sửa mẫu đã phát hành phải tạo mẫu mới (mã mới) để bản đã duyệt
///   không bị đổi nội dung. `Deprecated` chỉ ngừng cho chọn mới, scene cũ vẫn tải được.
/// </summary>
public sealed class DesignAsset
{
    private DesignAsset()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>Mã ổn định (chữ thường, số, gạch ngang) — dùng làm `assetId` trong scene.</summary>
    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public string Category { get; private set; } = string.Empty;

    public Guid GlbFileId { get; private set; }

    public Guid? ThumbnailFileId { get; private set; }

    /// <summary>Kích thước thật (mét) để chuẩn hoá 1 unit = 1 m khi nạp model.</summary>
    public decimal RealWidthM { get; private set; }

    public decimal RealHeightM { get; private set; }

    public decimal RealDepthM { get; private set; }

    /// <summary>Gốc toạ độ của model — hiện chỉ hỗ trợ tâm đáy.</summary>
    public string Anchor => "BASE_CENTER";

    public string? License { get; private set; }

    public string? SourceUrl { get; private set; }

    public DesignAssetStatus Status { get; private set; }

    public int Version { get; private set; }

    public Guid CreatedByUserId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public static DesignAsset CreateDraft(
        Guid id,
        string code,
        string name,
        string category,
        Guid glbFileId,
        Guid? thumbnailFileId,
        decimal realWidthM,
        decimal realHeightM,
        decimal realDepthM,
        string? license,
        string? sourceUrl,
        Guid createdByUserId,
        DateTimeOffset createdAt)
    {
        if (id == Guid.Empty || createdByUserId == Guid.Empty)
        {
            throw new DesignAssetRuleException("DESIGN_ASSET_IDENTITY_INVALID", "Asset and creator IDs are required.");
        }

        if (glbFileId == Guid.Empty)
        {
            throw new DesignAssetRuleException("DESIGN_ASSET_FILE_REQUIRED", "A .glb file is required.");
        }

        return new DesignAsset
        {
            Id = id,
            Code = NormalizeCode(code),
            Name = NormalizeName(name),
            Category = NormalizeCategory(category),
            GlbFileId = glbFileId,
            ThumbnailFileId = thumbnailFileId,
            RealWidthM = NormalizeDimension(realWidthM, "width"),
            RealHeightM = NormalizeDimension(realHeightM, "height"),
            RealDepthM = NormalizeDimension(realDepthM, "depth"),
            License = NormalizeOptional(license, 120),
            SourceUrl = NormalizeOptional(sourceUrl, 400),
            Status = DesignAssetStatus.Draft,
            Version = 1,
            CreatedByUserId = createdByUserId,
            CreatedAt = createdAt.ToUniversalTime()
        };
    }

    /// <summary>Chỉ sửa được khi còn DRAFT — mẫu đã PUBLISHED là bất biến.</summary>
    public void UpdateDraft(
        string? name,
        string? category,
        Guid? glbFileId,
        Guid? thumbnailFileId,
        decimal? realWidthM,
        decimal? realHeightM,
        decimal? realDepthM,
        string? license,
        string? sourceUrl,
        DateTimeOffset updatedAt)
    {
        if (Status is not DesignAssetStatus.Draft)
        {
            throw new DesignAssetRuleException(
                "DESIGN_ASSET_IMMUTABLE",
                "A published asset is immutable; create a new asset with a new code instead.");
        }

        Name = name is null ? Name : NormalizeName(name);
        Category = category is null ? Category : NormalizeCategory(category);
        if (glbFileId.HasValue)
        {
            if (glbFileId.Value == Guid.Empty)
            {
                throw new DesignAssetRuleException("DESIGN_ASSET_FILE_REQUIRED", "A .glb file is required.");
            }

            GlbFileId = glbFileId.Value;
        }

        if (thumbnailFileId.HasValue)
        {
            ThumbnailFileId = thumbnailFileId.Value == Guid.Empty ? null : thumbnailFileId.Value;
        }

        RealWidthM = realWidthM.HasValue ? NormalizeDimension(realWidthM.Value, "width") : RealWidthM;
        RealHeightM = realHeightM.HasValue ? NormalizeDimension(realHeightM.Value, "height") : RealHeightM;
        RealDepthM = realDepthM.HasValue ? NormalizeDimension(realDepthM.Value, "depth") : RealDepthM;
        if (license is not null) License = NormalizeOptional(license, 120);
        if (sourceUrl is not null) SourceUrl = NormalizeOptional(sourceUrl, 400);

        UpdatedAt = updatedAt.ToUniversalTime();
        Version++;
    }

    public void Publish(DateTimeOffset updatedAt)
    {
        if (Status is DesignAssetStatus.Published)
        {
            return;
        }

        if (Status is DesignAssetStatus.Deprecated)
        {
            throw new DesignAssetRuleException("DESIGN_ASSET_INVALID_STATE", "A deprecated asset cannot be published again.");
        }

        Status = DesignAssetStatus.Published;
        UpdatedAt = updatedAt.ToUniversalTime();
        Version++;
    }

    public void Deprecate(DateTimeOffset updatedAt)
    {
        if (Status is not DesignAssetStatus.Published)
        {
            throw new DesignAssetRuleException("DESIGN_ASSET_INVALID_STATE", "Only a published asset can be deprecated.");
        }

        Status = DesignAssetStatus.Deprecated;
        UpdatedAt = updatedAt.ToUniversalTime();
        Version++;
    }

    private static string NormalizeCode(string? code)
    {
        var value = (code ?? string.Empty).Trim().ToLowerInvariant();
        if (value.Length is < 2 or > 50)
        {
            throw new DesignAssetRuleException("DESIGN_ASSET_CODE_INVALID", "Asset code must contain 2 to 50 characters.");
        }

        foreach (var character in value)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character != '-')
            {
                throw new DesignAssetRuleException("DESIGN_ASSET_CODE_INVALID", "Asset code may contain only a-z, 0-9 and '-'.");
            }
        }

        if (!char.IsAsciiLetterOrDigit(value[0]))
        {
            throw new DesignAssetRuleException("DESIGN_ASSET_CODE_INVALID", "Asset code must start with a letter or digit.");
        }

        return value;
    }

    private static string NormalizeName(string? name)
    {
        var value = (name ?? string.Empty).Trim();
        if (value.Length is < 1 or > 120)
        {
            throw new DesignAssetRuleException("DESIGN_ASSET_NAME_INVALID", "Asset name must contain 1 to 120 characters.");
        }

        return value;
    }

    private static string NormalizeCategory(string? category)
    {
        var value = (category ?? string.Empty).Trim();
        if (value.Length is < 1 or > 60)
        {
            throw new DesignAssetRuleException("DESIGN_ASSET_CATEGORY_INVALID", "Asset category must contain 1 to 60 characters.");
        }

        return value;
    }

    private static decimal NormalizeDimension(decimal value, string field)
    {
        if (value is <= 0 or > 500)
        {
            throw new DesignAssetRuleException(
                "DESIGN_ASSET_DIMENSION_INVALID",
                $"Real {field} must be between 0 and 500 metres.");
        }

        return decimal.Round(value, 3);
    }

    private static string? NormalizeOptional(string? value, int maxLength)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        if (trimmed.Length > maxLength)
        {
            throw new DesignAssetRuleException("DESIGN_ASSET_TEXT_TOO_LONG", $"Text fields must be at most {maxLength} characters.");
        }

        return trimmed;
    }
}

/// <summary>
/// 02/12/2026: lỗi quy tắc của catalog 3D — Domain không tham chiếu BuildingBlocks nên giữ exception
/// riêng; tầng Application đổi thành `DomainException` 422 kèm đúng mã lỗi cho client.
/// </summary>
public sealed class DesignAssetRuleException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

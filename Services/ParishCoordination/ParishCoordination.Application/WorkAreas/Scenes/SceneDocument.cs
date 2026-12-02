using System.Text.Json;
using BuildingBlocks.Web.Exceptions;
using Microsoft.AspNetCore.Http;

namespace ParishCoordination.Application.WorkAreas.Scenes;

/// <summary>
/// 02/12/2026 (3D phase B): tài liệu scene 3D do trình dựng gửi lên.
/// Chỉ gồm **bố cục** (lớp + item + transform); model `.glb` do catalog riêng cung cấp theo `assetId`.
/// </summary>
public sealed record SceneLayerDto(
    string Id,
    string Name,
    int Order,
    bool Visible,
    bool Locked,
    IReadOnlyList<Guid>? TaskIds);

/// <summary>
/// Một model trong scene. <c>Name</c> là tên hiển thị do người dùng đặt (tuỳ chọn, không đổi
/// <c>AssetId</c>); <c>Locked</c> khoá riêng model để trình dựng không kéo/xoá/nhân bản.
/// Hai trường này thêm 02/12/2026 theo kiểu additive: tài liệu cũ không có vẫn đọc được.
/// </summary>
public sealed record SceneItemDto(
    string Id,
    string AssetId,
    string LayerId,
    IReadOnlyList<double>? Position,
    IReadOnlyList<double>? Rotation,
    IReadOnlyList<double>? Scale,
    string? Name = null,
    bool? Locked = null);

public sealed record SceneDocumentDto(
    int SchemaVersion,
    IReadOnlyList<SceneLayerDto>? Layers,
    IReadOnlyList<SceneItemDto>? Items);

/// <summary>Quy tắc kiểm tài liệu scene ở server — không tin client.</summary>
public static class SceneDocumentRules
{
    public const int SupportedSchemaVersion = 1;
    public const int MaxLayers = 100;
    public const int MaxItems = 5000;
    public const int MaxJsonBytes = 2 * 1024 * 1024;
    public const int MaxNameLength = 120;
    public const double MaxScale = 1000d;

    /// <summary>Chuẩn hoá JSON để `contentHash` ổn định giữa các lần lưu không đổi nội dung.</summary>
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    public static string Serialize(SceneDocumentDto document) =>
        JsonSerializer.Serialize(document, JsonOptions);

    public static SceneDocumentDto? TryParse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<SceneDocumentDto>(json, JsonOptions);
        }
        catch (JsonException)
        {
            throw Invalid("SCENE_JSON_INVALID", "The scene document is not valid JSON.");
        }
    }

    /// <summary>Kiểm cấu trúc tài liệu; sai thì 422 kèm mã lỗi để UI hiển thị đúng chỗ.</summary>
    public static void EnsureValid(SceneDocumentDto document)
    {
        if (document.SchemaVersion != SupportedSchemaVersion)
        {
            throw Invalid(
                "SCENE_SCHEMA_UNSUPPORTED",
                $"Scene schema version {document.SchemaVersion} is not supported (expected {SupportedSchemaVersion}).");
        }

        var layers = document.Layers ?? [];
        var items = document.Items ?? [];

        if (layers.Count > MaxLayers)
        {
            throw Invalid("SCENE_LIMIT_EXCEEDED", $"A scene can hold at most {MaxLayers} layers.");
        }

        if (items.Count > MaxItems)
        {
            throw Invalid("SCENE_LIMIT_EXCEEDED", $"A scene can hold at most {MaxItems} items.");
        }

        var layerIds = new HashSet<string>(StringComparer.Ordinal);
        var orders = new HashSet<int>();
        foreach (var layer in layers)
        {
            RequireId(layer.Id, "layer");
            if (!layerIds.Add(layer.Id))
            {
                throw Invalid("SCENE_INVALID", $"Duplicate layer id '{layer.Id}'.");
            }

            if (!orders.Add(layer.Order))
            {
                throw Invalid("SCENE_INVALID", $"Duplicate layer order {layer.Order}.");
            }

            if (string.IsNullOrWhiteSpace(layer.Name) || layer.Name.Trim().Length > 120)
            {
                throw Invalid("SCENE_INVALID", $"Layer '{layer.Id}' must have a name of 1-120 characters.");
            }
        }

        var itemIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            RequireId(item.Id, "item");
            if (!itemIds.Add(item.Id))
            {
                throw Invalid("SCENE_INVALID", $"Duplicate item id '{item.Id}'.");
            }

            if (string.IsNullOrWhiteSpace(item.AssetId))
            {
                throw Invalid("SCENE_INVALID", $"Item '{item.Id}' must reference an asset.");
            }

            if (!layerIds.Contains(item.LayerId))
            {
                throw Invalid("SCENE_INVALID", $"Item '{item.Id}' points to unknown layer '{item.LayerId}'.");
            }

            if (item.Name is not null && (item.Name.Trim().Length is 0 or > MaxNameLength))
            {
                throw Invalid("SCENE_INVALID", $"Item '{item.Id}' name must be 1-{MaxNameLength} characters when set.");
            }

            RequireVector(item.Position, "position", item.Id, allowZero: true);
            RequireVector(item.Rotation, "rotation", item.Id, allowZero: true);
            RequireVector(item.Scale, "scale", item.Id, allowZero: false);
        }

        var size = System.Text.Encoding.UTF8.GetByteCount(Serialize(document));
        if (size > MaxJsonBytes)
        {
            throw Invalid("SCENE_TOO_LARGE", $"The scene document exceeds {MaxJsonBytes} bytes.");
        }
    }

    private static void RequireId(string? id, string kind)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 64)
        {
            throw Invalid("SCENE_INVALID", $"Every {kind} needs an id of 1-64 characters.");
        }
    }

    private static void RequireVector(IReadOnlyList<double>? vector, string field, string itemId, bool allowZero)
    {
        if (vector is not { Count: 3 })
        {
            throw Invalid("SCENE_INVALID", $"Item '{itemId}' must have a three-number {field}.");
        }

        foreach (var value in vector)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                throw Invalid("SCENE_INVALID", $"Item '{itemId}' has a non-finite {field} value.");
            }

            if (!allowZero && (value <= 0 || value > MaxScale))
            {
                throw Invalid("SCENE_INVALID", $"Item '{itemId}' must have a {field} between 0 and {MaxScale}.");
            }
        }
    }

    private static DomainException Invalid(string code, string detail) =>
        new(code, detail, StatusCodes.Status422UnprocessableEntity);
}

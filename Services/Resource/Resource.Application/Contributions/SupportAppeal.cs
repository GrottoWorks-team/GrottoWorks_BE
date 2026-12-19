namespace Resource.Application.Contributions;

/// <summary>Một dòng vật tư của yêu cầu hỗ trợ (snapshot từ TaskExecution).</summary>
public sealed record SupportAppealMaterial(Guid MaterialId, decimal RequiredQuantity);

/// <summary>
/// Snapshot của một yêu cầu hỗ trợ (`support_request`) do TaskExecution sở hữu.
/// <see cref="SupportType"/> = `MATERIAL_DONATION` (kêu gọi quyên góp) hoặc `MATERIAL` (điều chuyển/cho mượn).
/// <see cref="Status"/> = `PLANNING` | `PUBLISHED` | `PARTIALLY_FULFILLED` | `FULFILLED` | `CLOSED` | `CANCELLED`.
/// </summary>
public sealed record SupportAppealSnapshot(
    Guid Id,
    Guid SeasonId,
    Guid WorkAreaId,
    string SupportType,
    string Status,
    IReadOnlyList<SupportAppealMaterial> Materials)
{
    public bool IsMaterialDonation =>
        Matches(SupportType, "MATERIAL_DONATION");

    public bool IsOpen =>
        Matches(Status, "PUBLISHED") || Matches(Status, "PARTIALLY_FULFILLED");

    /// <summary>So khớp không phân biệt hoa/thường và bỏ dấu gạch dưới (`MATERIALDONATION` ~ `MATERIAL_DONATION`).</summary>
    private static bool Matches(string? value, string expected) =>
        value is not null &&
        string.Equals(value.Replace("_", string.Empty), expected.Replace("_", string.Empty), StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// 03/12/2026: đọc yêu cầu hỗ trợ từ TaskExecution (gọi nội bộ). Trả `null` khi yêu cầu không tồn tại.
/// Ném <see cref="SupportAppealLookupUnavailableException"/> khi không gọi được — luật "quyên góp phải có yêu cầu"
/// nên fail-closed: không xác minh được thì không cho cam kết.
/// </summary>
public interface ISupportAppealLookup
{
    Task<SupportAppealSnapshot?> FindAsync(Guid supportRequestId, CancellationToken cancellationToken = default);
}

public sealed class SupportAppealLookupUnavailableException(string message, Exception? inner = null)
    : Exception(message, inner);

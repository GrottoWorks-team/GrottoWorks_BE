using System.Text.Json;
using TaskExecution.Application.Scopes;
using TaskExecution.Domain;
using TaskExecution.Domain.Support;

namespace TaskExecution.Application.Support;

/// <summary>Kết quả đồng bộ ngay sau khi MO xác nhận nhận vật tư (02/12/2026).</summary>
public sealed record SupportReceiptReconciliationDto(
    Guid SupportRequestId,
    string Status,
    int Version,
    SupportResponseMaterialDto Item);

/// <summary>
/// <c>reconcileSupportMaterialReceipt</c> (02/12/2026) — MO vừa xác nhận nhận hàng ở Resource; gọi endpoint này để
/// TaskExecution kéo snapshot <c>support_transfer</c> ngay (thay vì chờ consumer/worker tới 15 giây) và trả trạng thái
/// mới của yêu cầu. Chỉ LEADER/MO đọc được khu đích; mọi sai lệch dữ liệu Resource vẫn rơi về 503
/// <c>SUPPORT_TRANSFER_SYNC_PENDING</c> để worker thử lại sau.
/// </summary>
public sealed class ReconcileSupportMaterialReceiptHandler(
    ISupportMaterialSyncStore store,
    SupportTransferSynchronization synchronization,
    ISupportRequestRepository requests,
    TaskScopeAccess scopes)
{
    public async Task<SupportReceiptReconciliationDto> HandleAsync(Guid itemId, CancellationToken ct = default)
    {
        if (itemId == Guid.Empty)
        {
            throw DomainRuleException.Validation("SUPPORT_RESPONSE_MATERIAL_REQUIRED", "A material offer id is required.");
        }

        var requestId = await store.FindRequestIdAsync(itemId, ct)
            ?? throw DomainRuleException.NotFound("SUPPORT_RESPONSE_MATERIAL_NOT_FOUND", "The material offer does not exist.");
        var request = await requests.GetAsync(requestId, false, ct)
            ?? throw DomainRuleException.NotFound("SUPPORT_REQUEST_NOT_FOUND", "The support request does not exist.");
        await scopes.GetWorkAreaForReadAsync(request.WorkAreaId, ct);

        await synchronization.ReconcileAsync(itemId, ct);

        var refreshed = await requests.GetAsync(requestId, false, ct)
            ?? throw DomainRuleException.NotFound("SUPPORT_REQUEST_NOT_FOUND", "The support request does not exist.");
        var item = refreshed.GetMaterialOffer(itemId);
        return new SupportReceiptReconciliationDto(
            refreshed.Id,
            JsonNamingPolicy.SnakeCaseUpper.ConvertName(refreshed.Status.ToString()),
            refreshed.Version,
            SupportResponseMaterialDto.From(item));
    }
}

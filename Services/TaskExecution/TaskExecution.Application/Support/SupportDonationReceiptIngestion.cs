using System.Text.Json;
using Resource.Contracts.Events;
using TaskExecution.Application.Events;
using TaskExecution.Application.Scopes;
using TaskExecution.Contracts.Events;
using TaskExecution.Domain;
using TaskExecution.Domain.Support;

namespace TaskExecution.Application.Support;

/// <summary>
/// 03/12/2026: quyên góp vật tư thực nhận phải tự cộng vào yêu cầu hỗ trợ vật tư đang mở của khu — trước đây
/// yêu cầu "đứng độc lập" vì quà về qua Resource mà TaskExecution không biết.
/// </summary>
public sealed class SupportDonationReceiptIngestion(IScopeEventInbox inbox, ISupportRequestRepository requests,
    ITaskEventOutbox events, TimeProvider clock)
{
    public async Task HandleAsync(ResourceIntegrationEvent message, CancellationToken ct)
    {
        if (message.EventType != ContributionReceiptConfirmed.EventType) return;
        ContributionReceiptConfirmed receipt;
        try
        {
            receipt = message.Payload.Deserialize<ContributionReceiptConfirmed>(JsonSerializerOptions.Web)
                ?? throw new FormatException("Missing donation receipt.");
        }
        catch (JsonException exception)
        {
            throw new FormatException("Invalid donation receipt.", exception);
        }

        if (receipt.WorkAreaId is not { } workAreaId || receipt.SeasonId == Guid.Empty ||
            receipt.ParishId == Guid.Empty || receipt.ReceivedAt == default)
            throw new FormatException("Donation receipt is missing its scope.");
        if (message.ParishId != receipt.ParishId)
            throw new FormatException("Donation receipt parish does not match its envelope.");
        // Tiền không ảnh hưởng nhu cầu vật tư; vật tư không dùng được (hỏng) cũng không tính.
        var quantities = receipt.Items
            .Where(item => item.UsableQuantity > 0)
            .GroupBy(item => item.MaterialId)
            .ToDictionary(group => group.Key, group => group.Sum(item => item.UsableQuantity));
        if (quantities.Count == 0) return;

        await inbox.ExecuteAsync("support-donation-receipt", message.EventId, async () =>
        {
            var open = await requests.GetOpenMaterialRequestsAsync(workAreaId, receipt.SeasonId, ct);
            if (open.Count == 0) return;

            var remaining = new Dictionary<Guid, decimal>(quantities);
            foreach (var candidate in open)
            {
                var applied = new List<(Guid MaterialId, decimal Quantity)>();
                await requests.InRequestTransactionAsync(candidate.Id, async () =>
                {
                    var request = await requests.GetAsync(candidate.Id, true, ct)
                        ?? throw new DomainRuleException("SUPPORT_REQUEST_NOT_FOUND", "The support request does not exist.");
                    foreach (var demand in request.Materials)
                    {
                        if (!remaining.TryGetValue(demand.MaterialId, out var quantity) || quantity <= 0) continue;
                        if (!request.ReceiveExternalMaterial(demand.MaterialId, quantity, receipt.RecordedByUserId, receipt.ReceivedAt))
                            continue;
                        remaining[demand.MaterialId] = 0;
                        applied.Add((demand.MaterialId, quantity));
                    }
                    if (applied.Count == 0) return false;
                    var now = clock.GetUtcNow();
                    events.Add(new TaskIntegrationEvent(Guid.NewGuid(), "support.request.material.received", 1, now,
                        $"donation:{receipt.DonationId:D}", receipt.RecordedByUserId, receipt.ParishId, request.SeasonId,
                        "support_request", request.Id, request.Version, JsonSerializer.SerializeToElement(new
                        {
                            supportRequestId = request.Id,
                            workAreaId = request.WorkAreaId,
                            donationId = receipt.DonationId,
                            status = JsonNamingPolicy.SnakeCaseUpper.ConvertName(request.Status.ToString()),
                            materials = applied.Select(row => new { materialId = row.MaterialId, quantity = row.Quantity }).ToArray()
                        })));
                    await requests.SaveAsync(ct);
                    return true;
                }, ct);
                if (remaining.Values.All(value => value <= 0)) break;
            }
        }, ct);
    }
}

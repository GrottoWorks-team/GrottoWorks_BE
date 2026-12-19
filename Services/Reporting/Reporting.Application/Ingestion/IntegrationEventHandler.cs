using System.Text.Json;
using System.Text.Json.Serialization;
using Reporting.Application.ReadModels;
using TaskExecution.Contracts.Events;
using Reporting.Application.Recognition;
using Reporting.Domain;
using Reporting.Domain.Finance;
using Reporting.Domain.Inbox;
using Reporting.Domain.Recognition;
using Resource.Contracts.Events;

namespace Reporting.Application.Ingestion;

/// <summary>One integration event as delivered (envelope of BuildingBlocks README §2 + the broker message id).</summary>
/// <param name="ParishId">Envelope context (TaskExecution events); Resource / Readiness carry it in the payload.</param>
public sealed record IncomingEvent(
    Guid EventId,
    string EventType,
    int Version,
    DateTimeOffset? OccurredAt,
    JsonElement Payload,
    Guid? ParishId = null,
    Guid? SeasonId = null,
    Guid? AggregateId = null,
    long? AggregateVersion = null);

public enum IngestionOutcome
{
    Applied,
    Duplicate,
    Ignored
}

public sealed record IngestionResult(Guid EventId, string EventType, IngestionOutcome Outcome, int ContributionsRecorded, int PointsAwarded);

public interface IInboxStore
{
    Task<bool> ContainsAsync(Guid eventId, CancellationToken cancellationToken = default);

    void Add(ProcessedEvent processed);
}

/// <summary>
/// F-RPT-02 / F-RPT-04: applies one event exactly once — contributions + points and the dashboard / report read models, with
/// the inbox row in the same transaction. The MassTransit consumers
/// will call this handler; until the outbox exists the producers (or a seed script) post to <c>POST /internal/events</c>.
/// Events not used by Reporting are acknowledged as IGNORED.
/// </summary>
public sealed class IntegrationEventHandler(IInboxStore inbox, ContributionRecorder recorder, ReadModelProjector projector, IReadModelStore readModels,
    Reporting.Application.Finance.IFundLedgerStore? fundLedger = null)
{
    /// <summary>Raised by the store when the same event id was committed concurrently.</summary>
    public const string AlreadyProcessed = "EVENT_ALREADY_PROCESSED";

    /// <summary>Raised by the store when another event inserted the same contribution / point first (409, redeliver).</summary>
    public const string ConcurrentUpdate = "EVENT_CONCURRENT_UPDATE";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper) }
    };

    public async Task<IngestionResult> HandleAsync(IncomingEvent incoming, CancellationToken cancellationToken = default)
    {
        if (await inbox.ContainsAsync(incoming.EventId, cancellationToken))
        {
            return new IngestionResult(incoming.EventId, incoming.EventType, IngestionOutcome.Duplicate, 0, 0);
        }

        var hours = incoming.EventType == TaskHoursApproved.EventType ? await HoursAsync(incoming, readModels, cancellationToken) : null;
        // 02/12/2026: PARISH duyệt chi phiếu hoàn tiền của trưởng nhóm nhiệm vụ → một bút toán Chi trong sổ quỹ.
        var fundRecorded = await RecordFundAsync(incoming, cancellationToken);
        var drafts = incoming.EventType switch
        {
            TaskCompletionReviewed.EventType => await FromTaskReviewAsync(incoming, cancellationToken),
            TaskHoursApproved.EventType => FromAttendance(hours!),
            PurchaseDeliveryConfirmed.EventType => FromPurchase(Read<PurchaseDeliveryConfirmed>(incoming)),
            ContributionReceiptConfirmed.EventType => FromReceipt(Read<ContributionReceiptConfirmed>(incoming)),
            ContributionDonationAdjusted.EventType => FromAdjustment(Read<ContributionDonationAdjusted>(incoming)),
            SupportMemberCompleted.EventType => FromSupport(Read<SupportMemberCompleted>(incoming)),
            _ => null
        };

        var projected = await projector.ApplyAsync(incoming, type => Read(incoming, type), hours, cancellationToken);
        var now = DateTimeOffset.UtcNow;
        if (drafts is null && !projected && !fundRecorded)
        {
            inbox.Add(ProcessedEvent.Record(incoming.EventId, incoming.EventType, nameof(IngestionOutcome.Ignored), now));
            return await SaveAsync(cancellationToken)
                ? new IngestionResult(incoming.EventId, incoming.EventType, IngestionOutcome.Ignored, 0, 0)
                : new IngestionResult(incoming.EventId, incoming.EventType, IngestionOutcome.Duplicate, 0, 0);
        }

        var (contributions, points) = await recorder.RecordAsync(drafts ?? [], now, cancellationToken);
        inbox.Add(ProcessedEvent.Record(incoming.EventId, incoming.EventType, nameof(IngestionOutcome.Applied), now));
        // Staged on the same unit of work: points, inbox row and recognition.entry.created commit in one SaveChanges.
        await recorder.PublishAsync(points, cancellationToken);
        try
        {
            if (!await SaveAsync(cancellationToken))
            {
                return new IngestionResult(incoming.EventId, incoming.EventType, IngestionOutcome.Duplicate, 0, 0);
            }
        }
        catch (DomainRuleException exception) when (exception.Code == ConcurrentUpdate)
        {
            // The same event may have committed first, its contribution row being what collided.
            if (await inbox.ContainsAsync(incoming.EventId, cancellationToken))
            {
                return new IngestionResult(incoming.EventId, incoming.EventType, IngestionOutcome.Duplicate, 0, 0);
            }

            throw;
        }

        return new IngestionResult(incoming.EventId, incoming.EventType, IngestionOutcome.Applied, contributions, points.Count);
    }

    /// <returns>false when the same event was committed concurrently (nothing of this attempt is kept).</returns>
    private async Task<bool> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await recorder.SaveAsync(cancellationToken);
            return true;
        }
        catch (DomainRuleException exception) when (exception.Code == AlreadyProcessed)
        {
            return false;
        }
    }

    private static TPayload Read<TPayload>(IncomingEvent incoming) => (TPayload)Read(incoming, typeof(TPayload));

    /// <summary>
    /// 02/12/2026: <c>self_purchase.approved</c> — PARISH đã duyệt chi một phiếu hoàn tiền vật tư; mỗi phiếu đúng một
    /// bút toán <c>EXPENSE</c>/<c>PURCHASE</c> (inbox chống ghi trùng khi redelivery). Số tiền do server tính ở Resource.
    /// </summary>
    private async Task<bool> RecordFundAsync(IncomingEvent incoming, CancellationToken cancellationToken)
    {
        if (fundLedger is null)
        {
            return false;
        }

        // 05/12/2026: parish đã chi tiền mua vật tư cho kho tổng — chi phí đã xác thực, ghi vào sổ quỹ.
        if (incoming.EventType == ParishPurchaseRecorded.EventType)
        {
            return RecordParishPurchase(incoming);
        }

        if (incoming.EventType != SelfPurchaseApproved.EventType)
        {
            return false;
        }

        var approved = Read<SelfPurchaseApproved>(incoming);
        if (approved.ParishId == Guid.Empty || approved.SeasonId == Guid.Empty || approved.Amount <= 0 ||
            approved.PaidByUserId == Guid.Empty)
        {
            throw DomainRuleException.Validation(
                "EVENT_PAYLOAD_INVALID",
                "self_purchase.approved needs parishId, seasonId, a positive amount and the user who paid.");
        }

        var now = DateTimeOffset.UtcNow;
        var occurredOn = DateOnly.FromDateTime(approved.ApprovedAt.UtcDateTime);
        var today = ParishClock.Today(now);
        if (occurredOn > today)
        {
            occurredOn = today;
        }

        FundTransaction transaction;
        try
        {
            transaction = FundTransaction.Create(
                approved.ParishId,
                approved.SeasonId,
                FundTransactionKind.Expense,
                FundTransactionCategory.Purchase,
                approved.Amount,
                occurredOn,
                approved.PaidByUserId,
                approved.PayeeName,
                string.IsNullOrWhiteSpace(approved.VoucherReference) ? null : approved.VoucherReference,
                string.IsNullOrWhiteSpace(approved.Description)
                    ? $"Hoàn tiền vật tư nhiệm vụ ({approved.Currency})"
                    : approved.Description,
                approved.ApprovedByUserId,
                now,
                today);
        }
        catch (InvalidOperationException exception)
        {
            throw DomainRuleException.Validation("FUND_TRANSACTION_INVALID", exception.Message);
        }

        fundLedger.Add(transaction);
        return true;
    }

    /// <summary>
    /// 05/12/2026: <c>parish.purchase.recorded</c> — ban phụ trách mua vật tư cho kho tổng bằng tiền của giáo xứ; mỗi
    /// phiếu đúng một bút toán <c>EXPENSE</c>/<c>PURCHASE</c> (inbox chống ghi trùng khi redelivery).
    /// </summary>
    private bool RecordParishPurchase(IncomingEvent incoming)
    {
        if (fundLedger is null)
        {
            return false;
        }

        var purchase = Read<ParishPurchaseRecorded>(incoming);
        if (purchase.ParishId == Guid.Empty || purchase.SeasonId == Guid.Empty || purchase.TotalCost <= 0 ||
            purchase.RecordedByUserId == Guid.Empty)
        {
            throw DomainRuleException.Validation(
                "EVENT_PAYLOAD_INVALID",
                "parish.purchase.recorded needs parishId, seasonId, a positive total and the recording user.");
        }

        var now = DateTimeOffset.UtcNow;
        var today = ParishClock.Today(now);
        var occurredOn = purchase.PurchaseDate > today ? today : purchase.PurchaseDate;

        FundTransaction transaction;
        try
        {
            transaction = FundTransaction.Create(
                purchase.ParishId,
                purchase.SeasonId,
                FundTransactionKind.Expense,
                FundTransactionCategory.Purchase,
                purchase.TotalCost,
                occurredOn,
                purchase.RecordedByUserId,
                purchase.BuyerName,
                string.IsNullOrWhiteSpace(purchase.VoucherReference) ? null : purchase.VoucherReference,
                string.IsNullOrWhiteSpace(purchase.Description)
                    ? $"Parish mua vật tư ({purchase.Currency})"
                    : purchase.Description,
                purchase.RecordedByUserId,
                now,
                today);
        }
        catch (InvalidOperationException exception)
        {
            throw DomainRuleException.Validation("FUND_TRANSACTION_INVALID", exception.Message);
        }

        fundLedger.Add(transaction);
        return true;
    }

    private static object Read(IncomingEvent incoming, Type type)
    {
        try
        {
            return incoming.Payload.Deserialize(type, JsonOptions)
                ?? throw new JsonException("Empty payload.");
        }
        catch (JsonException exception)
        {
            throw DomainRuleException.Validation("EVENT_PAYLOAD_INVALID", $"Payload of {incoming.EventType} is invalid: {exception.Message}");
        }
    }

    private async Task<List<ContributionDraft>> FromTaskReviewAsync(IncomingEvent incoming, CancellationToken cancellationToken)
    {
        var review = Read<TaskCompletionReviewed>(incoming);
        if (review.TaskId == Guid.Empty || review.WorkAreaId == Guid.Empty || string.IsNullOrWhiteSpace(review.Decision))
        {
            throw DomainRuleException.Validation("EVENT_PAYLOAD_INVALID", "task.completion.reviewed needs taskId, workAreaId and decision.");
        }

        // Preserve the review decision vocabulary: only APPROVED earns credit (BR-54).
        if (!string.Equals(review.Decision, TaskCompletionReviewed.Approved, StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        var taskType = review.TaskType;
        var taskName = review.TaskName;
        var volunteers = review.VolunteerUserIds;
        if (string.IsNullOrWhiteSpace(taskType) || string.IsNullOrWhiteSpace(taskName) || volunteers is null)
        {
            // Legacy recipients include the leader; only Reporting's accepted task assignees are participants.
            var task = await readModels.GetTaskAsync(review.TaskId, cancellationToken)
                ?? throw new DomainRuleException("EVENT_CONTEXT_UNAVAILABLE",
                    $"task.completion.reviewed needs Reporting task projection {review.TaskId}; retry after replication.",
                    DomainErrorKind.ServiceUnavailable);
            if (task.WorkAreaId != review.WorkAreaId)
            {
                throw DomainRuleException.Validation("EVENT_PAYLOAD_INVALID", "Review workAreaId does not match the task projection.");
            }

            taskType = string.IsNullOrWhiteSpace(taskType) ? task.Type.ToString().ToUpperInvariant() : taskType;
            taskName = string.IsNullOrWhiteSpace(taskName) ? task.Name : taskName;
            volunteers ??= task.AssigneeUserIds;
        }

        var parishId = review.ParishId != Guid.Empty ? review.ParishId : incoming.ParishId.GetValueOrDefault();
        var seasonId = review.SeasonId != Guid.Empty ? review.SeasonId : incoming.SeasonId.GetValueOrDefault();
        var reviewedAt = review.ReviewedAt != default ? review.ReviewedAt : incoming.OccurredAt.GetValueOrDefault();
        if (parishId == Guid.Empty || seasonId == Guid.Empty || reviewedAt == default ||
            string.IsNullOrWhiteSpace(taskName) || volunteers.Any(id => id == Guid.Empty) ||
            !(string.Equals(taskType, "WORK", StringComparison.OrdinalIgnoreCase) ||
              string.Equals(taskType, "CORRECTIVE", StringComparison.OrdinalIgnoreCase) ||
              string.Equals(taskType, "DISMANTLE", StringComparison.OrdinalIgnoreCase) ||
              string.Equals(taskType, "PURCHASE", StringComparison.OrdinalIgnoreCase)))
        {
            throw DomainRuleException.Validation("EVENT_PAYLOAD_INVALID",
                "Approved task review needs parishId, seasonId, reviewedAt, task name, a known task type and valid volunteer ids.");
        }

        // PURCHASE tasks are counted exclusively from purchase.delivery.confirmed.
        if (string.Equals(taskType, "PURCHASE", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        return volunteers.Distinct()
            .Select(userId => ContributionDraft.ForUser(ContributionType.TaskCompletion, userId, seasonId, parishId, review.WorkAreaId,
                "TASK", review.TaskId, $"Hoàn thành task {taskName}".Trim(), reviewedAt))
            .ToList();
    }

    /// <summary>TaskExecution's hours event: parish / season from the envelope, work area from the payload or the task projection.</summary>
    private static async Task<ApprovedHours> HoursAsync(IncomingEvent incoming, IReadModelStore readModels, CancellationToken cancellationToken)
    {
        var payload = Read<TaskHoursApproved>(incoming);
        if (incoming.ParishId is not { } parishId || incoming.SeasonId is not { } seasonId || incoming.AggregateId is not { } taskId ||
            payload.ApprovedMinutes < 0)
        {
            throw DomainRuleException.Validation("EVENT_PAYLOAD_INVALID", "attendance.hours.approved needs parishId, seasonId, the task as aggregateId and approvedMinutes >= 0.");
        }

        var workAreaId = payload.WorkAreaId ?? (await readModels.GetTaskAsync(taskId, cancellationToken))?.WorkAreaId;
        return new ApprovedHours(payload.AttendanceId, taskId, workAreaId, seasonId, parishId, payload.VolunteerUserId,
            Math.Round(payload.ApprovedMinutes / 60m, 2), incoming.OccurredAt ?? payload.CheckOutAt ?? DateTimeOffset.UtcNow);
    }

    private static List<ContributionDraft> FromAttendance(ApprovedHours attendance) =>
    [
        ContributionDraft.ForUser(ContributionType.VolunteerHours, attendance.VolunteerUserId, attendance.SeasonId, attendance.ParishId,
            attendance.WorkAreaId, "ATTENDANCE", attendance.AttendanceId, $"{attendance.Hours:0.##} giờ làm được duyệt", attendance.ApprovedAt)
    ];

    private static List<ContributionDraft> FromPurchase(PurchaseDeliveryConfirmed purchase) =>
    [
        ContributionDraft.ForUser(ContributionType.PurchaseAssistance, purchase.BuyerUserId, purchase.SeasonId, purchase.ParishId,
            purchase.WorkAreaId, "PURCHASE", purchase.PurchaseId, $"Mua hàng {purchase.TotalCost:#,0} {purchase.Currency}", purchase.ConfirmedAt)
    ];

    private static List<ContributionDraft> FromReceipt(ContributionReceiptConfirmed receipt) =>
    [
        ContributionDraft.ForDonation(DonationTypeCode(receipt.DonationType), receipt.DonationId, receipt.DonorUserId, receipt.SeasonId,
            receipt.ParishId, receipt.WorkAreaId,
            receipt.ReceivedAmount is { } amount
                ? $"Đóng góp {amount:#,0} {receipt.Currency}"
                : $"Đóng góp vật tư ({receipt.Items.Count} dòng, {receipt.Items.Sum(item => item.UsableQuantity):0.##} dùng được)",
            receipt.ReceivedAt)
    ];

    private static List<ContributionDraft> FromAdjustment(ContributionDonationAdjusted adjusted) =>
    [
        ContributionDraft.ForDonation(DonationTypeCode(adjusted.DonationType), adjusted.DonationId, adjusted.DonorUserId, adjusted.SeasonId,
            adjusted.ParishId, adjusted.WorkAreaId, $"Đã điều chỉnh: {adjusted.Reason}", adjusted.AdjustedAt)
    ];

    private static List<ContributionDraft> FromSupport(SupportMemberCompleted support) =>
    [
        ContributionDraft.ForUser(ContributionType.SupportAssistance, support.VolunteerUserId, support.SeasonId, support.ParishId,
            support.TargetWorkAreaId, "SUPPORT_RESPONSE_MEMBER", support.SupportResponseMemberId, "Hỗ trợ community khác", support.CompletedAt)
    ];

    /// <summary>ERD note: MONEY → MONETARY_SUPPORT, MATERIAL → MATERIAL_DONATION.</summary>
    private static string DonationTypeCode(string donationType) =>
        donationType.ToUpperInvariant() switch
        {
            "MONEY" => ContributionType.MonetarySupport,
            "MATERIAL" => ContributionType.MaterialDonation,
            _ => throw DomainRuleException.Validation("EVENT_PAYLOAD_INVALID", $"Unknown donation type '{donationType}'.")
        };
}

namespace Resource.Contracts.Events;

/// <summary>
/// <c>self_purchase.approved</c> (02/12/2026) — publisher Resource, consumer Reporting: the parish committee approved the
/// reimbursement of money someone already spent on materials (a task leader or volunteer inside a task, or the officer's
/// self-purchase). Reporting turns it into an <c>EXPENSE</c> / <c>PURCHASE</c> row of <c>fund_transaction</c>, so the
/// cash book always mirrors exactly one approved voucher.
/// </summary>
public sealed record SelfPurchaseApproved(
    Guid SelfPurchaseReceiptId,
    Guid ParishId,
    Guid SeasonId,
    Guid WorkAreaId,
    Guid? TaskId,
    Guid PaidByUserId,
    string? PayeeName,
    decimal Amount,
    string Currency,
    string VoucherReference,
    string Description,
    Guid ApprovedByUserId,
    DateTimeOffset ApprovedAt)
{
    public const string EventType = "self_purchase.approved";

    public const int Version = 1;
}

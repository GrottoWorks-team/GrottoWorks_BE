namespace Resource.Contracts.Events;

/// <summary>
/// <c>parish.purchase.recorded</c> (05/12/2026) — publisher Resource, consumer Reporting: the parish committee bought
/// materials for the parish warehouse. The money is already spent by the parish, so it is a verified expense: Reporting
/// posts exactly one <c>EXPENSE</c> / <c>PURCHASE</c> row of <c>fund_transaction</c> per receipt (inbox prevents a
/// duplicate on redelivery).
/// </summary>
public sealed record ParishPurchaseRecorded(
    Guid ParishPurchaseReceiptId,
    Guid ParishId,
    Guid SeasonId,
    string? BuyerName,
    string? SupplierName,
    decimal TotalCost,
    string Currency,
    DateOnly PurchaseDate,
    string VoucherReference,
    string Description,
    Guid RecordedByUserId,
    DateTimeOffset RecordedAt)
{
    public const string EventType = "parish.purchase.recorded";

    public const int Version = 1;
}

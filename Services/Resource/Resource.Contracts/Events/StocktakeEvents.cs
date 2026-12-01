namespace Resource.Contracts.Events;

/// <summary>
/// <c>material.stocktake.reviewed</c> (P2-8, 01/12/2026) — publisher Resource, consumer NotificationAudit: the parish
/// committee approved or rejected a stocktake session, so the member who counted it knows without reopening the page.
/// </summary>
public sealed record StocktakeReviewed(
    Guid StocktakeId,
    Guid ParishId,
    Guid SeasonId,
    Guid? WorkAreaId,
    Guid CountedByUserId,
    Guid ReviewedByUserId,
    string Decision,
    string? Reason,
    DateTimeOffset ReviewedAt)
{
    public const string EventType = "material.stocktake.reviewed";

    public const int Version = 1;

    public const string Approved = "APPROVED";

    public const string Rejected = "REJECTED";
}

namespace Resource.Contracts.Events;

public sealed record PurchaseRequestCancelled(Guid PurchaseRequestId, Guid WorkAreaId, Guid SeasonId,
    Guid ParishId, Guid RequestedByUserId, DateTimeOffset OccurredAt)
{
    public const string EventType = "purchase.request.cancelled";
    public const int Version = 1;
}

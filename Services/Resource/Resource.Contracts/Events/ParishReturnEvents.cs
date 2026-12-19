namespace Resource.Contracts.Events;

/// <summary>
/// <c>material.parish-return.decided</c> (P2-8, 01/12/2026) — publisher Resource, consumer NotificationAudit: the parish
/// warehouse received (or cancelled) a return sheet, so the material officer who sent it knows the stock is back.
/// </summary>
public sealed record ParishReturnDecided(
    Guid ParishReturnId,
    Guid ParishId,
    Guid SeasonId,
    Guid SourceWorkAreaId,
    Guid IssuedByUserId,
    Guid DecidedByUserId,
    string Decision,
    string? Reason,
    DateTimeOffset DecidedAt)
{
    public const string EventType = "material.parish-return.decided";

    public const int Version = 1;

    public const string Received = "RECEIVED";

    public const string Cancelled = "CANCELLED";
}

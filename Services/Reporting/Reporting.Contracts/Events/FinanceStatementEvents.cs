namespace Reporting.Contracts.Events;

/// <summary>
/// <c>reporting.finance-statement.published</c> (P2-8, 01/12/2026) — publisher Reporting, consumer NotificationAudit:
/// the parish announced the season money statement, so the area leaders and material officers of the parish know the
/// final numbers (and the fund balance) are readable without opening the page.
/// </summary>
public sealed record FinanceStatementPublished(
    Guid SeasonFinanceStatementId,
    Guid ParishId,
    Guid SeasonId,
    decimal MoneyIn,
    decimal PurchaseCost,
    decimal NetAmount,
    decimal FundBalance,
    Guid PublishedByUserId,
    DateTimeOffset PublishedAt)
{
    public const string EventType = "reporting.finance-statement.published";

    public const int Version = 1;
}

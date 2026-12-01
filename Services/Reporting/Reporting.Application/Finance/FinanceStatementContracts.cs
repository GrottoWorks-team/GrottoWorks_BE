using Reporting.Domain.Finance;

namespace Reporting.Application.Finance;

public sealed record FinanceStatementLineDto(string Key, decimal Amount, string? Note = null);

/// <summary><c>FinanceStatement</c>: the frozen (or preview) money statement of one season.</summary>
public sealed record FinanceStatementDto(
    Guid? Id,
    Guid ParishId,
    Guid SeasonId,
    string Status,
    bool IsPreview,
    decimal MoneyIn,
    decimal PurchaseCost,
    decimal SelfPurchaseCost,
    decimal ParishPurchaseCost,
    decimal NetAmount,
    decimal FundIncome,
    decimal FundExpense,
    decimal FundBalance,
    IReadOnlyList<FinanceStatementLineDto> Lines,
    string? Note,
    Guid? PublishedBy,
    DateTimeOffset? PublishedAt,
    long Version);

/// <summary>Totals only Resource knows: self-purchases and the parish committee's own purchases of one season.</summary>
public sealed record ResourceFinanceTotals(bool Available, decimal SelfPurchaseTotal, decimal ParishPurchaseTotal);

public interface IResourceFinanceTotalsClient
{
    Task<ResourceFinanceTotals> GetAsync(Guid parishId, Guid seasonId, CancellationToken cancellationToken = default);
}

/// <summary>Store for the season finance statement (F-RPT-07).</summary>
public interface IFinanceStatementStore
{
    Task<SeasonFinanceStatement?> GetAsync(Guid parishId, Guid seasonId, CancellationToken cancellationToken = default);

    void Add(SeasonFinanceStatement statement);

    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}

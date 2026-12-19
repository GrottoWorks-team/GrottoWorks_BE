using Resource.Domain;

namespace Resource.Application.Inventory;

/// <summary>
/// <c>FinanceTotals</c> for one parish season: the two money channels that only Resource knows (self-purchases and the
/// parish committee's own purchases). Reporting adds the approved purchase requests and the money donations it already
/// projects, then freezes the statement when the parish publishes it (F-RPT-07).
/// </summary>
public sealed record InternalFinanceTotalsDto(
    Guid ParishId,
    Guid SeasonId,
    decimal SelfPurchaseTotal,
    decimal ParishPurchaseTotal);

public sealed class InternalFinanceQueries(
    ISelfPurchaseStore selfPurchases,
    IParishPurchaseStore parishPurchases)
{
    public async Task<InternalFinanceTotalsDto> HandleAsync(
        Guid parishId,
        Guid seasonId,
        CancellationToken cancellationToken = default)
    {
        if (parishId == Guid.Empty || seasonId == Guid.Empty)
        {
            throw DomainRuleException.Validation("FINANCE_TOTALS_INVALID", "Parish and season are required.");
        }

        var selfPurchaseTotal = await selfPurchases.TotalCostAsync(parishId, seasonId, cancellationToken);
        var parishPurchaseTotal = await parishPurchases.TotalCostAsync(parishId, seasonId, cancellationToken);
        return new InternalFinanceTotalsDto(parishId, seasonId, selfPurchaseTotal, parishPurchaseTotal);
    }
}

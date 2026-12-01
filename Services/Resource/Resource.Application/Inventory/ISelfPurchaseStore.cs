using Resource.Domain.Purchases;

namespace Resource.Application.Inventory;

/// <summary>Store for self-purchase receipts (materials bought outside the purchase flow).</summary>
public interface ISelfPurchaseStore
{
    void Add(SelfPurchaseReceipt receipt);

    Task<IReadOnlyList<SelfPurchaseReceipt>> ListAsync(
        Guid parishId,
        Guid? workAreaId,
        Guid? seasonId,
        int limit,
        CancellationToken cancellationToken = default);

    /// <summary>Sum of every self-purchase receipt total of the parish season (Reporting finance statement).</summary>
    Task<decimal> TotalCostAsync(Guid parishId, Guid seasonId, CancellationToken cancellationToken = default);

    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}

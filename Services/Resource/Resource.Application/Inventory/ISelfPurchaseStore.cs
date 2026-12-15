using Resource.Domain.Purchases;

namespace Resource.Application.Inventory;

/// <summary>Store for self-purchase receipts (materials bought outside the purchase flow).</summary>
public interface ISelfPurchaseStore
{
    void Add(SelfPurchaseReceipt receipt);

    /// <summary>Tracked, items included — used by the parish approval decision.</summary>
    Task<SelfPurchaseReceipt?> GetAsync(Guid selfPurchaseReceiptId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SelfPurchaseReceipt>> ListAsync(
        Guid parishId,
        Guid? workAreaId,
        Guid? seasonId,
        int limit,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SelfPurchaseReceipt>> ListTaskReceiptsAsync(
        Guid workAreaId,
        Guid? taskId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SelfPurchaseItem>> ListItemsByIdsAsync(
        IReadOnlyCollection<Guid> itemIds,
        CancellationToken cancellationToken = default);

    /// <summary>Sum of every self-purchase receipt total of the parish season (Reporting finance statement).</summary>
    Task<decimal> TotalCostAsync(Guid parishId, Guid seasonId, CancellationToken cancellationToken = default);

    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}

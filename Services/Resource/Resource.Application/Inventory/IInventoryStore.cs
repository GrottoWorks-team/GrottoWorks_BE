using Resource.Domain.Inventory;

namespace Resource.Application.Inventory;

public sealed record QuantityByMaterial(Guid WorkAreaId, Guid MaterialId, decimal Quantity);

public sealed record TransactionQuery(
    Guid MaterialId,
    IReadOnlyCollection<Guid> WorkAreaIds,
    DateTimeOffset? From,
    DateTimeOffset? To,
    int Limit);

/// <summary>Stock ledger store (F-RES-04). Appends only — there is no update or delete of ledger rows.</summary>
public interface IInventoryStore
{
    void Append(MaterialTransaction transaction);

    Task<bool> OpeningStockExistsAsync(Guid workAreaId, Guid materialId, CancellationToken cancellationToken = default);

    /// <summary>SUM(transaction_quantity) per (work area, material) — the confirmed available quantity.</summary>
    Task<IReadOnlyList<QuantityByMaterial>> GetLedgerTotalsAsync(
        IReadOnlyCollection<Guid> workAreaIds,
        Guid? materialId,
        CancellationToken cancellationToken = default);

    /// <summary>SUM of <c>TASK_RETURN</c> postings per (work area, material) — remainders of verified material reports.</summary>
    Task<IReadOnlyList<QuantityByMaterial>> GetTaskReturnTotalsAsync(
        IReadOnlyCollection<Guid> workAreaIds,
        Guid? materialId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 05/12/2026: SUM of unused stock an area already sent back to the parish warehouse (<c>PARISH_RETURN</c>) per
    /// (work area, material). That stock no longer serves the season's need, so it is subtracted from the requirement
    /// instead of turning into a false shortage after the end-of-season return.
    /// </summary>
    Task<IReadOnlyList<QuantityByMaterial>> GetParishReturnTotalsAsync(
        IReadOnlyCollection<Guid> workAreaIds,
        Guid? materialId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Required quantity per (work area, material): the actual need declared by the area's tasks
    /// (<c>task_material_plan</c>). The parish's initial estimate is only the cap for the initial hand-down and is
    /// used here just for an area that has no task plan rows yet (legacy/seed data).
    /// </summary>
    Task<IReadOnlyList<QuantityByMaterial>> GetRequiredTotalsAsync(
        IReadOnlyCollection<Guid> workAreaIds,
        Guid? materialId,
        CancellationToken cancellationToken = default);

    /// <summary>Allocated quantity per (work area, material) — every allocation item counts (Contract 7.1).</summary>
    Task<IReadOnlyList<QuantityByMaterial>> GetAllocatedTotalsAsync(
        IReadOnlyCollection<Guid> workAreaIds,
        Guid? materialId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// P2-3 (01/12/2026): quantity lent to the work area per (work area, material) — borrowed items that the officer
    /// matched to a catalog material and that are accepted/issued/in use. They are not stock, but they cover the
    /// requirement, so the parish does not buy again what a parishioner already lent.
    /// </summary>
    Task<IReadOnlyList<QuantityByMaterial>> GetBorrowedTotalsAsync(
        IReadOnlyCollection<Guid> workAreaIds,
        Guid? materialId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<MaterialTransaction>> ListTransactionsAsync(TransactionQuery query, CancellationToken cancellationToken = default);

    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}

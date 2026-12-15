namespace Resource.Domain.Inventory;

/// <summary>
/// Stock figures of one material in one work area (BA 8.5, API Contract 7.1). Pure value object so the
/// formula is unit-tested once and reused by inventory, shortage, purchase, allocation and support.
/// </summary>
public sealed record InventoryFigures(
    decimal Required,
    decimal ConfirmedAvailable,
    decimal Allocated,
    decimal Unallocated,
    decimal Shortage);

public static class InventoryCalculator
{
    /// <param name="required">Nhu cầu thực của các nhiệm vụ trong khu (task material plan). Ước lượng ban đầu của
    /// giáo xứ chỉ là trần phân bổ, không gộp vào đây (0 khi vật tư không được nhiệm vụ nào khai).</param>
    /// <param name="ledgerTotal">SUM(transaction_quantity) of the ledger — confirmed available quantity.</param>
    /// <param name="activeAllocated">Allocated quantity (F-RES-15); usable task returns come back through the ledger.</param>
    /// <param name="taskReturned">Part of <paramref name="ledgerTotal"/> posted as <c>TASK_RETURN</c>. Allocations are never
    /// released (BR-51), so a verified remainder is stock the work area already received once: it frees unallocated stock
    /// but must not cover the requirement a second time.</param>
    /// <param name="parishReturned">05/12/2026: unused stock already sent back to the parish warehouse. It left the ledger
    /// (TRANSFER_OUT) and it no longer serves the season's need, so it is also taken off the requirement — otherwise the
    /// end-of-season return would look like a new shortage for a work area that simply finished its work.</param>
    public static InventoryFigures Calculate(decimal required, decimal ledgerTotal, decimal activeAllocated = 0, decimal taskReturned = 0,
        decimal borrowedAvailable = 0, decimal parishReturned = 0)
    {
        if (required < 0 || activeAllocated < 0 || taskReturned < 0 || borrowedAvailable < 0 || parishReturned < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(required), "Required, allocated, returned and borrowed quantities are never negative.");
        }

        // The ledger never goes below zero through the commands of this service (outflows are checked against
        // unallocated stock); clamp defensively so reports never show negative stock.
        //
        // 06/12/2026 (BUG): `material_allocation` KHÔNG ghi ra sổ kho (chỉ là reservation) còn `TASK_RETURN` lại ghi
        // DƯƠNG vào sổ. Vì vậy:
        //   ledgerTotal = vật tư đã nhận + phần đã trả về  ⇒ không phải tồn thực.
        //   Tồn thực trong kho của khu = ledgerTotal − activeAllocated  (BR-51: khoản đã cấp không bao giờ được release).
        // Ví dụ: nhận 40, cấp cho nhiệm vụ 20, báo cáo còn dư 8 (đã dùng 12) → sổ 48, tồn 48 − 20 = 28 (= 40 − 12).
        //   - confirmedAvailable = unallocated = ledgerTotal − activeAllocated (tồn thực = phần còn cấp được).
        //   - receivedForRequirement = ledgerTotal − taskReturned: vật tư THỰC NHẬN cho nhu cầu của mùa (hàng trả về
        //     không được tính là nhận thêm lần nữa) → dùng cho shortage.
        var confirmedAvailable = Math.Max(0, ledgerTotal - activeAllocated);
        var receivedForRequirement = Math.Max(0, ledgerTotal - taskReturned);
        // Stock handed back to the parish is no longer part of what the work area needs.
        var effectiveRequired = Math.Max(0, required - parishReturned);

        return new InventoryFigures(
            effectiveRequired,
            confirmedAvailable,
            activeAllocated,
            confirmedAvailable,
            // P2-3 (01/12/2026): equipment lent to the work area covers the requirement too (it is not stock and is
            // never allocated), so a parish stops buying what a parishioner already lent.
            Math.Max(0, effectiveRequired - receivedForRequirement - borrowedAvailable)); // BR-25: shortage never negative.
    }
}

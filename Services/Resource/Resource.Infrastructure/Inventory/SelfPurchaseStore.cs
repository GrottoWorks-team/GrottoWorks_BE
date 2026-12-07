using Microsoft.EntityFrameworkCore;
using Resource.Application.Inventory;
using Resource.Domain;
using Resource.Domain.Purchases;
using Resource.Infrastructure.Data;
using Resource.Infrastructure.Data.Configurations;

namespace Resource.Infrastructure.Inventory;

public sealed class SelfPurchaseStore(ResourceDbContext dbContext) : ISelfPurchaseStore
{
    public void Add(SelfPurchaseReceipt receipt) => dbContext.SelfPurchaseReceipts.Add(receipt);

    public Task<SelfPurchaseReceipt?> GetAsync(Guid selfPurchaseReceiptId, CancellationToken cancellationToken = default) =>
        dbContext.SelfPurchaseReceipts
            .Include(receipt => receipt.Items)
            .FirstOrDefaultAsync(receipt => receipt.SelfPurchaseReceiptId == selfPurchaseReceiptId, cancellationToken);

    public async Task<IReadOnlyList<SelfPurchaseReceipt>> ListAsync(
        Guid parishId, Guid? workAreaId, Guid? seasonId, int limit, CancellationToken cancellationToken = default)
    {
        var query = dbContext.SelfPurchaseReceipts.AsNoTracking()
            .Include(receipt => receipt.Items)
            .Where(receipt => receipt.ParishId == parishId);
        if (workAreaId is { } area)
        {
            query = query.Where(receipt => receipt.WorkAreaId == area);
        }

        if (seasonId is { } season)
        {
            query = query.Where(receipt => receipt.SeasonId == season);
        }

        return await query
            .OrderByDescending(receipt => receipt.PurchaseDate)
            .ThenByDescending(receipt => receipt.CreatedAt)
            .Take(limit)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SelfPurchaseReceipt>> ListTaskReceiptsAsync(
        Guid workAreaId,
        Guid? taskId,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.SelfPurchaseReceipts.AsNoTracking()
            .Include(receipt => receipt.Items)
            .Where(receipt => receipt.WorkAreaId == workAreaId && receipt.TaskId != null);
        if (taskId is { } id)
        {
            query = query.Where(receipt => receipt.TaskId == id);
        }

        return await query
            .OrderBy(receipt => receipt.PurchaseDate)
            .ThenBy(receipt => receipt.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SelfPurchaseItem>> ListItemsByIdsAsync(
        IReadOnlyCollection<Guid> itemIds,
        CancellationToken cancellationToken = default) =>
        await dbContext.Set<SelfPurchaseItem>().AsNoTracking()
            .Where(item => itemIds.Contains(item.SelfPurchaseItemId))
            .ToListAsync(cancellationToken);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation(MaterialTransactionConfiguration.ReferenceIndex))
        {
            throw new DomainRuleException("SELF_PURCHASE_ALREADY_POSTED", "This receipt line was already posted to stock.");
        }
    }

    public Task<decimal> TotalCostAsync(Guid parishId, Guid seasonId, CancellationToken cancellationToken = default) =>
        dbContext.SelfPurchaseReceipts
            // 05/12/2026: chỉ phiếu PARISH ĐÃ DUYỆT mới là chi phí đã xác thực; phiếu chờ duyệt/bị từ chối
            // là "tiền chưa xác thực" nên không được cộng vào quyết toán.
            .Where(receipt => receipt.ParishId == parishId && receipt.SeasonId == seasonId &&
                              receipt.Status == SelfPurchaseStatus.Approved)
            .SumAsync(receipt => receipt.TotalCost, cancellationToken);
}

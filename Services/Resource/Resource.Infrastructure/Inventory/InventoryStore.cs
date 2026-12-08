using Microsoft.EntityFrameworkCore;
using Resource.Application.Inventory;
using Resource.Domain;
using Resource.Domain.Contributions;
using Resource.Domain.Inventory;
using Resource.Domain.Scope;
using Resource.Infrastructure.Data;
using Resource.Infrastructure.Data.Configurations;

namespace Resource.Infrastructure.Inventory;

public sealed class InventoryStore(ResourceDbContext dbContext) : IInventoryStore
{
    public void Append(MaterialTransaction transaction) => dbContext.MaterialTransactions.Add(transaction);

    public Task<bool> OpeningStockExistsAsync(Guid workAreaId, Guid materialId, CancellationToken cancellationToken = default) =>
        dbContext.MaterialTransactions.AnyAsync(
            transaction => transaction.WorkAreaId == workAreaId &&
                           transaction.MaterialId == materialId &&
                           transaction.Type == TransactionType.OpeningStock,
            cancellationToken);

    public async Task<IReadOnlyList<QuantityByMaterial>> GetLedgerTotalsAsync(
        IReadOnlyCollection<Guid> workAreaIds,
        Guid? materialId,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.MaterialTransactions.AsNoTracking().Where(transaction => workAreaIds.Contains(transaction.WorkAreaId));
        if (materialId is { } material)
        {
            query = query.Where(transaction => transaction.MaterialId == material);
        }

        return await query
            .GroupBy(transaction => new { transaction.WorkAreaId, transaction.MaterialId })
            .Select(group => new QuantityByMaterial(group.Key.WorkAreaId, group.Key.MaterialId, group.Sum(transaction => transaction.Quantity)))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<QuantityByMaterial>> GetTaskReturnTotalsAsync(
        IReadOnlyCollection<Guid> workAreaIds,
        Guid? materialId,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.MaterialTransactions.AsNoTracking()
            .Where(transaction => workAreaIds.Contains(transaction.WorkAreaId) && transaction.Type == TransactionType.TaskReturn);
        if (materialId is { } material)
        {
            query = query.Where(transaction => transaction.MaterialId == material);
        }

        return await query
            .GroupBy(transaction => new { transaction.WorkAreaId, transaction.MaterialId })
            .Select(group => new QuantityByMaterial(group.Key.WorkAreaId, group.Key.MaterialId, group.Sum(transaction => transaction.Quantity)))
            .ToListAsync(cancellationToken);
    }

    /// <summary>05/12/2026: unused stock already returned to the parish warehouse — see IInventoryStore.</summary>
    public async Task<IReadOnlyList<QuantityByMaterial>> GetParishReturnTotalsAsync(
        IReadOnlyCollection<Guid> workAreaIds,
        Guid? materialId,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.MaterialTransactions.AsNoTracking()
            .Where(transaction => workAreaIds.Contains(transaction.WorkAreaId) &&
                                  transaction.ReferenceType == TransactionReferenceType.ParishReturnItem);
        if (materialId is { } material)
        {
            query = query.Where(transaction => transaction.MaterialId == material);
        }

        return await query
            .GroupBy(transaction => new { transaction.WorkAreaId, transaction.MaterialId })
            .Select(group => new QuantityByMaterial(group.Key.WorkAreaId, group.Key.MaterialId,
                group.Sum(transaction => -transaction.Quantity)))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<QuantityByMaterial>> GetRequiredTotalsAsync(
        IReadOnlyCollection<Guid> workAreaIds,
        Guid? materialId,
        CancellationToken cancellationToken = default)
    {
        // 08/12/2026: "cần" của một khu là NHU CẦU THỰC do các nhiệm vụ khai (task_material_plan), không còn lấy
        // max với ước lượng ban đầu của giáo xứ. Ước lượng chỉ còn là trần phân bổ ban đầu (ParishDistributionLimits).
        // Khu chưa có dòng nhu cầu nhiệm vụ nào (dữ liệu seed cũ, projection rỗng) vẫn tạm dùng ước lượng để không
        // mất nhu cầu; ngay khi có ít nhất một nhiệm vụ khai vật tư thì chỉ số của nhiệm vụ quyết định.
        var plannedAreas = await dbContext.Set<TaskMaterialPlan>().AsNoTracking()
            .Where(plan => workAreaIds.Contains(plan.WorkAreaId))
            .Select(plan => plan.WorkAreaId)
            .Distinct()
            .ToListAsync(cancellationToken);

        var planned =
            from plan in dbContext.Set<TaskMaterialPlan>().AsNoTracking()
            from item in plan.Items
            where workAreaIds.Contains(plan.WorkAreaId)
            select new { plan.WorkAreaId, item.MaterialId, item.RequiredQuantity };

        if (materialId is { } material)
        {
            planned = planned.Where(row => row.MaterialId == material);
        }

        var byTask = await planned
            .GroupBy(row => new { row.WorkAreaId, row.MaterialId })
            .Select(group => new QuantityByMaterial(group.Key.WorkAreaId, group.Key.MaterialId, group.Sum(row => row.RequiredQuantity)))
            .ToListAsync(cancellationToken);

        if (plannedAreas.Count == workAreaIds.Distinct().Count())
        {
            return byTask;
        }

        var estimateAreas = workAreaIds.Where(id => !plannedAreas.Contains(id)).ToList();
        var estimates =
            from requirement in dbContext.MaterialRequirements.AsNoTracking()
            where estimateAreas.Contains(requirement.WorkAreaId) && requirement.Status == RequirementStatus.Active
            select new { requirement.WorkAreaId, requirement.MaterialId, requirement.RequiredQuantity };

        if (materialId is { } estimatedMaterial)
        {
            estimates = estimates.Where(row => row.MaterialId == estimatedMaterial);
        }

        var byEstimate = await estimates
            .GroupBy(row => new { row.WorkAreaId, row.MaterialId })
            .Select(group => new QuantityByMaterial(group.Key.WorkAreaId, group.Key.MaterialId, group.Sum(row => row.RequiredQuantity)))
            .ToListAsync(cancellationToken);

        return byEstimate.Concat(byTask).ToList();
    }

    public async Task<IReadOnlyList<QuantityByMaterial>> GetAllocatedTotalsAsync(
        IReadOnlyCollection<Guid> workAreaIds,
        Guid? materialId,
        CancellationToken cancellationToken = default)
    {
        var query =
            from allocation in dbContext.MaterialAllocations.AsNoTracking()
            from item in allocation.Items
            where workAreaIds.Contains(allocation.WorkAreaId)
            select new { allocation.WorkAreaId, item.MaterialId, item.AllocatedQuantity };
        if (materialId is { } material)
        {
            query = query.Where(row => row.MaterialId == material);
        }

        return await query
            .GroupBy(row => new { row.WorkAreaId, row.MaterialId })
            .Select(group => new QuantityByMaterial(group.Key.WorkAreaId, group.Key.MaterialId, group.Sum(row => row.AllocatedQuantity)))
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// P2-3: quantity lent to each work area per material — accepted/issued/in-use loans the officer matched to a
    /// catalog material. Not stock (never in the ledger) but it covers the requirement.
    /// </summary>
    public async Task<IReadOnlyList<QuantityByMaterial>> GetBorrowedTotalsAsync(
        IReadOnlyCollection<Guid> workAreaIds,
        Guid? materialId,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.Set<BorrowedItem>().AsNoTracking()
            .Where(item => item.MaterialId != null && item.WorkAreaId != null &&
                (item.Status == BorrowedItemStatus.Accepted || item.Status == BorrowedItemStatus.Issued ||
                 item.Status == BorrowedItemStatus.InUse))
            .Where(item => workAreaIds.Contains(item.WorkAreaId!.Value));
        if (materialId is { } material)
        {
            query = query.Where(item => item.MaterialId == material);
        }

        return await query
            .GroupBy(item => new { WorkAreaId = item.WorkAreaId!.Value, MaterialId = item.MaterialId!.Value })
            .Select(group => new QuantityByMaterial(group.Key.WorkAreaId, group.Key.MaterialId, group.Sum(item => item.Quantity)))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<MaterialTransaction>> ListTransactionsAsync(TransactionQuery query, CancellationToken cancellationToken = default)    {
        var transactions = dbContext.MaterialTransactions.AsNoTracking()
            .Where(transaction => transaction.MaterialId == query.MaterialId && query.WorkAreaIds.Contains(transaction.WorkAreaId));

        if (query.From is { } from)
        {
            transactions = transactions.Where(transaction => transaction.TransactionDate >= from);
        }

        if (query.To is { } to)
        {
            transactions = transactions.Where(transaction => transaction.TransactionDate <= to);
        }

        return await transactions
            .OrderByDescending(transaction => transaction.TransactionDate)
            .ThenBy(transaction => transaction.MaterialTransactionId)
            .Take(query.Limit)
            .ToListAsync(cancellationToken);
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation(MaterialTransactionConfiguration.OpeningStockIndex))
        {
            throw new DomainRuleException(
                "OPENING_STOCK_ALREADY_RECORDED",
                "Opening stock was already recorded for this material in this work area. Use an inventory adjustment.");
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation(MaterialTransactionConfiguration.ReferenceIndex))
        {
            throw new DomainRuleException(
                "TRANSACTION_ALREADY_POSTED",
                "This source record was already posted to the stock ledger.");
        }
    }
}

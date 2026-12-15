using BuildingBlocks.Security;
using Resource.Application.Abstractions;
using Resource.Application.Catalog;
using Resource.Application.Contributions;
using Resource.Application.Shortages;
using Resource.Contracts.Events;
using Resource.Domain;
using Resource.Domain.Catalog;
using Resource.Domain.Inventory;
using Resource.Domain.Scope;

namespace Resource.Application.Inventory;

/// <summary>
/// 07/12/2026 — ghi sổ điều chỉnh thừa/thiếu của một phiên kiểm kê đã khoá số. Tách khỏi handler để
/// luồng "duyệt" (phiên cũ đã gửi duyệt) và luồng mới "lưu thật" (finalize thẳng từ nháp) dùng chung đúng
/// một bộ kiểm tra tồn và một cách ghi sổ, tránh lệch hành vi.
/// </summary>
public sealed class StocktakeLedgerPoster(
    IInventoryStore inventory,
    IParishInventoryStore parishInventory,
    IWorkAreaStockLock workAreaLock,
    IParishStockLock parishLock,
    InventoryReader reader,
    ShortageTracker shortages,
    IMaterialCatalogStore catalog,
    IIntegrationEventPublisher publisher,
    ICurrentUser currentUser)
{
    public async Task<IReadOnlyDictionary<Guid, Material>> PostAsync(
        Stocktake stocktake,
        WorkAreaScope? scope,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var varying = stocktake.Items.Where(item => item.Variance != 0).ToList();
        var materials = (await catalog.GetMaterialsAsync(
                stocktake.Items.Select(item => item.MaterialId).Distinct().ToList(), cancellationToken))
            .ToDictionary(material => material.MaterialId);
        var note = $"Kiểm kê {ParishClock.Today(now):dd/MM/yyyy}";

        if (scope is not null)
        {
            var snapshots = new List<ShortageTracker.Snapshot>();
            foreach (var item in varying)
            {
                snapshots.Add(await shortages.CaptureAsync(scope, item.MaterialId, cancellationToken));
            }

            await using (var lease = await workAreaLock.AcquireAsync(scope.WorkAreaId, cancellationToken))
            {
                if (varying.FirstOrDefault(item => item.Variance < 0) is not null)
                {
                    await StockGuard.EnsureUnallocatedAsync(
                        reader,
                        scope,
                        materials,
                        varying.Where(item => item.Variance < 0).Select(item => (item.MaterialId, -item.Variance)),
                        cancellationToken);
                }

                foreach (var item in varying)
                {
                    inventory.Append(MaterialTransaction.Post(
                        scope.WorkAreaId,
                        item.MaterialId,
                        item.Variance > 0 ? TransactionType.AdjustmentSurplus : TransactionType.AdjustmentLost,
                        Math.Abs(item.Variance),
                        now,
                        currentUser.UserId,
                        Note(note, item),
                        TransactionReferenceType.StocktakeItem,
                        item.StocktakeItemId));
                }

                await inventory.SaveChangesAsync(cancellationToken);
                await lease.CommitAsync(cancellationToken);
            }

            foreach (var snapshot in snapshots)
            {
                await shortages.PublishIfChangedAsync(snapshot, cancellationToken);
            }
        }
        else
        {
            await using (var lease = await parishLock.AcquireAsync(stocktake.ParishId, stocktake.SeasonId, cancellationToken, communityId: null))
            {
                if (varying.Any(item => item.Variance < 0))
                {
                    var totals = (await parishInventory.GetTotalsAsync(stocktake.ParishId, stocktake.SeasonId, null, cancellationToken, communityId: null))
                        .ToDictionary(row => row.MaterialId, row => row.Quantity);
                    foreach (var item in varying.Where(item => item.Variance < 0))
                    {
                        var available = totals.GetValueOrDefault(item.MaterialId);
                        if (-item.Variance > available)
                        {
                            var material = materials[item.MaterialId];
                            throw new DomainRuleException(
                                "STOCKTAKE_LOSS_EXCEEDS_STOCK",
                                $"Only {available} {material.Unit} of {material.Code} is in the parish warehouse; {(-item.Variance)} was counted as lost.");
                        }
                    }
                }

                foreach (var item in varying)
                {
                    parishInventory.Append(ParishMaterialTransaction.Post(
                        stocktake.ParishId,
                        stocktake.SeasonId,
                        item.MaterialId,
                        item.Variance > 0 ? TransactionType.AdjustmentSurplus : TransactionType.AdjustmentLost,
                        Math.Abs(item.Variance),
                        now,
                        currentUser.UserId,
                        Note(note, item),
                        TransactionReferenceType.StocktakeItem,
                        item.StocktakeItemId));
                }

                await parishInventory.SaveChangesAsync(cancellationToken);
                await lease.CommitAsync(cancellationToken);
            }

            foreach (var materialId in varying.Select(item => item.MaterialId).Distinct())
            {
                var material = materials[materialId];
                var remaining = Math.Max(0, (await parishInventory.GetTotalsAsync(
                        stocktake.ParishId, stocktake.SeasonId, materialId, cancellationToken, communityId: null))
                    .Sum(row => row.Quantity));
                await publisher.PublishAsync(
                    ParishMaterialStockChanged.EventType,
                    ParishMaterialStockChanged.Version,
                    new ParishMaterialStockChanged(stocktake.ParishId, stocktake.SeasonId, materialId, remaining,
                        DateTimeOffset.UtcNow, material.Code, material.Name, material.Unit),
                    "parish_material",
                    materialId,
                    cancellationToken: cancellationToken);
            }
        }

        // P2-8: người đếm (và giáo xứ) biết phiếu đã khoá số, tồn kho đã điều chỉnh.
        await publisher.PublishAsync(
            StocktakeReviewed.EventType,
            StocktakeReviewed.Version,
            new StocktakeReviewed(stocktake.StocktakeId, stocktake.ParishId, stocktake.SeasonId, stocktake.WorkAreaId,
                stocktake.CountedByUserId, currentUser.UserId, StocktakeReviewed.Approved, stocktake.SelfApprovalReason,
                DateTimeOffset.UtcNow),
            "stocktake",
            stocktake.StocktakeId,
            cancellationToken: cancellationToken);

        return materials;
    }

    private static string Note(string prefix, StocktakeItem item) =>
        string.IsNullOrWhiteSpace(item.VarianceReason) ? prefix : $"{prefix}: {item.VarianceReason}";
}

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Resource.Application.Abstractions;
using Resource.Application.Inventory;
using Resource.Contracts.Events;
using Resource.Domain.Purchases;
using Resource.Infrastructure.Data;

namespace Resource.Infrastructure.Reporting;

/// <summary>Rebuild absolute dashboard snapshots from Resource-owned data after startup. No ledger writes.</summary>
public sealed class ReportingReconciliationWorker(IServiceScopeFactory scopes, IHostApplicationLifetime lifetime,
    ILogger<ReportingReconciliationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = lifetime.ApplicationStarted.Register(() => started.TrySetResult());
        await started.Task.WaitAsync(stoppingToken);
        for (var attempt = 1; attempt <= 3 && !stoppingToken.IsCancellationRequested; attempt++)
        {
            try
            {
                await ReconcileAsync(stoppingToken);
                return;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception error)
            {
                logger.LogWarning(error, "Reporting snapshot reconciliation attempt {Attempt} failed", attempt);
                if (attempt < 3) await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
            }
        }
    }

    private async Task ReconcileAsync(CancellationToken ct)
    {
        for (var page = 0; ; page++)
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ResourceDbContext>();
            var areas = await db.WorkAreaScopes.AsNoTracking().OrderBy(a => a.WorkAreaId).Skip(page * 100).Take(100).ToListAsync(ct);
            var reader = scope.ServiceProvider.GetRequiredService<InventoryReader>();
            var publisher = scope.ServiceProvider.GetRequiredService<IIntegrationEventPublisher>();
            // A short reconciliation transaction also serializes with writers that do not use the stock advisory lock.
            var sourceTypes = new HashSet<string> { "MaterialTransaction", "MaterialRequirement", "TaskMaterialPlan", "TaskMaterialPlanItem",
                "MaterialAllocation", "MaterialAllocationItem", "BorrowedItem" };
            var tables = db.Model.GetEntityTypes().Where(e => sourceTypes.Contains(e.ClrType.Name))
                .Select(e => e.GetTableName()).Where(n => n is not null).Distinct().Order().Select(n => "\"" + n + "\"");
            var lockSql = "LOCK TABLE " + string.Join(", ", tables) + " IN SHARE MODE";
            foreach (var area in areas)
            {
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                await db.Database.ExecuteSqlRawAsync(lockSql, ct);
                var at = DateTimeOffset.UtcNow;
                foreach (var row in await reader.ReadAsync([area], null, ct))
                    await publisher.PublishAsync(MaterialBalanceChanged.EventType, MaterialBalanceChanged.Version,
                        new MaterialBalanceChanged(area.WorkAreaId, area.SeasonId, area.ParishId, row.MaterialId,
                            row.Required, row.ConfirmedAvailable, row.Shortage, at, row.MaterialCode, row.MaterialName, row.Unit),
                        "work_area_material", area.WorkAreaId, ct);
                var cancelled = await db.PurchaseRequests.AsNoTracking()
                    .Where(r => r.WorkAreaId == area.WorkAreaId && r.Status == PurchaseRequestStatus.Cancelled).ToListAsync(ct);
                foreach (var request in cancelled)
                    await publisher.PublishAsync(PurchaseRequestCancelled.EventType, PurchaseRequestCancelled.Version,
                        new PurchaseRequestCancelled(request.PurchaseRequestId, area.WorkAreaId, area.SeasonId, area.ParishId,
                            request.RequestedByUserId, request.UpdatedAt ?? at), "purchase_request", request.PurchaseRequestId, ct);
                await transaction.CommitAsync(ct);
            }
            if (areas.Count < 100) break;
        }
        logger.LogInformation("Reporting snapshot reconciliation completed");
    }
}

using BuildingBlocks.Security;
using Resource.Application.Abstractions;
using Resource.Application.Catalog;
using Resource.Application.Contributions;
using Resource.Application.Scope;
using Resource.Application.Shortages;
using Resource.Contracts.Events;
using Resource.Domain;
using Resource.Domain.Catalog;
using Resource.Domain.Inventory;
using Resource.Domain.Scope;

namespace Resource.Application.Inventory;

public sealed record OpenStocktakeCommand(Guid SeasonId, Guid? WorkAreaId, string? Note);

public sealed record UpdateStocktakeCountsCommand(
    Guid StocktakeId,
    long? Version,
    IReadOnlyCollection<StocktakeCountInput> Lines);

public sealed record SubmitStocktakeCommand(Guid StocktakeId, long? Version);

public sealed record AddStocktakeItemCommand(Guid StocktakeId, long? Version, Guid MaterialId);

public sealed record ApproveStocktakeCommand(Guid StocktakeId, long? Version, string? SelfApprovalReason = null);

public sealed record RejectStocktakeCommand(Guid StocktakeId, long? Version, string? Reason);

public sealed record ListStocktakesQuery(
    Guid? SeasonId,
    Guid? WorkAreaId,
    StocktakeStatus? Status,
    int Page,
    int Size,
    Guid? ParishId = null);

/// <summary>
/// Who may run a count: the material officer of the work area or the parish committee (a count is never performed by
/// somebody who does not own the stock). ADMIN is read-only everywhere (spec §2.1).
/// </summary>
public sealed class StocktakeAccess(WorkAreaAccess areas, ICurrentUser currentUser)
{
    public async Task<WorkAreaScope> RequireWritableAreaAsync(Guid workAreaId, CancellationToken cancellationToken = default)
    {
        if (currentUser.Role == GrottoWorksRoles.MaterialOfficer)
        {
            return await areas.ForMaterialOfficerCloseoutAsync(workAreaId, cancellationToken);
        }

        if (currentUser.Role == GrottoWorksRoles.Parish)
        {
            var scope = await areas.ForReadAsync(workAreaId, cancellationToken);
            WorkAreaAccess.EnsureWritable(scope);
            return scope;
        }

        throw DomainRuleException.Forbidden(
            "STOCKTAKE_ACCESS_DENIED",
            "Only the material officer of the work area or the parish committee can count its stock.");
    }

    public static void EnsureMayApprove(string? role)
    {
        if (role != GrottoWorksRoles.Parish)
        {
            throw DomainRuleException.Forbidden(
                "STOCKTAKE_APPROVAL_DENIED",
                "Only the parish committee can approve a stocktake.");
        }
    }
}

/// <summary>Loads a stocktake the caller may change, with the work-area scope when it is a work-area count.</summary>
public sealed class StocktakeContext(
    IStocktakeStore store,
    ParishWarehouseAccess parishAccess)
{
    public async Task<(Stocktake Stocktake, WorkAreaScope? Scope)> LoadForWriteAsync(
        Guid stocktakeId,
        CancellationToken cancellationToken = default)
    {
        var stocktake = await store.GetAsync(stocktakeId, cancellationToken) ?? throw NotFound();
        if (stocktake.WorkAreaId is not null)
        {
            // 03/12/2026: work-area counts are retired — the area returns its surplus with a material return.
            throw DomainRuleException.Validation("STOCKTAKE_LOCATION_UNSUPPORTED",
                "Only the parish warehouse is counted at end of season; work areas return their surplus instead.");
        }

        var (_, parishId) = await parishAccess.RequireCloseoutSeasonAsync(stocktake.SeasonId, cancellationToken);
        if (parishId != stocktake.ParishId)
        {
            throw NotFound();
        }

        return (stocktake, null);
    }

    public static DomainRuleException NotFound() =>
        DomainRuleException.NotFound("STOCKTAKE_NOT_FOUND", "The stocktake does not exist.");
}

/// <summary>
/// F-RES-22 <c>openStocktake</c>: freezes the ledger balance of every material of a location ("ảnh chụp số hệ thống")
/// and starts the count. Only one draft/submitted count can be open per location and season.
/// </summary>
public sealed class OpenStocktakeCommandHandler(
    StocktakeAccess access,
    ParishWarehouseAccess parishAccess,
    IInventoryStore inventory,
    IParishInventoryStore parishInventory,
    IStocktakeStore store,
    IMaterialCatalogStore catalog,
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork)
{
    public Task<StocktakeDto> HandleAsync(OpenStocktakeCommand command, CancellationToken cancellationToken = default) =>
        unitOfWork.ExecuteAsync(() => HandleInTransactionAsync(command, cancellationToken), cancellationToken);

    private async Task<StocktakeDto> HandleInTransactionAsync(OpenStocktakeCommand command, CancellationToken cancellationToken)
    {
        // 03/12/2026: end-of-season count belongs to the parish warehouse only; a work area returns its surplus through
        // the material-return flow instead of counting its own stock.
        if (command.WorkAreaId is not null)
        {
            throw DomainRuleException.Validation("STOCKTAKE_LOCATION_UNSUPPORTED",
                "Only the parish warehouse is counted at end of season; work areas return their surplus instead.");
        }

        Guid parishId;
        WorkAreaScope? scope = null;
        List<(Guid MaterialId, decimal SystemQuantity)> snapshot;

        if (command.WorkAreaId is { } workAreaId)
        {
            scope = await access.RequireWritableAreaAsync(workAreaId, cancellationToken);
            if (scope.SeasonId != command.SeasonId)
            {
                throw DomainRuleException.Validation("STOCKTAKE_SEASON_MISMATCH", "The work area belongs to another season.");
            }

            parishId = scope.ParishId;
            snapshot = (await inventory.GetLedgerTotalsAsync([workAreaId], null, cancellationToken))
                .Where(row => row.Quantity != 0)
                .Select(row => (row.MaterialId, row.Quantity))
                .ToList();
        }
        else
        {
            var (_, writableParishId) = await parishAccess.RequireCloseoutSeasonAsync(command.SeasonId, cancellationToken);
            parishId = writableParishId;
            snapshot = (await parishInventory.GetTotalsAsync(parishId, command.SeasonId, null, cancellationToken))
                .Where(row => row.Quantity != 0)
                .Select(row => (row.MaterialId, row.Quantity))
                .ToList();
        }

        if (await store.HasOpenAsync(parishId, command.SeasonId, scope?.WorkAreaId, cancellationToken))
        {
            throw new DomainRuleException(
                "STOCKTAKE_ALREADY_OPEN",
                "A stocktake of this location and season is still open. Finish it before opening another.");
        }

        var now = DateTimeOffset.UtcNow;
        var stocktake = Stocktake.Open(
            parishId,
            command.SeasonId,
            scope?.WorkAreaId,
            scope is null ? StocktakeLocation.ParishWarehouse : StocktakeLocation.WorkArea,
            snapshot,
            command.Note,
            currentUser.UserId,
            now);
        store.Add(stocktake);
        await store.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(stocktake, scope?.Name, cancellationToken);
    }

    private async Task<StocktakeDto> ToDtoAsync(Stocktake stocktake, string? workAreaName, CancellationToken cancellationToken)
    {
        var materials = (await catalog.GetMaterialsAsync(
                stocktake.Items.Select(item => item.MaterialId).Distinct().ToList(), cancellationToken))
            .ToDictionary(material => material.MaterialId);
        return StocktakeDto.From(stocktake, materials, workAreaName);
    }
}

/// <summary>F-RES-22 <c>updateStocktake</c>: records the physical quantities of every line while the count is a draft.</summary>
public sealed class UpdateStocktakeCountsCommandHandler(
    StocktakeContext context,
    IStocktakeStore store,
    IMaterialCatalogStore catalog,
    IUnitOfWork unitOfWork)
{
    public Task<StocktakeDto> HandleAsync(UpdateStocktakeCountsCommand command, CancellationToken cancellationToken = default) =>
        unitOfWork.ExecuteAsync(() => HandleInTransactionAsync(command, cancellationToken), cancellationToken);

    private async Task<StocktakeDto> HandleInTransactionAsync(
        UpdateStocktakeCountsCommand command,
        CancellationToken cancellationToken)
    {
        var (stocktake, scope) = await context.LoadForWriteAsync(command.StocktakeId, cancellationToken);
        stocktake.EnsureVersion(command.Version);
        stocktake.RecordCounts(command.Lines, DateTimeOffset.UtcNow);
        await store.SaveChangesAsync(cancellationToken);

        var materials = (await catalog.GetMaterialsAsync(
                stocktake.Items.Select(item => item.MaterialId).Distinct().ToList(), cancellationToken))
            .ToDictionary(material => material.MaterialId);
        return StocktakeDto.From(stocktake, materials, scope?.Name);
    }
}

/// <summary>
/// P2-4 (01/12/2026) <c>addStocktakeItem</c>: add a material the ledger does not hold (system quantity 0) so stock that
/// physically exists can be counted and posted as ADJUSTMENT_SURPLUS on approval.
/// </summary>
public sealed class AddStocktakeItemCommandHandler(
    StocktakeContext context,
    IStocktakeStore store,
    IMaterialCatalogStore catalog,
    IUnitOfWork unitOfWork)
{
    public Task<StocktakeDto> HandleAsync(AddStocktakeItemCommand command, CancellationToken cancellationToken = default) =>
        unitOfWork.ExecuteAsync(() => HandleInTransactionAsync(command, cancellationToken), cancellationToken);

    private async Task<StocktakeDto> HandleInTransactionAsync(AddStocktakeItemCommand command, CancellationToken cancellationToken)
    {
        var (stocktake, scope) = await context.LoadForWriteAsync(command.StocktakeId, cancellationToken);
        stocktake.EnsureVersion(command.Version);

        var material = (await catalog.GetMaterialsAsync([command.MaterialId], cancellationToken)).SingleOrDefault();
        if (material is null)
        {
            throw DomainRuleException.NotFound("MATERIAL_UNKNOWN", "The material does not exist.");
        }

        if (material.Status != CatalogStatus.Active)
        {
            throw new DomainRuleException("MATERIAL_INACTIVE", "The material is inactive, so it cannot be counted.");
        }

        stocktake.AddOffBookItem(command.MaterialId, DateTimeOffset.UtcNow);
        await store.SaveChangesAsync(cancellationToken);

        var materials = (await catalog.GetMaterialsAsync(
                stocktake.Items.Select(item => item.MaterialId).Distinct().ToList(), cancellationToken))
            .ToDictionary(row => row.MaterialId);
        return StocktakeDto.From(stocktake, materials, scope?.Name);
    }
}

/// <summary>F-RES-22 <c>submitStocktake</c>: closes the counting phase; every line needs a count and a reason for variance.</summary>
public sealed class SubmitStocktakeCommandHandler(
    StocktakeContext context,
    IStocktakeStore store,
    IMaterialCatalogStore catalog,
    IUnitOfWork unitOfWork)
{
    public Task<StocktakeDto> HandleAsync(SubmitStocktakeCommand command, CancellationToken cancellationToken = default) =>
        unitOfWork.ExecuteAsync(() => HandleInTransactionAsync(command, cancellationToken), cancellationToken);

    private async Task<StocktakeDto> HandleInTransactionAsync(SubmitStocktakeCommand command, CancellationToken cancellationToken)
    {
        var (stocktake, scope) = await context.LoadForWriteAsync(command.StocktakeId, cancellationToken);
        stocktake.EnsureVersion(command.Version);
        stocktake.Submit(DateTimeOffset.UtcNow);
        await store.SaveChangesAsync(cancellationToken);

        var materials = (await catalog.GetMaterialsAsync(
                stocktake.Items.Select(item => item.MaterialId).Distinct().ToList(), cancellationToken))
            .ToDictionary(material => material.MaterialId);
        return StocktakeDto.From(stocktake, materials, scope?.Name);
    }
}

/// <summary>F-RES-22 <c>rejectStocktake</c> (PARISH): a submitted count is refused with a reason; nothing is posted.</summary>
public sealed class RejectStocktakeCommandHandler(
    StocktakeContext context,
    IStocktakeStore store,
    IMaterialCatalogStore catalog,
    IIntegrationEventPublisher publisher,
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork)
{
    public Task<StocktakeDto> HandleAsync(RejectStocktakeCommand command, CancellationToken cancellationToken = default) =>
        unitOfWork.ExecuteAsync(() => HandleInTransactionAsync(command, cancellationToken), cancellationToken);

    private async Task<StocktakeDto> HandleInTransactionAsync(RejectStocktakeCommand command, CancellationToken cancellationToken)
    {
        StocktakeAccess.EnsureMayApprove(currentUser.Role);
        var (stocktake, scope) = await context.LoadForWriteAsync(command.StocktakeId, cancellationToken);
        stocktake.EnsureVersion(command.Version);
        stocktake.Reject(currentUser.UserId, command.Reason, DateTimeOffset.UtcNow);
        await store.SaveChangesAsync(cancellationToken);

        // P2-8: người đếm biết ngay phiếu bị từ chối (và lý do) mà không phải mở lại trang.
        await publisher.PublishAsync(
            StocktakeReviewed.EventType,
            StocktakeReviewed.Version,
            new StocktakeReviewed(stocktake.StocktakeId, stocktake.ParishId, stocktake.SeasonId, stocktake.WorkAreaId,
                stocktake.CountedByUserId, currentUser.UserId, StocktakeReviewed.Rejected, stocktake.RejectionReason,
                DateTimeOffset.UtcNow),
            "stocktake",
            stocktake.StocktakeId,
            cancellationToken: cancellationToken);

        var materials = (await catalog.GetMaterialsAsync(
                stocktake.Items.Select(item => item.MaterialId).ToList(), cancellationToken))
            .ToDictionary(material => material.MaterialId);
        return StocktakeDto.From(stocktake, materials, scope?.Name);
    }
}

/// <summary>
/// F-RES-22 <c>approveStocktake</c> (PARISH, must differ from the counter): posts one ledger correction per varying
/// line — <c>ADJUSTMENT_SURPLUS</c> when more usable stock was counted, <c>ADJUSTMENT_LOST</c> when less.
/// </summary>
public sealed class ApproveStocktakeCommandHandler(
    StocktakeContext context,
    IInventoryStore inventory,
    IParishInventoryStore parishInventory,
    IWorkAreaStockLock workAreaLock,
    IParishStockLock parishLock,
    InventoryReader reader,
    ShortageTracker shortages,
    IMaterialCatalogStore catalog,
    IIntegrationEventPublisher publisher,
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork)
{
    public Task<StocktakeDto> HandleAsync(ApproveStocktakeCommand command, CancellationToken cancellationToken = default) =>
        unitOfWork.ExecuteAsync(() => HandleInTransactionAsync(command, cancellationToken), cancellationToken);

    private async Task<StocktakeDto> HandleInTransactionAsync(ApproveStocktakeCommand command, CancellationToken cancellationToken)
    {
        StocktakeAccess.EnsureMayApprove(currentUser.Role);
        var (stocktake, scope) = await context.LoadForWriteAsync(command.StocktakeId, cancellationToken);
        stocktake.EnsureVersion(command.Version);

        var now = DateTimeOffset.UtcNow;
        stocktake.Approve(currentUser.UserId, command.SelfApprovalReason, now);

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
            await using (var lease = await parishLock.AcquireAsync(stocktake.ParishId, stocktake.SeasonId, cancellationToken))
            {
                if (varying.Any(item => item.Variance < 0))
                {
                    var totals = (await parishInventory.GetTotalsAsync(stocktake.ParishId, stocktake.SeasonId, null, cancellationToken))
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
                        stocktake.ParishId, stocktake.SeasonId, materialId, cancellationToken))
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

        // P2-8: người đếm (và giáo xứ) biết phiếu đã duyệt, tồn kho đã điều chỉnh.
        await publisher.PublishAsync(
            StocktakeReviewed.EventType,
            StocktakeReviewed.Version,
            new StocktakeReviewed(stocktake.StocktakeId, stocktake.ParishId, stocktake.SeasonId, stocktake.WorkAreaId,
                stocktake.CountedByUserId, currentUser.UserId, StocktakeReviewed.Approved, stocktake.SelfApprovalReason,
                DateTimeOffset.UtcNow),
            "stocktake",
            stocktake.StocktakeId,
            cancellationToken: cancellationToken);

        return StocktakeDto.From(stocktake, materials, scope?.Name);
    }

    private static string Note(string prefix, StocktakeItem item) =>
        string.IsNullOrWhiteSpace(item.VarianceReason) ? prefix : $"{prefix}: {item.VarianceReason}";
}

/// <summary>F-RES-22 <c>listStocktakes</c>: counts the caller may see (PARISH whole parish, LEADER/MO their areas).</summary>
public sealed class ListStocktakesQueryHandler(
    ParishWarehouseAccess parishAccess,
    IWorkAreaScopeStore scopes,
    IStocktakeStore store,
    IMaterialCatalogStore catalog,
    ICurrentUser currentUser)
{
    public async Task<PagedResult<StocktakeDto>> HandleAsync(ListStocktakesQuery query, CancellationToken cancellationToken = default)
    {
        var parishId = ResolveParish(query.ParishId);
        var visibleAreas = await VisibleAreasAsync(parishId, query.SeasonId, cancellationToken);
        var page = await store.SearchAsync(
            new StocktakeSearch(parishId, query.SeasonId, visibleAreas, query.Status, query.Page, query.Size),
            cancellationToken);

        var materials = (await catalog.GetMaterialsAsync(
                page.Items.SelectMany(stocktake => stocktake.Items).Select(item => item.MaterialId).Distinct().ToList(),
                cancellationToken))
            .ToDictionary(material => material.MaterialId);
        var names = (await scopes.ListByParishAsync(parishId, null, cancellationToken))
            .ToDictionary(scope => scope.WorkAreaId, scope => scope.Name);

        return new PagedResult<StocktakeDto>(
            page.Items.Select(stocktake => StocktakeDto.From(
                stocktake,
                materials,
                stocktake.WorkAreaId is { } areaId ? names.GetValueOrDefault(areaId) : null)).ToList(),
            page.TotalItems);
    }

    internal async Task<IReadOnlyCollection<Guid>?> VisibleAreasAsync(
        Guid parishId,
        Guid? seasonId,
        CancellationToken cancellationToken)
    {
        if (currentUser.Role is GrottoWorksRoles.Parish or GrottoWorksRoles.Admin)
        {
            return null;
        }

        var all = await scopes.ListByParishAsync(parishId, seasonId, cancellationToken);
        var mine = all.Where(scope => currentUser.Role == GrottoWorksRoles.Leader
                ? scope.LeaderUserId == currentUser.UserId
                : scope.MaterialOfficerUserId == currentUser.UserId)
            .Select(scope => scope.WorkAreaId)
            .ToList();
        return mine;
    }

    private Guid ResolveParish(Guid? requested)
    {
        if (currentUser.Role == GrottoWorksRoles.Admin)
        {
            return requested ?? parishAccess.RequireReadParish(null);
        }

        return currentUser.ParishId
            ?? throw DomainRuleException.Forbidden("PARISH_SCOPE_REQUIRED", "Your account is not attached to a parish.");
    }
}

/// <summary>F-RES-22 <c>getStocktake</c>.</summary>
public sealed class GetStocktakeQueryHandler(
    IWorkAreaScopeStore scopes,
    IStocktakeStore store,
    IMaterialCatalogStore catalog,
    ICurrentUser currentUser)
{
    public async Task<StocktakeDto> HandleAsync(Guid stocktakeId, CancellationToken cancellationToken = default)
    {
        var stocktake = await store.GetAsync(stocktakeId, cancellationToken)
            ?? throw StocktakeContext.NotFound();

        if (currentUser.Role != GrottoWorksRoles.Admin)
        {
            var parishId = currentUser.ParishId
                ?? throw DomainRuleException.Forbidden("PARISH_SCOPE_REQUIRED", "Your account is not attached to a parish.");
            if (stocktake.ParishId != parishId)
            {
                throw StocktakeContext.NotFound();
            }
        }

        if (stocktake.WorkAreaId is { } workAreaId &&
            currentUser.Role is GrottoWorksRoles.Leader or GrottoWorksRoles.MaterialOfficer)
        {
            var scope = await scopes.GetAsync(workAreaId, cancellationToken);
            var owns = scope is not null && (currentUser.Role == GrottoWorksRoles.Leader
                ? scope.LeaderUserId == currentUser.UserId
                : scope.MaterialOfficerUserId == currentUser.UserId);
            if (!owns)
            {
                throw StocktakeContext.NotFound();
            }
        }

        var materials = (await catalog.GetMaterialsAsync(
                stocktake.Items.Select(item => item.MaterialId).Distinct().ToList(), cancellationToken))
            .ToDictionary(material => material.MaterialId);
        var name = stocktake.WorkAreaId is { } area
            ? (await scopes.GetAsync(area, cancellationToken))?.Name
            : null;
        return StocktakeDto.From(stocktake, materials, name);
    }
}

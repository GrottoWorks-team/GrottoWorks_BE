using BuildingBlocks.Security;
using Resource.Application.Abstractions;
using Resource.Application.Catalog;
using Resource.Application.Scope;
using Resource.Application.Shortages;
using Resource.Contracts.Events;
using Resource.Domain;
using Resource.Domain.Catalog;
using Resource.Domain.Inventory;
using Resource.Domain.Scope;

namespace Resource.Application.Inventory;

public sealed record CreateParishReturnCommand(
    Guid SeasonId,
    Guid SourceWorkAreaId,
    IReadOnlyList<ParishReturnLineInput> Items,
    string? Note);

public sealed record ParishReturnFilter(
    int Page,
    int Size,
    Guid? SeasonId,
    Guid? WorkAreaId,
    ParishReturnStatus? Status,
    Guid? ParishId = null);

public sealed record ConfirmParishReturnCommand(
    Guid ParishReturnId,
    long? Version,
    IReadOnlyList<ParishReturnReceiptLineInput> Items,
    string? Note);

public sealed record CancelParishReturnCommand(Guid ParishReturnId, long? Version, string? Reason);

/// <summary>Who may send stock back: the material officer of the source area or the parish committee.</summary>
public sealed class ParishReturnAccess(WorkAreaAccess areas, ICurrentUser currentUser)
{
    public async Task<WorkAreaScope> RequireWritableSourceAsync(Guid workAreaId, CancellationToken cancellationToken = default)
    {
        WorkAreaScope scope;
        if (currentUser.Role == GrottoWorksRoles.MaterialOfficer)
        {
            scope = await areas.ForMaterialOfficerCloseoutAsync(workAreaId, cancellationToken);
        }
        else if (currentUser.Role == GrottoWorksRoles.Parish)
        {
            scope = await areas.ForReadAsync(workAreaId, cancellationToken);
            WorkAreaAccess.EnsureWritable(scope);
        }
        else
        {
            throw DomainRuleException.Forbidden(
                "PARISH_RETURN_ACCESS_DENIED",
                "Only the material officer of the work area or the parish committee can return its stock.");
        }

        if (scope.CommunityId is not null)
        {
            throw DomainRuleException.Forbidden(
                "PARISH_WAREHOUSE_AREA_REQUIRED",
                "A community work area must send unused stock through a community return.");
        }

        return scope;
    }
}

/// <summary>
/// F-RES-23 <c>createParishReturn</c>: unused stock of one work area goes back to the parish warehouse instead of
/// staying in an area that will be archived. Stock leaves the area ledger now (TRANSFER_OUT) under the area stock lock,
/// so nobody can allocate it in the meantime; the parish confirms what arrived.
/// </summary>
public sealed class CreateParishReturnCommandHandler(
    ParishReturnAccess access,
    IInventoryStore inventory,
    IWorkAreaStockLock stockLock,
    InventoryReader reader,
    ShortageTracker shortages,
    IMaterialCatalogStore catalog,
    IParishReturnStore store,
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork)
{
    public Task<ParishReturnDto> HandleAsync(CreateParishReturnCommand command, CancellationToken cancellationToken = default) =>
        unitOfWork.ExecuteAsync(() => HandleInTransactionAsync(command, cancellationToken), cancellationToken);

    private async Task<ParishReturnDto> HandleInTransactionAsync(
        CreateParishReturnCommand command,
        CancellationToken cancellationToken)
    {
        var scope = await access.RequireWritableSourceAsync(command.SourceWorkAreaId, cancellationToken);
        if (scope.SeasonId != command.SeasonId)
        {
            throw DomainRuleException.Validation("PARISH_RETURN_SEASON_MISMATCH", "The work area belongs to another season.");
        }

        var materials = (await catalog.GetMaterialsAsync(
                command.Items.Select(line => line.MaterialId).Distinct().ToList(), cancellationToken))
            .ToDictionary(material => material.MaterialId);
        if (command.Items.FirstOrDefault(line => !materials.ContainsKey(line.MaterialId)) is { } unknown)
        {
            throw DomainRuleException.Validation("MATERIAL_UNKNOWN", $"Material {unknown.MaterialId} does not exist.");
        }

        var now = DateTimeOffset.UtcNow;
        var parishReturn = ParishReturn.Issue(
            scope.ParishId, scope.SeasonId, scope.WorkAreaId, command.Items, command.Note, currentUser.UserId, now);

        var snapshots = new List<ShortageTracker.Snapshot>();
        foreach (var item in parishReturn.Items)
        {
            snapshots.Add(await shortages.CaptureAsync(scope, item.MaterialId, cancellationToken));
        }

        await using (var lease = await stockLock.AcquireAsync(scope.WorkAreaId, cancellationToken))
        {
            await StockGuard.EnsureUnallocatedAsync(
                reader,
                scope,
                materials,
                parishReturn.Items.Select(item => (item.MaterialId, item.ReturnedQuantity)),
                cancellationToken);

            foreach (var item in parishReturn.Items)
            {
                inventory.Append(MaterialTransaction.Post(
                    scope.WorkAreaId,
                    item.MaterialId,
                    TransactionType.TransferOut,
                    item.ReturnedQuantity,
                    now,
                    currentUser.UserId,
                    command.Note,
                    TransactionReferenceType.ParishReturnItem,
                    item.ParishReturnItemId));
            }

            store.Add(parishReturn);
            await store.SaveChangesAsync(cancellationToken);
            await lease.CommitAsync(cancellationToken);
        }

        foreach (var snapshot in snapshots)
        {
            await shortages.PublishIfChangedAsync(snapshot, cancellationToken);
        }

        return ParishReturnDto.From(parishReturn, materials, scope.Name);
    }
}

/// <summary>
/// F-RES-23 <c>confirmParishReturnReceipt</c> (PARISH): the usable quantity enters the parish warehouse
/// (DISTRIBUTION_RETURN); damaged/lost units are recorded but never enter stock.
/// </summary>
public sealed class ConfirmParishReturnCommandHandler(
    ParishWarehouseAccess access,
    IParishInventoryStore inventory,
    IParishStockLock stockLock,
    IWorkAreaScopeStore scopes,
    IMaterialCatalogStore catalog,
    IParishReturnStore store,
    IIntegrationEventPublisher publisher,
    ICurrentUser currentUser)
{
    public Task<ParishReturnDto> HandleAsync(ConfirmParishReturnCommand command, CancellationToken cancellationToken = default) =>
        store.InTransactionAsync(() => HandleInTransactionAsync(command, cancellationToken), cancellationToken);

    private async Task<ParishReturnDto> HandleInTransactionAsync(
        ConfirmParishReturnCommand command,
        CancellationToken cancellationToken)
    {
        var parishReturn = await store.GetAsync(command.ParishReturnId, cancellationToken, communityId: null)
            ?? throw NotFound();
        var (_, parishId) = await access.RequireCloseoutSeasonAsync(parishReturn.SeasonId, cancellationToken);
        if (parishId != parishReturn.ParishId)
        {
            throw NotFound();
        }

        parishReturn.EnsureVersion(command.Version);
        var now = DateTimeOffset.UtcNow;
        parishReturn.ConfirmReceipt(command.Items, command.Note, currentUser.UserId, now);

        await using (var lease = await stockLock.AcquireAsync(parishReturn.ParishId, parishReturn.SeasonId, cancellationToken, communityId: null))
        {
            foreach (var item in parishReturn.Items.Where(item => item.ReceivedUsableQuantity is > 0))
            {
                inventory.Append(ParishMaterialTransaction.Post(
                    parishReturn.ParishId,
                    parishReturn.SeasonId,
                    item.MaterialId,
                    TransactionType.DistributionReturn,
                    item.ReceivedUsableQuantity!.Value,
                    now,
                    currentUser.UserId,
                    $"Vật tư trả về từ khu (phiếu {parishReturn.ParishReturnId.ToString()[..8]})",
                    TransactionReferenceType.ParishReturnItem,
                    item.ParishReturnItemId));
            }

            await store.SaveChangesAsync(cancellationToken);
            await lease.CommitAsync(cancellationToken);
        }

        var materials = (await catalog.GetMaterialsAsync(
                parishReturn.Items.Select(item => item.MaterialId).Distinct().ToList(), cancellationToken))
            .ToDictionary(material => material.MaterialId);
        foreach (var material in materials.Values)
        {
            var remaining = Math.Max(0, (await inventory.GetTotalsAsync(
                    parishReturn.ParishId, parishReturn.SeasonId, material.MaterialId, cancellationToken, communityId: null))
                .Sum(row => row.Quantity));
            await publisher.PublishAsync(
                ParishMaterialStockChanged.EventType,
                ParishMaterialStockChanged.Version,
                new ParishMaterialStockChanged(parishReturn.ParishId, parishReturn.SeasonId, material.MaterialId, remaining,
                    now, material.Code, material.Name, material.Unit),
                "parish_material",
                material.MaterialId,
                cancellationToken: cancellationToken);
        }

        var source = await scopes.GetAsync(parishReturn.SourceWorkAreaId, cancellationToken);

        // P2-8: MO đã gửi phiếu trả biết kho tổng đã nhận (hàng usable mới vào kho).
        await publisher.PublishAsync(
            ParishReturnDecided.EventType,
            ParishReturnDecided.Version,
            new ParishReturnDecided(parishReturn.ParishReturnId, parishReturn.ParishId, parishReturn.SeasonId,
                parishReturn.SourceWorkAreaId, parishReturn.IssuedByUserId, currentUser.UserId,
                ParishReturnDecided.Received, command.Note, now),
            "parish_return",
            parishReturn.ParishReturnId,
            cancellationToken: cancellationToken);

        return ParishReturnDto.From(parishReturn, materials, source?.Name);
    }

    internal static DomainRuleException NotFound() =>
        DomainRuleException.NotFound("PARISH_RETURN_NOT_FOUND", "The return does not exist.");
}

/// <summary>F-RES-23 <c>cancelParishReturn</c>: withdraws a return that was not received; the area stock comes back.</summary>
public sealed class CancelParishReturnCommandHandler(
    ParishReturnAccess sourceAccess,
    ParishWarehouseAccess parishAccess,
    IInventoryStore inventory,
    IWorkAreaStockLock stockLock,
    ShortageTracker shortages,
    IWorkAreaScopeStore scopes,
    IMaterialCatalogStore catalog,
    IParishReturnStore store,
    IIntegrationEventPublisher publisher,
    ICurrentUser currentUser)
{
    public Task<ParishReturnDto> HandleAsync(CancelParishReturnCommand command, CancellationToken cancellationToken = default) =>
        store.InTransactionAsync(() => HandleInTransactionAsync(command, cancellationToken), cancellationToken);

    private async Task<ParishReturnDto> HandleInTransactionAsync(
        CancelParishReturnCommand command,
        CancellationToken cancellationToken)
    {
        var parishReturn = await store.GetAsync(command.ParishReturnId, cancellationToken, communityId: null)
            ?? throw ConfirmParishReturnCommandHandler.NotFound();

        WorkAreaScope scope;
        if (currentUser.Role == GrottoWorksRoles.Parish)
        {
            var (_, parishId) = await parishAccess.RequireCloseoutSeasonAsync(parishReturn.SeasonId, cancellationToken);
            if (parishId != parishReturn.ParishId)
            {
                throw ConfirmParishReturnCommandHandler.NotFound();
            }

            scope = await scopes.GetAsync(parishReturn.SourceWorkAreaId, cancellationToken)
                ?? throw ConfirmParishReturnCommandHandler.NotFound();
        }
        else
        {
            scope = await sourceAccess.RequireWritableSourceAsync(parishReturn.SourceWorkAreaId, cancellationToken);
        }

        parishReturn.EnsureVersion(command.Version);
        var now = DateTimeOffset.UtcNow;
        parishReturn.Cancel(command.Reason, now);

        var snapshots = new List<ShortageTracker.Snapshot>();
        foreach (var item in parishReturn.Items)
        {
            snapshots.Add(await shortages.CaptureAsync(scope, item.MaterialId, cancellationToken));
        }

        await using (var lease = await stockLock.AcquireAsync(scope.WorkAreaId, cancellationToken))
        {
            foreach (var item in parishReturn.Items)
            {
                inventory.Append(MaterialTransaction.Post(
                    scope.WorkAreaId,
                    item.MaterialId,
                    TransactionType.TransferIn,
                    item.ReturnedQuantity,
                    now,
                    currentUser.UserId,
                    "Huỷ phiếu trả vật tư về kho tổng",
                    TransactionReferenceType.ParishReturnItem,
                    item.ParishReturnItemId));
            }

            await store.SaveChangesAsync(cancellationToken);
            await lease.CommitAsync(cancellationToken);
        }

        foreach (var snapshot in snapshots)
        {
            await shortages.PublishIfChangedAsync(snapshot, cancellationToken);
        }

        var materials = (await catalog.GetMaterialsAsync(
                parishReturn.Items.Select(item => item.MaterialId).Distinct().ToList(), cancellationToken))
            .ToDictionary(material => material.MaterialId);

        // P2-8: giáo xứ huỷ phiếu trả → MO của khu biết hàng quay lại khu (không vào kho tổng).
        await publisher.PublishAsync(
            ParishReturnDecided.EventType,
            ParishReturnDecided.Version,
            new ParishReturnDecided(parishReturn.ParishReturnId, parishReturn.ParishId, parishReturn.SeasonId,
                parishReturn.SourceWorkAreaId, parishReturn.IssuedByUserId, currentUser.UserId,
                ParishReturnDecided.Cancelled, parishReturn.CancelReason, now),
            "parish_return",
            parishReturn.ParishReturnId,
            cancellationToken: cancellationToken);

        return ParishReturnDto.From(parishReturn, materials, scope.Name);
    }
}

/// <summary>F-RES-23 <c>listParishReturns</c>: PARISH sees the parish; LEADER/MO see their work areas only.</summary>
public sealed class ListParishReturnsQueryHandler(
    ParishWarehouseAccess parishAccess,
    WorkAreaAccess workAreaAccess,
    IWorkAreaScopeStore scopes,
    IParishReturnStore store,
    IMaterialCatalogStore catalog,
    ICurrentUser currentUser)
{
    public async Task<PagedResult<ParishReturnDto>> HandleAsync(
        ParishReturnFilter filter,
        CancellationToken cancellationToken = default)
    {
        Guid parishId;
        IReadOnlyCollection<Guid>? workAreaIds = null;
        if (currentUser.Role is GrottoWorksRoles.Parish or GrottoWorksRoles.Admin)
        {
            parishId = parishAccess.RequireReadParish(filter.ParishId);
            if (filter.SeasonId is { } seasonId)
            {
                await parishAccess.RequireReadableSeasonAsync(seasonId, parishId, cancellationToken);
            }
        }
        else
        {
            parishId = workAreaAccess.RequireParish();
            var areas = (await scopes.ListByParishAsync(parishId, filter.SeasonId, cancellationToken))
                .Where(area => currentUser.Role == GrottoWorksRoles.MaterialOfficer
                    ? area.MaterialOfficerUserId == currentUser.UserId
                    : area.LeaderUserId == currentUser.UserId)
                .Select(area => area.WorkAreaId)
                .ToList();
            if (filter.WorkAreaId is { } requested)
            {
                areas = areas.Where(id => id == requested).ToList();
            }

            if (areas.Count == 0)
            {
                return new PagedResult<ParishReturnDto>([], 0);
            }

            workAreaIds = areas;
        }

        if (workAreaIds is null && filter.WorkAreaId is { } workAreaId)
        {
            workAreaIds = [workAreaId];
        }

        var page = await store.SearchAsync(
            new ParishReturnSearch(parishId, filter.SeasonId, workAreaIds, filter.Status, filter.Page, filter.Size, CommunityId: null),
            cancellationToken);
        var materials = (await catalog.GetMaterialsAsync(
                page.Items.SelectMany(parishReturn => parishReturn.Items).Select(item => item.MaterialId).Distinct().ToList(),
                cancellationToken))
            .ToDictionary(material => material.MaterialId);
        var names = (await scopes.ListByParishAsync(parishId, null, cancellationToken))
            .ToDictionary(scope => scope.WorkAreaId, scope => scope.Name);
        return new PagedResult<ParishReturnDto>(
            page.Items.Select(parishReturn => ParishReturnDto.From(
                parishReturn, materials, names.GetValueOrDefault(parishReturn.SourceWorkAreaId))).ToList(),
            page.TotalItems);
    }
}

/// <summary>F-RES-23 <c>getParishReturn</c>.</summary>
public sealed class GetParishReturnQueryHandler(
    IParishReturnStore store,
    IWorkAreaScopeStore scopes,
    IMaterialCatalogStore catalog,
    ICurrentUser currentUser)
{
    public async Task<ParishReturnDto> HandleAsync(Guid parishReturnId, CancellationToken cancellationToken = default)
    {
        var parishReturn = await store.GetAsync(parishReturnId, cancellationToken, communityId: null)
            ?? throw ConfirmParishReturnCommandHandler.NotFound();
        var source = await scopes.GetAsync(parishReturn.SourceWorkAreaId, cancellationToken);
        var visible = currentUser.Role switch
        {
            GrottoWorksRoles.Admin => true,
            GrottoWorksRoles.Parish => source?.ParishId == currentUser.ParishId,
            GrottoWorksRoles.MaterialOfficer => source?.MaterialOfficerUserId == currentUser.UserId,
            GrottoWorksRoles.Leader => source?.LeaderUserId == currentUser.UserId,
            _ => false
        };
        if (!visible)
        {
            throw ConfirmParishReturnCommandHandler.NotFound();
        }

        var materials = (await catalog.GetMaterialsAsync(
                parishReturn.Items.Select(item => item.MaterialId).Distinct().ToList(), cancellationToken))
            .ToDictionary(material => material.MaterialId);
        return ParishReturnDto.From(parishReturn, materials, source?.Name);
    }
}

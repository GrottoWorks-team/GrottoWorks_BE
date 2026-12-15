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

public sealed record CreateCommunityReturnCommand(
    Guid SeasonId,
    Guid SourceWorkAreaId,
    IReadOnlyList<ParishReturnLineInput> Items,
    string? Note);

public sealed record CommunityReturnFilter(
    int Page,
    int Size,
    Guid? SeasonId,
    Guid? WorkAreaId,
    ParishReturnStatus? Status,
    Guid? ParishId = null, Guid? CommunityId = null);

public sealed record ConfirmCommunityReturnCommand(
    Guid ParishReturnId,
    long? Version,
    IReadOnlyList<ParishReturnReceiptLineInput> Items,
    string? Note);

public sealed record CancelCommunityReturnCommand(Guid ParishReturnId, long? Version, string? Reason);

public sealed class CommunityReturnAccess(WorkAreaAccess areas, ICurrentUser currentUser)
{
    public async Task<WorkAreaScope> RequireWritableSourceAsync(Guid workAreaId, CancellationToken cancellationToken = default)
    {
        if (currentUser.Role == GrottoWorksRoles.MaterialOfficer)
        {
            return await areas.ForMaterialOfficerCloseoutAsync(workAreaId, cancellationToken);
        }

        throw DomainRuleException.Forbidden(
            "PARISH_RETURN_ACCESS_DENIED",
            "Only the assigned material officer can send a community return.");
    }
}

public sealed class CreateCommunityReturnCommandHandler(
    CommunityReturnAccess access,
    IInventoryStore inventory,
    IWorkAreaStockLock stockLock,
    InventoryReader reader,
    ShortageTracker shortages,
    IMaterialCatalogStore catalog,
    IParishReturnStore store,
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork)
{
    public Task<ParishReturnDto> HandleAsync(CreateCommunityReturnCommand command, CancellationToken cancellationToken = default) =>
        unitOfWork.ExecuteAsync(() => HandleInTransactionAsync(command, cancellationToken), cancellationToken);

    private async Task<ParishReturnDto> HandleInTransactionAsync(
        CreateCommunityReturnCommand command,
        CancellationToken cancellationToken)
    {
        var scope = await access.RequireWritableSourceAsync(command.SourceWorkAreaId, cancellationToken);
        if (scope.SeasonId != command.SeasonId)
        {
            throw DomainRuleException.Validation("PARISH_RETURN_SEASON_MISMATCH", "The work area belongs to another season.");
        }

        if (scope.CommunityId is null || scope.CommunityId != currentUser.CommunityId)
            throw DomainRuleException.Forbidden("COMMUNITY_SCOPE_REQUIRED", "The source work area must belong to your community.");

        var materials = (await catalog.GetMaterialsAsync(
                command.Items.Select(line => line.MaterialId).Distinct().ToList(), cancellationToken))
            .ToDictionary(material => material.MaterialId);
        if (command.Items.FirstOrDefault(line => !materials.ContainsKey(line.MaterialId)) is { } unknown)
        {
            throw DomainRuleException.Validation("MATERIAL_UNKNOWN", $"Material {unknown.MaterialId} does not exist.");
        }

        var now = DateTimeOffset.UtcNow;
        var parishReturn = ParishReturn.Issue(
            scope.ParishId, scope.SeasonId, scope.WorkAreaId, command.Items, command.Note, currentUser.UserId, now, scope.CommunityId ?? throw DomainRuleException.Validation("COMMUNITY_REQUIRED", "The source work area has no community."));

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

public sealed class ConfirmCommunityReturnCommandHandler(
    CommunityWarehouseAccess access,
    IParishInventoryStore inventory,
    IParishStockLock stockLock,
    IWorkAreaScopeStore scopes,
    IMaterialCatalogStore catalog,
    IParishReturnStore store,
    IIntegrationEventPublisher publisher,
    ICurrentUser currentUser)
{
    public Task<ParishReturnDto> HandleAsync(ConfirmCommunityReturnCommand command, CancellationToken cancellationToken = default) =>
        store.InTransactionAsync(() => HandleInTransactionAsync(command, cancellationToken), cancellationToken);

    private async Task<ParishReturnDto> HandleInTransactionAsync(
        ConfirmCommunityReturnCommand command,
        CancellationToken cancellationToken)
    {
        if (currentUser.Role != GrottoWorksRoles.Parish && currentUser.CommunityId is null)
            throw DomainRuleException.Forbidden("COMMUNITY_SCOPE_REQUIRED", "A community is required.");

        var parishReturn = await store.GetAsync(command.ParishReturnId, cancellationToken, currentUser.CommunityId)
            ?? throw NotFound();
        var (_, parishId) = await access.RequireCloseoutSeasonAsync(parishReturn.SeasonId, cancellationToken);
        if (parishId != parishReturn.ParishId)
        {
            throw NotFound();
        }

        parishReturn.EnsureVersion(command.Version);
        var now = DateTimeOffset.UtcNow;
        parishReturn.ConfirmReceipt(command.Items, command.Note, currentUser.UserId, now);

        await using (var lease = await stockLock.AcquireAsync(parishReturn.ParishId, parishReturn.SeasonId, cancellationToken, parishReturn.CommunityId))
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
                    item.ParishReturnItemId, parishReturn.CommunityId));
            }

            await store.SaveChangesAsync(cancellationToken);
            await lease.CommitAsync(cancellationToken);
        }

        var materials = (await catalog.GetMaterialsAsync(
                parishReturn.Items.Select(item => item.MaterialId).Distinct().ToList(), cancellationToken))
            .ToDictionary(material => material.MaterialId);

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

public sealed class CancelCommunityReturnCommandHandler(
    CommunityReturnAccess sourceAccess,
    CommunityWarehouseAccess parishAccess,
    IInventoryStore inventory,
    IWorkAreaStockLock stockLock,
    ShortageTracker shortages,
    IWorkAreaScopeStore scopes,
    IMaterialCatalogStore catalog,
    IParishReturnStore store,
    IIntegrationEventPublisher publisher,
    ICurrentUser currentUser)
{
    public Task<ParishReturnDto> HandleAsync(CancelCommunityReturnCommand command, CancellationToken cancellationToken = default) =>
        store.InTransactionAsync(() => HandleInTransactionAsync(command, cancellationToken), cancellationToken);

    private async Task<ParishReturnDto> HandleInTransactionAsync(
        CancelCommunityReturnCommand command,
        CancellationToken cancellationToken)
    {
        if (currentUser.Role != GrottoWorksRoles.Parish && currentUser.CommunityId is null)
            throw DomainRuleException.Forbidden("COMMUNITY_SCOPE_REQUIRED", "A community is required.");

        var parishReturn = await store.GetAsync(command.ParishReturnId, cancellationToken, currentUser.CommunityId)
            ?? throw ConfirmCommunityReturnCommandHandler.NotFound();

        WorkAreaScope scope;
        if (currentUser.Role == GrottoWorksRoles.Parish)
        {
            var (_, parishId) = await parishAccess.RequireCloseoutSeasonAsync(parishReturn.SeasonId, cancellationToken);
            if (parishId != parishReturn.ParishId)
            {
                throw ConfirmCommunityReturnCommandHandler.NotFound();
            }

            scope = await scopes.GetAsync(parishReturn.SourceWorkAreaId, cancellationToken)
                ?? throw ConfirmCommunityReturnCommandHandler.NotFound();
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

public sealed class ListCommunityReturnsQueryHandler(
    CommunityWarehouseAccess parishAccess,
    WorkAreaAccess workAreaAccess,
    IWorkAreaScopeStore scopes,
    IParishReturnStore store,
    IMaterialCatalogStore catalog,
    ICurrentUser currentUser)
{
    public async Task<PagedResult<ParishReturnDto>> HandleAsync(
        CommunityReturnFilter filter,
        CancellationToken cancellationToken = default)
    {
        if (currentUser.Role != GrottoWorksRoles.Parish && currentUser.CommunityId is null)
            throw DomainRuleException.Forbidden("COMMUNITY_SCOPE_REQUIRED", "A community is required.");

        Guid parishId;
        IReadOnlyCollection<Guid>? workAreaIds = null;
        if (currentUser.Role is GrottoWorksRoles.Parish or GrottoWorksRoles.Community)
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
            new ParishReturnSearch(parishId, filter.SeasonId, workAreaIds, filter.Status, filter.Page, filter.Size, currentUser.Role == GrottoWorksRoles.Parish ? await parishAccess.RequireReadCommunityAsync(filter.CommunityId, cancellationToken) : currentUser.CommunityId),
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

public sealed class GetCommunityReturnQueryHandler(
    CommunityWarehouseAccess communityAccess,
    IParishReturnStore store,
    IWorkAreaScopeStore scopes,
    IMaterialCatalogStore catalog,
    ICurrentUser currentUser)
{
    public async Task<ParishReturnDto> HandleAsync(Guid parishReturnId, CancellationToken cancellationToken = default, Guid? communityId = null)
    {
        if (currentUser.Role != GrottoWorksRoles.Parish && currentUser.CommunityId is null)
            throw DomainRuleException.Forbidden("COMMUNITY_SCOPE_REQUIRED", "A community is required.");

        var parishReturn = await store.GetAsync(parishReturnId, cancellationToken, currentUser.Role == GrottoWorksRoles.Parish ? await communityAccess.RequireReadCommunityAsync(communityId, cancellationToken) : currentUser.CommunityId)
            ?? throw ConfirmCommunityReturnCommandHandler.NotFound();
        var source = await scopes.GetAsync(parishReturn.SourceWorkAreaId, cancellationToken);
        var visible = currentUser.Role switch
        {
            GrottoWorksRoles.Community => parishReturn.ParishId == currentUser.ParishId && parishReturn.CommunityId == currentUser.CommunityId,
            GrottoWorksRoles.Parish => source?.ParishId == currentUser.ParishId,
            GrottoWorksRoles.MaterialOfficer => source?.MaterialOfficerUserId == currentUser.UserId,
            GrottoWorksRoles.Leader => source?.LeaderUserId == currentUser.UserId,
            _ => false
        };
        if (!visible)
        {
            throw ConfirmCommunityReturnCommandHandler.NotFound();
        }

        var materials = (await catalog.GetMaterialsAsync(
                parishReturn.Items.Select(item => item.MaterialId).Distinct().ToList(), cancellationToken))
            .ToDictionary(material => material.MaterialId);
        return ParishReturnDto.From(parishReturn, materials, source?.Name);
    }
}

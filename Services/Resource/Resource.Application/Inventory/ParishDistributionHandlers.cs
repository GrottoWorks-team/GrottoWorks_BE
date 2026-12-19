using BuildingBlocks.Security;
using Resource.Application.Abstractions;
using Resource.Application.Catalog;
using Resource.Application.Purchases;
using Resource.Application.Requirements;
using Resource.Application.Scope;
using Resource.Application.Shortages;
using Resource.Contracts.Events;
using Resource.Domain;
using Resource.Domain.Catalog;
using Resource.Domain.Inventory;
using Resource.Domain.Purchases;
using Resource.Domain.Scope;

namespace Resource.Application.Inventory;

public sealed record CreateParishDistributionCommand(
    Guid SeasonId,
    Guid TargetWorkAreaId,
    IReadOnlyList<DistributionLineInput> Items,
    string? Note,
    ParishDistributionKind Kind = ParishDistributionKind.Initial,
    Guid? PurchaseRequestId = null);

public sealed record ParishDistributionFilter(
    int Page,
    int Size,
    Guid? SeasonId,
    Guid? WorkAreaId,
    ParishDistributionStatus? Status,
    Guid? ParishId = null);

public sealed record ConfirmParishDistributionCommand(
    Guid DistributionId,
    long? Version,
    IReadOnlyList<DistributionReceiptLineInput> Items,
    string? Note);

public sealed record CancelParishDistributionCommand(Guid DistributionId, long? Version, string? Reason);

/// <summary>
/// Issues a distribution (manual or the automatic hand-down of a purchase): validates the parish balance under the
/// parish stock lock, posts <c>DISTRIBUTION_OUT</c> per line and saves the aggregate. The caller may already own a
/// transaction (purchase confirmation); the lock then joins it.
/// </summary>
public sealed class ParishDistributionIssuer(
    IParishInventoryStore inventory,
    IParishDistributionStore distributions,
    IParishStockLock stockLock,
    IMaterialCatalogStore catalog,
    IWorkAreaScopeStore scopes,
    IIntegrationEventPublisher publisher,
    ICurrentUser currentUser)
{
    public async Task<ParishDistribution> IssueAsync(
        Guid parishId,
        Guid seasonId,
        Guid targetWorkAreaId,
        IReadOnlyCollection<DistributionLineInput> lines,
        ParishDistributionOrigin origin,
        string? note,
        ParishDistributionKind kind = ParishDistributionKind.Supplement,
        Guid? purchaseRequestId = null,
        CancellationToken cancellationToken = default)
    {
        var targetScope = await scopes.GetAsync(targetWorkAreaId, cancellationToken);
        if (targetScope?.CommunityId is not null)
        {
            throw DomainRuleException.Forbidden(
                "PARISH_WAREHOUSE_AREA_REQUIRED",
                "Parish stock cannot be issued to a community work area.");
        }

        var materials = (await catalog.GetMaterialsAsync(lines.Select(line => line.MaterialId).Distinct().ToList(), cancellationToken))
            .ToDictionary(material => material.MaterialId);
        if (lines.FirstOrDefault(line => !materials.ContainsKey(line.MaterialId)) is { } unknown)
        {
            throw DomainRuleException.Validation("MATERIAL_UNKNOWN", $"Material {unknown.MaterialId} does not exist.");
        }

        if (materials.Values.FirstOrDefault(material => material.Status != CatalogStatus.Active) is { } inactive)
        {
            throw DomainRuleException.Validation("MATERIAL_INACTIVE", $"Material {inactive.Code} is inactive.");
        }

        var now = DateTimeOffset.UtcNow;
        var distribution = ParishDistribution.Issue(
            parishId, seasonId, targetWorkAreaId, lines, origin, kind, purchaseRequestId, note, currentUser.UserId, now);

        await using (var lease = await stockLock.AcquireAsync(parishId, seasonId, cancellationToken, communityId: null))
        {
            var balances = (await inventory.GetTotalsAsync(parishId, seasonId, null, cancellationToken, communityId: null))
                .ToDictionary(row => row.MaterialId, row => row.Quantity);
            foreach (var item in distribution.Items)
            {
                var available = balances.GetValueOrDefault(item.MaterialId);
                if (item.IssuedQuantity > available)
                {
                    var material = materials[item.MaterialId];
                    throw new DomainRuleException(
                        "PARISH_STOCK_INSUFFICIENT",
                        $"Only {available} {material.Unit} of {material.Code} is available in the parish warehouse; {item.IssuedQuantity} was requested.");
                }

                inventory.Append(ParishMaterialTransaction.Post(
                    parishId, seasonId, item.MaterialId, TransactionType.DistributionOut, item.IssuedQuantity, now,
                    currentUser.UserId, note, TransactionReferenceType.ParishDistributionItem, item.ParishDistributionItemId));
            }

            distributions.Add(distribution);
            await distributions.SaveChangesAsync(cancellationToken);
            await lease.CommitAsync(cancellationToken);
        }

        var target = await scopes.GetAsync(targetWorkAreaId, cancellationToken);
        await publisher.PublishAsync(
            ParishDistributionIssued.EventType,
            ParishDistributionIssued.Version,
            new ParishDistributionIssued(distribution.ParishDistributionId, parishId, seasonId, targetWorkAreaId,
                target?.MaterialOfficerUserId, distribution.Items.Count, currentUser.UserId, now),
            "parish_distribution",
            distribution.ParishDistributionId,
            cancellationToken: cancellationToken);

        foreach (var material in materials.Values)
        {
            var remaining = Math.Max(0, (await inventory.GetTotalsAsync(parishId, seasonId, material.MaterialId, cancellationToken, communityId: null))
                .Sum(row => row.Quantity));
            await publisher.PublishAsync(
                ParishMaterialStockChanged.EventType,
                ParishMaterialStockChanged.Version,
                new ParishMaterialStockChanged(parishId, seasonId, material.MaterialId, remaining, now,
                    material.Code, material.Name, material.Unit),
                "parish_material",
                material.MaterialId,
                cancellationToken: cancellationToken);
        }

        return distribution;
    }
}

/// <summary>F-RES-21 <c>createParishDistribution</c> (PARISH): hands warehouse stock down to one work area.</summary>
public sealed class CreateParishDistributionCommandHandler(
    ParishWarehouseAccess access,
    ParishDistributionLimits limits,
    ParishDistributionIssuer issuer,
    ParishDistributionProjector projector)
{
    public async Task<ParishDistributionDto> HandleAsync(
        CreateParishDistributionCommand command,
        CancellationToken cancellationToken = default)
    {
        var (_, parishId) = await access.RequireWritableSeasonAsync(command.SeasonId, cancellationToken);
        _ = await access.RequireTargetAreaAsync(command.TargetWorkAreaId, parishId, command.SeasonId, cancellationToken);

        await limits.EnsureLinesAllowedAsync(
            command.SeasonId, command.TargetWorkAreaId, command.Kind, command.PurchaseRequestId, command.Items, cancellationToken);

        var distribution = await issuer.IssueAsync(
            parishId, command.SeasonId, command.TargetWorkAreaId, command.Items, ParishDistributionOrigin.Manual, command.Note,
            command.Kind, command.PurchaseRequestId, cancellationToken);
        return (await projector.ToDtosAsync([distribution], cancellationToken))[0];
    }
}

/// <summary>
/// 26/11/2026 — a parish hand-down must be justified. An <see cref="ParishDistributionKind.Initial"/> issue is the first
/// one of the work area/season and every line stays within the material estimate (the "ước lượng ban đầu" the parish
/// entered when the work area was created); a <see cref="ParishDistributionKind.Supplement"/> issue answers one approved
/// request of the same work area and never exceeds its remaining balance.
/// </summary>
public sealed class ParishDistributionLimits(
    IMaterialRequirementStore requirements,
    IPurchaseRequestStore requests,
    IParishDistributionStore distributions)
{
    public async Task EnsureLinesAllowedAsync(
        Guid seasonId,
        Guid targetWorkAreaId,
        ParishDistributionKind kind,
        Guid? purchaseRequestId,
        IReadOnlyCollection<DistributionLineInput> lines,
        CancellationToken cancellationToken = default)
    {
        if (kind == ParishDistributionKind.Supplement)
        {
            await EnsureSupplementAsync(seasonId, targetWorkAreaId, purchaseRequestId, lines, cancellationToken);
            return;
        }

        await EnsureInitialAsync(seasonId, targetWorkAreaId, lines, cancellationToken);
    }

    private async Task EnsureInitialAsync(
        Guid seasonId,
        Guid targetWorkAreaId,
        IReadOnlyCollection<DistributionLineInput> lines,
        CancellationToken cancellationToken)
    {
        if (await distributions.ExistsAsync(targetWorkAreaId, seasonId, ParishDistributionKind.Initial, cancellationToken, communityId: null))
        {
            throw DomainRuleException.Validation(
                "PARISH_DISTRIBUTION_INITIAL_ALREADY_ISSUED",
                "The initial hand-down of this work area is already issued; use a supplement distribution backed by an approved request.");
        }

        var estimate = (await requirements.ListByWorkAreaAsync(targetWorkAreaId, cancellationToken))
            .Where(requirement => requirement.Status == RequirementStatus.Active)
            .ToDictionary(requirement => requirement.MaterialId, requirement => requirement.RequiredQuantity);
        var issued = (await distributions.GetIssuedQuantitiesAsync(
                targetWorkAreaId, seasonId, ParishDistributionKind.Initial, null, cancellationToken, communityId: null))
            .ToDictionary(row => row.MaterialId, row => row.Quantity);

        foreach (var line in lines)
        {
            if (!estimate.TryGetValue(line.MaterialId, out var required))
            {
                throw DomainRuleException.Validation(
                    "PARISH_DISTRIBUTION_WITHOUT_ESTIMATE",
                    $"Material {line.MaterialId} is not part of the work-area estimate; add it to the estimate or issue it as a supplement.");
            }

            var remaining = required - issued.GetValueOrDefault(line.MaterialId);
            if (line.Quantity > remaining)
            {
                throw DomainRuleException.Validation(
                    "PARISH_DISTRIBUTION_EXCEEDS_ESTIMATE",
                    $"Material {line.MaterialId} is estimated at {required}; only {Math.Max(0, remaining)} is left. Issue the rest as a supplement backed by a request.");
            }
        }
    }

    private async Task EnsureSupplementAsync(
        Guid seasonId,
        Guid targetWorkAreaId,
        Guid? purchaseRequestId,
        IReadOnlyCollection<DistributionLineInput> lines,
        CancellationToken cancellationToken)
    {
        if (purchaseRequestId is null)
        {
            throw DomainRuleException.Validation(
                "PARISH_DISTRIBUTION_REQUEST_REQUIRED",
                "A supplement distribution must name the approved request it answers.");
        }

        var request = await requests.GetAsync(purchaseRequestId.Value, cancellationToken);
        if (request is null || request.WorkAreaId != targetWorkAreaId)
        {
            throw DomainRuleException.Validation(
                "PARISH_DISTRIBUTION_REQUEST_NOT_FOUND",
                "The request does not exist in this work area.");
        }

        if (request.Status is not (PurchaseRequestStatus.Approved or PurchaseRequestStatus.BuyerAssigned
            or PurchaseRequestStatus.Purchased or PurchaseRequestStatus.PartiallyReceived))
        {
            throw DomainRuleException.Validation(
                "PARISH_DISTRIBUTION_REQUEST_NOT_APPROVED",
                "Only an approved, not yet completed request can be fulfilled by a supplement distribution.");
        }

        var requested = request.Items.ToDictionary(item => item.MaterialId, item => item.RequestedQuantity);
        var issued = (await distributions.GetIssuedQuantitiesAsync(
                targetWorkAreaId, seasonId, ParishDistributionKind.Supplement, purchaseRequestId, cancellationToken, communityId: null))
            .ToDictionary(row => row.MaterialId, row => row.Quantity);

        foreach (var line in lines)
        {
            if (!requested.TryGetValue(line.MaterialId, out var quantity))
            {
                throw DomainRuleException.Validation(
                    "PARISH_DISTRIBUTION_REQUEST_ITEM_UNKNOWN",
                    $"Material {line.MaterialId} is not part of the request being fulfilled.");
            }

            var remaining = quantity - issued.GetValueOrDefault(line.MaterialId);
            if (line.Quantity > remaining)
            {
                throw DomainRuleException.Validation(
                    "PARISH_DISTRIBUTION_EXCEEDS_REQUEST",
                    $"Material {line.MaterialId} requests {quantity}; only {Math.Max(0, remaining)} is still outstanding.");
            }
        }
    }
}

/// <summary>F-RES-21 <c>listParishDistributions</c>: PARISH sees the parish; LEADER/MO see their work areas only.</summary>
public sealed class ListParishDistributionsQueryHandler(
    ParishWarehouseAccess parishAccess,
    WorkAreaAccess workAreaAccess,
    IWorkAreaScopeStore scopes,
    IParishDistributionStore store,
    ParishDistributionProjector projector,
    ICurrentUser currentUser)
{
    public async Task<PagedResult<ParishDistributionDto>> HandleAsync(
        ParishDistributionFilter filter,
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
                return new PagedResult<ParishDistributionDto>([], 0);
            }

            workAreaIds = areas;
        }

        if (workAreaIds is null && filter.WorkAreaId is { } workAreaId)
        {
            workAreaIds = [workAreaId];
        }

        var page = await store.SearchAsync(
            new ParishDistributionSearch(parishId, filter.SeasonId, workAreaIds, filter.Status, filter.Page, filter.Size, CommunityId: null),
            cancellationToken);
        return new PagedResult<ParishDistributionDto>(await projector.ToDtosAsync(page.Items, cancellationToken), page.TotalItems);
    }
}

/// <summary>F-RES-21 <c>getParishDistribution</c>.</summary>
public sealed class GetParishDistributionQueryHandler(
    IParishDistributionStore store,
    IWorkAreaScopeStore scopes,
    ParishDistributionProjector projector,
    ICurrentUser currentUser)
{
    public async Task<ParishDistributionDto> HandleAsync(Guid distributionId, CancellationToken cancellationToken = default)
    {
        var distribution = await store.GetAsync(distributionId, cancellationToken, communityId: null) ?? throw NotFound();
        var target = await scopes.GetAsync(distribution.TargetWorkAreaId, cancellationToken);
        var visible = currentUser.Role switch
        {
            GrottoWorksRoles.Admin => true,
            GrottoWorksRoles.Parish => target?.ParishId == currentUser.ParishId,
            GrottoWorksRoles.MaterialOfficer => target?.MaterialOfficerUserId == currentUser.UserId,
            GrottoWorksRoles.Leader => target?.LeaderUserId == currentUser.UserId,
            _ => false
        };
        if (!visible)
        {
            throw NotFound();
        }

        return (await projector.ToDtosAsync([distribution], cancellationToken))[0];
    }

    internal static DomainRuleException NotFound() =>
        DomainRuleException.NotFound("PARISH_DISTRIBUTION_NOT_FOUND", "The distribution does not exist.");
}

/// <summary>
/// F-RES-21 <c>confirmParishDistributionReceipt</c> (MO of the target work area): usable + unusable ≤ issued; only the
/// usable part becomes TRANSFER_IN in the work-area ledger (BR-64 pattern).
/// </summary>
public sealed class ConfirmParishDistributionCommandHandler(
    WorkAreaAccess access,
    IParishDistributionStore store,
    IPurchaseRequestStore requests,
    IInventoryStore inventory,
    ShortageTracker shortages,
    ParishDistributionProjector projector,
    IIntegrationEventPublisher publisher,
    ICurrentUser currentUser)
{
    public Task<ParishDistributionDto> HandleAsync(
        ConfirmParishDistributionCommand command,
        CancellationToken cancellationToken = default) =>
        store.InTransactionAsync(() => ConfirmInTransactionAsync(command, cancellationToken), cancellationToken);

    private async Task<ParishDistributionDto> ConfirmInTransactionAsync(
        ConfirmParishDistributionCommand command,
        CancellationToken cancellationToken)
    {
        var distribution = await store.GetAsync(command.DistributionId, cancellationToken, communityId: null)
            ?? throw GetParishDistributionQueryHandler.NotFound();

        WorkAreaScope target;
        try
        {
            target = await access.ForMaterialOfficerCloseoutAsync(distribution.TargetWorkAreaId, cancellationToken);
        }
        catch (DomainRuleException exception) when (exception.Kind is DomainErrorKind.NotFound or DomainErrorKind.Forbidden)
        {
            throw GetParishDistributionQueryHandler.NotFound();
        }

        if (target.CommunityId is not null)
        {
            throw DomainRuleException.Forbidden(
                "PARISH_WAREHOUSE_AREA_REQUIRED",
                "Parish stock cannot be received by a community work area.");
        }

        distribution.EnsureVersion(command.Version);
        var now = DateTimeOffset.UtcNow;
        distribution.ConfirmReceipt(command.Items, command.Note, currentUser.UserId, now);

        var before = new List<ShortageTracker.Snapshot>();
        foreach (var item in distribution.Items.Where(item => item.ReceivedUsableQuantity is { } usable && usable > 0))
        {
            before.Add(await shortages.CaptureAsync(target, item.MaterialId, cancellationToken));
            inventory.Append(MaterialTransaction.Post(
                target.WorkAreaId, item.MaterialId, TransactionType.TransferIn, item.ReceivedUsableQuantity!.Value, now,
                currentUser.UserId, null, TransactionReferenceType.ParishDistributionItem, item.ParishDistributionItemId));
        }

        await store.SaveChangesAsync(cancellationToken);

        // 26/11/2026: a supplement answers one approved request — the receipt is what closes it (BR-26: no stock claims).
        await AdvanceRequestAsync(distribution.PurchaseRequestId, currentUser.UserId, now, cancellationToken);

        foreach (var snapshot in before)
        {
            await shortages.PublishIfChangedAsync(snapshot, cancellationToken);
        }

        await publisher.PublishAsync(
            ParishDistributionReceived.EventType,
            ParishDistributionReceived.Version,
            new ParishDistributionReceived(distribution.ParishDistributionId, distribution.ParishId, distribution.SeasonId,
                distribution.TargetWorkAreaId, currentUser.UserId, distribution.IssuedByUserId,
                distribution.Items.Sum(item => item.ReceivedUsableQuantity ?? 0),
                distribution.Items.Sum(item => item.ReceivedUnusableQuantity ?? 0), now),
            "parish_distribution",
            distribution.ParishDistributionId,
            cancellationToken: cancellationToken);

        return (await projector.ToDtosAsync([distribution], cancellationToken))[0];
    }

    private async Task AdvanceRequestAsync(
        Guid? purchaseRequestId,
        Guid officerUserId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (purchaseRequestId is not { } requestId)
        {
            return;
        }

        var request = await requests.GetAsync(requestId, cancellationToken);
        if (request is null || request.Status is not (PurchaseRequestStatus.Approved or PurchaseRequestStatus.BuyerAssigned
            or PurchaseRequestStatus.Purchased or PurchaseRequestStatus.PartiallyReceived))
        {
            return;
        }

        var usable = (await store.GetReceivedUsableQuantitiesAsync(requestId, cancellationToken, communityId: null))
            .ToDictionary(row => row.MaterialId, row => row.Quantity);
        request.MarkDelivered(
            request.Items.ToDictionary(item => item.PurchaseRequestItemId, item => usable.GetValueOrDefault(item.MaterialId)),
            officerUserId,
            now);
        await requests.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>F-RES-21 <c>cancelParishDistribution</c> (PARISH): withdraws an in-transit shipment and restores stock.</summary>
public sealed class CancelParishDistributionCommandHandler(
    ParishWarehouseAccess access,
    IParishDistributionStore store,
    IParishInventoryStore inventory,
    IMaterialCatalogStore catalog,
    ParishDistributionProjector projector,
    IIntegrationEventPublisher publisher,
    ICurrentUser currentUser)
{
    public Task<ParishDistributionDto> HandleAsync(
        CancelParishDistributionCommand command,
        CancellationToken cancellationToken = default) =>
        store.InTransactionAsync(() => CancelInTransactionAsync(command, cancellationToken), cancellationToken);

    private async Task<ParishDistributionDto> CancelInTransactionAsync(
        CancelParishDistributionCommand command,
        CancellationToken cancellationToken)
    {
        var distribution = await store.GetAsync(command.DistributionId, cancellationToken, communityId: null)
            ?? throw GetParishDistributionQueryHandler.NotFound();
        var parishId = access.RequireWriteParish();
        if (distribution.ParishId != parishId)
        {
            throw GetParishDistributionQueryHandler.NotFound();
        }

        distribution.EnsureVersion(command.Version);
        var now = DateTimeOffset.UtcNow;
        distribution.Cancel(command.Reason, now);

        var materials = (await catalog.GetMaterialsAsync(distribution.Items.Select(item => item.MaterialId).Distinct().ToList(),
            cancellationToken)).ToDictionary(material => material.MaterialId);
        foreach (var item in distribution.Items)
        {
            inventory.Append(ParishMaterialTransaction.Post(
                distribution.ParishId, distribution.SeasonId, item.MaterialId, TransactionType.DistributionReturn,
                item.IssuedQuantity, now, currentUser.UserId, distribution.CancelReason,
                TransactionReferenceType.ParishDistributionItem, item.ParishDistributionItemId));
        }

        await store.SaveChangesAsync(cancellationToken);
        foreach (var material in materials.Values)
        {
            var available = Math.Max(0, (await inventory.GetTotalsAsync(distribution.ParishId, distribution.SeasonId,
                material.MaterialId, cancellationToken, communityId: null)).Sum(row => row.Quantity));
            await publisher.PublishAsync(
                ParishMaterialStockChanged.EventType,
                ParishMaterialStockChanged.Version,
                new ParishMaterialStockChanged(distribution.ParishId, distribution.SeasonId, material.MaterialId, available, now,
                    material.Code, material.Name, material.Unit),
                "parish_material",
                material.MaterialId,
                cancellationToken: cancellationToken);
        }

        return (await projector.ToDtosAsync([distribution], cancellationToken))[0];
    }
}

/// <summary>Builds <see cref="ParishDistributionDto"/>s with work-area and material labels in two batched reads.</summary>
public sealed class ParishDistributionProjector(
    IWorkAreaScopeStore scopes,
    IMaterialCatalogStore catalog)
{
    public async Task<IReadOnlyList<ParishDistributionDto>> ToDtosAsync(
        IReadOnlyCollection<ParishDistribution> distributions,
        CancellationToken cancellationToken)
    {
        if (distributions.Count == 0)
        {
            return [];
        }

        var materials = (await catalog.GetMaterialsAsync(
                distributions.SelectMany(distribution => distribution.Items).Select(item => item.MaterialId).Distinct().ToList(),
                cancellationToken))
            .ToDictionary(material => material.MaterialId);
        var names = (await scopes.ListByIdsAsync(distributions.Select(distribution => distribution.TargetWorkAreaId).Distinct().ToList(),
                cancellationToken))
            .ToDictionary(scope => scope.WorkAreaId, scope => scope.Name);

        return distributions
            .Select(distribution => From(distribution, names.GetValueOrDefault(distribution.TargetWorkAreaId, string.Empty), materials))
            .ToList();
    }

    internal static ParishDistributionDto From(
        ParishDistribution distribution,
        string targetName,
        IReadOnlyDictionary<Guid, Material> materials) =>
        new(distribution.ParishDistributionId, distribution.ParishId, distribution.SeasonId, distribution.TargetWorkAreaId,
            targetName, distribution.Status, distribution.Origin, distribution.Kind, distribution.PurchaseRequestId,
            distribution.IssuedByUserId, distribution.IssuedAt,
            distribution.ReceivedConfirmedByUserId, distribution.ReceivedConfirmedAt, distribution.Note, distribution.CancelReason,
            distribution.Items
                .Select(item =>
                {
                    var material = materials.GetValueOrDefault(item.MaterialId);
                    return new ParishDistributionItemDto(item.ParishDistributionItemId, item.MaterialId,
                        material?.Code ?? string.Empty, material?.Name ?? item.MaterialId.ToString(), material?.Unit ?? string.Empty,
                        item.IssuedQuantity, item.ReceivedUsableQuantity, item.ReceivedUnusableQuantity);
                })
                .OrderBy(item => item.MaterialName, StringComparer.CurrentCulture)
                .ToList(),
            distribution.Version, distribution.CommunityId);
}

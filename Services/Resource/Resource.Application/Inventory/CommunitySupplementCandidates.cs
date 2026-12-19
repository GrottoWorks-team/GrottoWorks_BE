using Resource.Application.Catalog;
using Resource.Application.Purchases;
using Resource.Application.Scope;
using Resource.Domain;
using Resource.Domain.Inventory;
using Resource.Domain.Purchases;

namespace Resource.Application.Inventory;

public sealed record CommunitySupplementCandidateItem(Guid MaterialId, string MaterialName, string Unit,
    decimal RequestedQuantity, decimal RemainingQuantity);
public sealed record CommunitySupplementCandidateDto(Guid Id, PurchaseRequestStatus Status, string? Reason,
    DateTimeOffset CreatedAt, IReadOnlyList<CommunitySupplementCandidateItem> Items);

/// <summary>Only the material quantities needed to fulfill an approved request; no prices or financial records.</summary>
public sealed class ListCommunitySupplementCandidatesHandler(CommunityWarehouseAccess access,
    IWorkAreaScopeStore scopes, IPurchaseRequestStore requests, IParishDistributionStore distributions,
    IMaterialCatalogStore catalog)
{
    public async Task<IReadOnlyList<CommunitySupplementCandidateDto>> HandleAsync(Guid workAreaId, CancellationToken ct = default)
    {
        var parishId = access.RequireWriteParish();
        var area = await scopes.GetAsync(workAreaId, ct)
            ?? throw DomainRuleException.NotFound("WORK_AREA_NOT_FOUND", "The work area does not exist.");
        await access.RequireTargetAreaAsync(workAreaId, parishId, area.SeasonId, ct);
        await access.RequireWritableSeasonAsync(area.SeasonId, ct);
        var result = new List<CommunitySupplementCandidateDto>();
        for (var page = 1; ; page++)
        {
            var found = await requests.SearchAsync(new([workAreaId], null, page, 100, true), ct);
            foreach (var request in found.Items.Where(r => r.Status is PurchaseRequestStatus.Approved or
                PurchaseRequestStatus.BuyerAssigned or PurchaseRequestStatus.Purchased or PurchaseRequestStatus.PartiallyReceived))
            {
                var issued = (await distributions.GetIssuedQuantitiesAsync(workAreaId, area.SeasonId,
                    ParishDistributionKind.Supplement, request.PurchaseRequestId, ct, access.CommunityId))
                    .ToDictionary(row => row.MaterialId, row => row.Quantity);
                var materials = (await catalog.GetMaterialsAsync(request.Items.Select(i => i.MaterialId).ToList(), ct))
                    .ToDictionary(m => m.MaterialId);
                var items = request.Items.Where(i => i.RequestedQuantity > issued.GetValueOrDefault(i.MaterialId))
                    .Select(i => new CommunitySupplementCandidateItem(i.MaterialId, materials[i.MaterialId].Name,
                        materials[i.MaterialId].Unit, i.RequestedQuantity, i.RequestedQuantity - issued.GetValueOrDefault(i.MaterialId))).ToList();
                if (items.Count > 0) result.Add(new(request.PurchaseRequestId, request.Status, request.RequestReason, request.CreatedAt, items));
            }
            if (page * 100 >= found.TotalItems) break;
        }
        return result;
    }
}

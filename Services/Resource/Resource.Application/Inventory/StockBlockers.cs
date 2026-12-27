using BuildingBlocks.Security;
using Resource.Application.Catalog;
using Resource.Application.Scope;
using Resource.Domain;
using Resource.Domain.Inventory;
using Resource.Domain.Scope;

namespace Resource.Application.Inventory;

/// <summary>One material of a work area and what still holds it.</summary>
public sealed record StockBlockerTaskDto(Guid TaskId, string? TaskName, decimal AllocatedQuantity);

public sealed record StockBlockerDto(
    Guid MaterialId,
    string Code,
    string Name,
    string Unit,
    decimal Required,
    decimal ConfirmedAvailable,
    decimal Allocated,
    decimal Unallocated,
    IReadOnlyList<StockBlockerTaskDto> Tasks);

/// <summary>
/// P2-5 (01/12/2026): “còn vướng gì” before returning material or approving a stocktake. Returning stock out of a work
/// area is refused while the material is still allocated to tasks (BR-33), but the officer only saw a generic 409 and had
/// to hunt for the tasks. This reports, per material, how much is free and which tasks still hold the rest.
/// </summary>
public sealed class StockBlockersQueryHandler(
    WorkAreaAccess access,
    InventoryReader reader,
    IAllocationStore allocations,
    IMaterialCatalogStore catalog,
    ICurrentUser currentUser)
{
    public async Task<IReadOnlyList<StockBlockerDto>> HandleAsync(Guid workAreaId, CancellationToken cancellationToken = default)
    {
        if (currentUser.Role is not (GrottoWorksRoles.MaterialOfficer or GrottoWorksRoles.Leader or GrottoWorksRoles.Parish))
        {
            throw DomainRuleException.Forbidden("STOCK_BLOCKERS_DENIED", "Your role cannot read the work area's stock.");
        }

        var scope = await access.ForManagementReadAsync(workAreaId, cancellationToken);
        var balances = await reader.ReadAsync([scope], null, cancellationToken);
        var allocated = balances.Where(row => row.Allocated > 0).ToList();
        if (allocated.Count == 0)
        {
            return [];
        }

        var page = await allocations.SearchAsync(
            new AllocationSearch([workAreaId], null, null, 1, 100), cancellationToken);
        var holders = page.Items
            .SelectMany(allocation => allocation.Items.Select(item => new
            {
                allocation.TaskId,
                item.MaterialId,
                item.AllocatedQuantity
            }))
            .Where(row => row.TaskId is not null)
            .GroupBy(row => (TaskId: row.TaskId!.Value, row.MaterialId))
            .ToDictionary(group => group.Key, group => group.Sum(row => row.AllocatedQuantity));

        var materials = (await catalog.GetMaterialsAsync(
                allocated.Select(row => row.MaterialId).Distinct().ToList(), cancellationToken))
            .ToDictionary(material => material.MaterialId);

        return allocated
            .Where(row => materials.ContainsKey(row.MaterialId))
            .Select(row =>
            {
                var material = materials[row.MaterialId];
                var tasks = holders
                    .Where(pair => pair.Key.MaterialId == row.MaterialId)
                    .Select(pair => new StockBlockerTaskDto(pair.Key.TaskId, null, pair.Value))
                    .OrderByDescending(task => task.AllocatedQuantity)
                    .ToList();
                return new StockBlockerDto(material.MaterialId, material.Code, material.Name, material.Unit, row.Required,
                    row.ConfirmedAvailable, row.Allocated, row.Unallocated, tasks);
            })
            .OrderByDescending(row => row.Allocated)
            .ThenBy(row => row.Code, StringComparer.Ordinal)
            .ToList();
    }
}

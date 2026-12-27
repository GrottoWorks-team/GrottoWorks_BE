using BuildingBlocks.Security;
using Resource.Application;
using Resource.Application.Abstractions;
using Resource.Application.Catalog;
using Resource.Domain.Catalog;

namespace Resource.UnitTests;

public sealed class FakeCatalogStore : IMaterialCatalogStore
{
    public List<MaterialCategory> Categories { get; } = [];

    public List<Material> Materials { get; } = [];

    public HashSet<Guid> ReferencedMaterials { get; } = [];

    public int SaveChangesCount { get; private set; }

    public Task<IReadOnlyList<MaterialCategory>> ListCategoriesAsync(CatalogStatus? status, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<MaterialCategory>>(Categories.Where(c => status is null || c.Status == status).OrderBy(c => c.Name).ToList());

    public Task<MaterialCategory?> GetCategoryAsync(Guid categoryId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Categories.FirstOrDefault(c => c.MaterialCategoryId == categoryId));

    public Task<bool> CategoryCodeExistsAsync(string normalizedCode, CancellationToken cancellationToken = default) =>
        Task.FromResult(Categories.Any(c => c.Code == normalizedCode));

    public Task<bool> CategoryHasActiveMaterialsAsync(Guid categoryId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Materials.Any(m => m.MaterialCategoryId == categoryId && m.Status == CatalogStatus.Active));

    public void AddCategory(MaterialCategory category) => Categories.Add(category);

    public Task<PagedResult<Material>> SearchMaterialsAsync(MaterialSearchCriteria criteria, CancellationToken cancellationToken = default)
    {
        var filtered = Materials
            .Where(m => criteria.CategoryId is null || m.MaterialCategoryId == criteria.CategoryId)
            .Where(m => criteria.Status is null || m.Status == criteria.Status)
            .Where(m => criteria.Search is null ||
                        m.Name.Contains(criteria.Search, StringComparison.OrdinalIgnoreCase) ||
                        m.Code.Contains(criteria.Search, StringComparison.OrdinalIgnoreCase))
            .ToList();
        IEnumerable<Material> ordered = criteria.SortField == MaterialSortField.Code
            ? (criteria.SortDescending ? filtered.OrderByDescending(m => m.Code) : filtered.OrderBy(m => m.Code))
            : (criteria.SortDescending ? filtered.OrderByDescending(m => m.Name) : filtered.OrderBy(m => m.Name));
        var page = ordered.Skip((criteria.Page - 1) * criteria.Size).Take(criteria.Size).ToList();
        return Task.FromResult(new PagedResult<Material>(page, filtered.Count));
    }

    public Task<Material?> GetMaterialAsync(Guid materialId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Materials.FirstOrDefault(m => m.MaterialId == materialId));

    public Task<IReadOnlyList<Material>> GetMaterialsAsync(IReadOnlyCollection<Guid> materialIds, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Material>>(Materials.Where(m => materialIds.Contains(m.MaterialId)).ToList());

    public Task<bool> MaterialCodeExistsAsync(string normalizedCode, CancellationToken cancellationToken = default) =>
        Task.FromResult(Materials.Any(m => m.Code == normalizedCode));

    public Task<bool> IsMaterialReferencedAsync(Guid materialId, CancellationToken cancellationToken = default) =>
        Task.FromResult(ReferencedMaterials.Contains(materialId));

    public void AddMaterial(Material material) => Materials.Add(material);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveChangesCount++;
        return Task.CompletedTask;
    }

    public MaterialCategory SeedCategory(string code = "LIGHT", string name = "Lighting")
    {
        var category = MaterialCategory.Create(code, name, null);
        Categories.Add(category);
        return category;
    }

    public Material SeedMaterial(MaterialCategory category, string code = "LED-01", string name = "LED string", string unit = "m")
    {
        var material = Material.Create(category, code, name, unit, null);
        Materials.Add(material);
        return material;
    }
}

public sealed class FakeIntegrationEventPublisher : IIntegrationEventPublisher
{
    public Action? BeforePublish { get; set; }
    public sealed record Published(string EventType, int Version, object Payload, string AggregateType, Guid AggregateId);

    public List<Published> Events { get; } = [];

    public Task PublishAsync<TPayload>(string eventType, int version, TPayload payload, string aggregateType, Guid aggregateId, CancellationToken cancellationToken = default)
        where TPayload : class
    {
        BeforePublish?.Invoke();
        Events.Add(new Published(eventType, version, payload, aggregateType, aggregateId));
        return Task.CompletedTask;
    }
}

public sealed class FakeCurrentUser(Guid userId, string role, Guid? parishId = null, Guid? communityId = null) : ICurrentUser
{
    public bool IsAuthenticated => true;

    public Guid UserId { get; } = userId;

    public string Role { get; } = role;

    public Guid? ParishId { get; } = parishId;

    public Guid? CommunityId => communityId;
}

public sealed class FakeScopeStore : Resource.Application.Scope.IWorkAreaScopeStore
{
    public List<Resource.Domain.Scope.WorkAreaScope> Scopes { get; } = [];

    public int SaveChangesCount { get; private set; }

    public Task<Resource.Domain.Scope.WorkAreaScope?> GetAsync(Guid workAreaId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Scopes.FirstOrDefault(s => s.WorkAreaId == workAreaId));

    public Task<IReadOnlyList<Resource.Domain.Scope.WorkAreaScope>> ListBySeasonAsync(Guid seasonId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Resource.Domain.Scope.WorkAreaScope>>(Scopes.Where(s => s.SeasonId == seasonId).ToList());

    public Task<IReadOnlyList<Resource.Domain.Scope.WorkAreaScope>> ListByIdsAsync(IReadOnlyCollection<Guid> workAreaIds, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Resource.Domain.Scope.WorkAreaScope>>(Scopes.Where(s => workAreaIds.Contains(s.WorkAreaId)).ToList());

    public Task<IReadOnlyList<Resource.Domain.Scope.WorkAreaScope>> ListByParishAsync(Guid parishId, Guid? seasonId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Resource.Domain.Scope.WorkAreaScope>>(
            Scopes.Where(s => s.ParishId == parishId && (seasonId is null || s.SeasonId == seasonId)).OrderBy(s => s.Name).ToList());

    public void Add(Resource.Domain.Scope.WorkAreaScope scope) => Scopes.Add(scope);

    public List<Resource.Domain.Scope.SeasonScope> Seasons { get; } = [];

    public Task<Resource.Domain.Scope.SeasonScope?> GetSeasonAsync(Guid seasonId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Seasons.FirstOrDefault(season => season.SeasonId == seasonId));

    public void AddSeason(Resource.Domain.Scope.SeasonScope season) => Seasons.Add(season);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveChangesCount++;
        return Task.CompletedTask;
    }

    /// <summary>Adds an ACTIVE work area of an ACTIVE season with the given officer.</summary>
    public Resource.Domain.Scope.WorkAreaScope Seed(
        Guid parishId,
        Guid? materialOfficerId,
        Guid? seasonId = null,
        string name = "Hang đá",
        Resource.Domain.Scope.SeasonStatus seasonStatus = Resource.Domain.Scope.SeasonStatus.Active)
    {
        var scope = Resource.Domain.Scope.WorkAreaScope.FromSnapshot(
            new Resource.Domain.Scope.WorkAreaSnapshot(
                Guid.NewGuid(), seasonId ?? Guid.NewGuid(), parishId, name,
                Resource.Domain.Scope.WorkAreaStatus.InProgress, seasonStatus, null, Guid.NewGuid(), materialOfficerId, 1),
            DateTimeOffset.UtcNow);
        Scopes.Add(scope);
        return scope;
    }
}

public sealed class FakeRequirementStore : Resource.Application.Requirements.IMaterialRequirementStore
{
    public List<Resource.Domain.Inventory.MaterialRequirement> Requirements { get; } = [];

    public int SaveChangesCount { get; private set; }

    public Task<IReadOnlyList<Resource.Domain.Inventory.MaterialRequirement>> ListByWorkAreaAsync(Guid workAreaId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Resource.Domain.Inventory.MaterialRequirement>>(Requirements.Where(r => r.WorkAreaId == workAreaId).ToList());

    public Task<Resource.Domain.Inventory.MaterialRequirement?> GetAsync(Guid requirementId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Requirements.FirstOrDefault(r => r.MaterialRequirementId == requirementId));

    public Task<bool> ExistsAsync(Guid workAreaId, Guid materialId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Requirements.Any(r => r.WorkAreaId == workAreaId && r.MaterialId == materialId));

    public void Add(Resource.Domain.Inventory.MaterialRequirement requirement) => Requirements.Add(requirement);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveChangesCount++;
        return Task.CompletedTask;
    }
}

/// <summary>In-memory ledger; required totals are read from the shared requirement fake (same unit of work).</summary>
public sealed class FakeInventoryStore(FakeRequirementStore requirements) : Resource.Application.Inventory.IInventoryStore
{
    public List<Resource.Domain.Inventory.MaterialTransaction> Ledger { get; } = [];

    public List<Resource.Domain.Inventory.MaterialAllocation> Allocations { get; } = [];

    public int SaveChangesCount { get; private set; }

    public void Append(Resource.Domain.Inventory.MaterialTransaction transaction) => Ledger.Add(transaction);

    public Task<bool> OpeningStockExistsAsync(Guid workAreaId, Guid materialId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Ledger.Any(t => t.WorkAreaId == workAreaId && t.MaterialId == materialId &&
                                        t.Type == Resource.Domain.Inventory.TransactionType.OpeningStock));

    public Task<IReadOnlyList<Resource.Application.Inventory.QuantityByMaterial>> GetLedgerTotalsAsync(
        IReadOnlyCollection<Guid> workAreaIds, Guid? materialId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Resource.Application.Inventory.QuantityByMaterial>>(Ledger
            .Where(t => workAreaIds.Contains(t.WorkAreaId) && (materialId is null || t.MaterialId == materialId))
            .GroupBy(t => (t.WorkAreaId, t.MaterialId))
            .Select(g => new Resource.Application.Inventory.QuantityByMaterial(g.Key.WorkAreaId, g.Key.MaterialId, g.Sum(t => t.Quantity)))
            .ToList());

    public Task<IReadOnlyList<Resource.Application.Inventory.QuantityByMaterial>> GetTaskReturnTotalsAsync(
        IReadOnlyCollection<Guid> workAreaIds, Guid? materialId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Resource.Application.Inventory.QuantityByMaterial>>(Ledger
            .Where(t => workAreaIds.Contains(t.WorkAreaId) && (materialId is null || t.MaterialId == materialId) &&
                        t.Type == Resource.Domain.Inventory.TransactionType.TaskReturn)
            .GroupBy(t => (t.WorkAreaId, t.MaterialId))
            .Select(g => new Resource.Application.Inventory.QuantityByMaterial(g.Key.WorkAreaId, g.Key.MaterialId, g.Sum(t => t.Quantity)))
            .ToList());

    public Task<IReadOnlyList<Resource.Application.Inventory.QuantityByMaterial>> GetParishReturnTotalsAsync(
        IReadOnlyCollection<Guid> workAreaIds, Guid? materialId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Resource.Application.Inventory.QuantityByMaterial>>(Ledger
            .Where(t => workAreaIds.Contains(t.WorkAreaId) && (materialId is null || t.MaterialId == materialId) &&
                        t.ReferenceType == Resource.Domain.Inventory.TransactionReferenceType.ParishReturnItem)
            .GroupBy(t => (t.WorkAreaId, t.MaterialId))
            .Select(g => new Resource.Application.Inventory.QuantityByMaterial(g.Key.WorkAreaId, g.Key.MaterialId, g.Sum(t => -t.Quantity)))
            .ToList());

    public Task<IReadOnlyList<Resource.Application.Inventory.QuantityByMaterial>> GetRequiredTotalsAsync(
        IReadOnlyCollection<Guid> workAreaIds, Guid? materialId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Resource.Application.Inventory.QuantityByMaterial>>(requirements.Requirements
            .Where(r => workAreaIds.Contains(r.WorkAreaId) && r.Status == Resource.Domain.Inventory.RequirementStatus.Active &&
                        (materialId is null || r.MaterialId == materialId))
            .Select(r => new Resource.Application.Inventory.QuantityByMaterial(r.WorkAreaId, r.MaterialId, r.RequiredQuantity))
            .ToList());

    public Task<IReadOnlyList<Resource.Application.Inventory.QuantityByMaterial>> GetAllocatedTotalsAsync(
        IReadOnlyCollection<Guid> workAreaIds, Guid? materialId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Resource.Application.Inventory.QuantityByMaterial>>(Allocations
            .Where(a => workAreaIds.Contains(a.WorkAreaId))
            .SelectMany(a => a.Items.Select(i => (a.WorkAreaId, i.MaterialId, i.AllocatedQuantity)))
            .Where(row => materialId is null || row.MaterialId == materialId)
            .GroupBy(row => (row.WorkAreaId, row.MaterialId))
            .Select(g => new Resource.Application.Inventory.QuantityByMaterial(g.Key.WorkAreaId, g.Key.MaterialId, g.Sum(row => row.AllocatedQuantity)))
            .ToList());

    /// <summary>P2-3: đồ mượn đã gắn vật tư, coi như bù được nhu cầu của khu.</summary>
    public List<(Guid WorkAreaId, Guid MaterialId, decimal Quantity)> Borrowed { get; } = [];

    public Task<IReadOnlyList<Resource.Application.Inventory.QuantityByMaterial>> GetBorrowedTotalsAsync(
        IReadOnlyCollection<Guid> workAreaIds, Guid? materialId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Resource.Application.Inventory.QuantityByMaterial>>(Borrowed
            .Where(row => workAreaIds.Contains(row.WorkAreaId) && (materialId is null || row.MaterialId == materialId))
            .GroupBy(row => (row.WorkAreaId, row.MaterialId))
            .Select(g => new Resource.Application.Inventory.QuantityByMaterial(g.Key.WorkAreaId, g.Key.MaterialId, g.Sum(row => row.Quantity)))
            .ToList());

    public Task<IReadOnlyList<Resource.Domain.Inventory.MaterialTransaction>> ListTransactionsAsync(
        Resource.Application.Inventory.TransactionQuery query, CancellationToken cancellationToken = default) =>        Task.FromResult<IReadOnlyList<Resource.Domain.Inventory.MaterialTransaction>>(Ledger
            .Where(t => t.MaterialId == query.MaterialId && query.WorkAreaIds.Contains(t.WorkAreaId) &&
                        (query.From is null || t.TransactionDate >= query.From) && (query.To is null || t.TransactionDate <= query.To))
            .OrderByDescending(t => t.TransactionDate)
            .Take(query.Limit)
            .ToList());

    public Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveChangesCount++;
        return Task.CompletedTask;
    }
}

public sealed class FakePurchaseRequestStore : Resource.Application.Purchases.IPurchaseRequestStore
{
    public bool IsInTransaction { get; private set; }
    public int TransactionCommits { get; private set; }
    public int TransactionFailures { get; private set; }

    public async Task<T> InTransactionAsync<T>(Func<Task<T>> operation, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IsInTransaction = true;
        try
        {
            var result = await operation();
            TransactionCommits++;
            return result;
        }
        catch { TransactionFailures++; throw; }
        finally { IsInTransaction = false; }
    }

    public List<Resource.Domain.Purchases.PurchaseRequest> Requests { get; } = [];

    public List<Resource.Domain.Purchases.PurchaseRequestStateChange> History { get; } = [];

    public int SaveChangesCount { get; private set; }

    public Task<Resource.Domain.Purchases.PurchaseRequest?> GetAsync(Guid purchaseRequestId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Requests.FirstOrDefault(r => r.PurchaseRequestId == purchaseRequestId));

    public Task<PagedResult<Resource.Domain.Purchases.PurchaseRequest>> SearchAsync(
        Resource.Application.Purchases.PurchaseRequestSearch search, CancellationToken cancellationToken = default)
    {
        var filtered = Requests
            .Where(r => search.WorkAreaIds.Contains(r.WorkAreaId) && (search.Status is null || r.Status == search.Status))
            .ToList();
        var ordered = search.NewestFirst ? filtered.OrderByDescending(r => r.CreatedAt) : filtered.OrderBy(r => r.CreatedAt);
        return Task.FromResult(new PagedResult<Resource.Domain.Purchases.PurchaseRequest>(
            ordered.Skip((search.Page - 1) * search.Size).Take(search.Size).ToList(), filtered.Count));
    }

    public Task<IReadOnlyList<Resource.Domain.Purchases.PurchaseRequestStateChange>> ListStateChangesAsync(
        Guid purchaseRequestId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Resource.Domain.Purchases.PurchaseRequestStateChange>>(
            History.Where(c => c.PurchaseRequestId == purchaseRequestId).ToList());

    public Task<IReadOnlyList<Resource.Application.Inventory.QuantityByMaterial>> GetOpenRequestedQuantitiesAsync(
        Guid workAreaId, Guid excludePurchaseRequestId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Resource.Application.Inventory.QuantityByMaterial>>(Requests
            .Where(r => r.WorkAreaId == workAreaId && r.PurchaseRequestId != excludePurchaseRequestId &&
                        Resource.Application.Purchases.PurchaseRequestRules.OpenStatuses.Contains(r.Status))
            .SelectMany(r => r.Items)
            .GroupBy(i => i.MaterialId)
            .Select(g => new Resource.Application.Inventory.QuantityByMaterial(workAreaId, g.Key, g.Sum(i => i.RequestedQuantity)))
            .ToList());

    public void Add(Resource.Domain.Purchases.PurchaseRequest request) => Requests.Add(request);

    /// <summary>Like EF: new state changes of tracked requests are inserted once.</summary>
    public Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveChangesCount++;
        foreach (var change in Requests.SelectMany(r => r.StateChanges).Where(c => !History.Contains(c)))
        {
            History.Add(change);
        }

        return Task.CompletedTask;
    }
}

public sealed class FakeDonorStore : Resource.Application.Contributions.IDonorStore
{
    public List<Resource.Domain.Contributions.Donor> Donors { get; } = [];

    public int SaveChangesCount { get; private set; }

    public Task<Resource.Domain.Contributions.Donor?> GetAsync(Guid donorId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Donors.FirstOrDefault(d => d.DonorId == donorId));

    public Task<Resource.Domain.Contributions.Donor?> FindByUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Donors.FirstOrDefault(d => d.UserId == userId));

    public Task<IReadOnlyList<Resource.Domain.Contributions.Donor>> GetManyAsync(IReadOnlyCollection<Guid> donorIds, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Resource.Domain.Contributions.Donor>>(Donors.Where(d => donorIds.Contains(d.DonorId)).ToList());

    public Task<PagedResult<Resource.Domain.Contributions.Donor>> SearchAsync(
        Resource.Application.Contributions.DonorSearch search, CancellationToken cancellationToken = default)
    {
        var filtered = Donors
            .Where(d => search.ParishId is null || d.ParishId == search.ParishId)
            .Where(d => search.Linked is null || (d.UserId != null) == search.Linked)
            .Where(d => search.Search is null ||
                        d.DonorName.Contains(search.Search, StringComparison.OrdinalIgnoreCase) ||
                        (d.Phone?.Contains(search.Search) ?? false) ||
                        (d.Email?.Contains(search.Search, StringComparison.OrdinalIgnoreCase) ?? false))
            .ToList();
        IEnumerable<Resource.Domain.Contributions.Donor> ordered = search.SortField == Resource.Application.Contributions.DonorSortField.CreatedAt
            ? filtered.OrderBy(d => d.CreatedAt)
            : filtered.OrderBy(d => d.DonorName, StringComparer.Ordinal);
        if (search.SortDescending)
        {
            ordered = ordered.Reverse();
        }

        return Task.FromResult(new PagedResult<Resource.Domain.Contributions.Donor>(
            ordered.Skip((search.Page - 1) * search.Size).Take(search.Size).ToList(), filtered.Count));
    }

    public void Add(Resource.Domain.Contributions.Donor donor) => Donors.Add(donor);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveChangesCount++;
        return Task.CompletedTask;
    }
}

public sealed class FakeIdentityUserLookup : Resource.Application.Users.IIdentityUserLookup
{
    public Dictionary<Guid, Resource.Application.Users.IdentityUser> Users { get; } = [];

    public bool Unavailable { get; set; }

    public Task<Resource.Application.Users.IdentityUser?> GetByIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Unavailable
            ? throw new Resource.Application.Users.IdentityUserLookupUnavailableException("down")
            : Task.FromResult(Users.GetValueOrDefault(userId));

    public Resource.Application.Users.IdentityUser Seed(Guid parishId, string role = "VOLUNTEER", string name = "Nguyễn Văn A")
    {
        var user = new Resource.Application.Users.IdentityUser(Guid.NewGuid(), name, "ACTIVE", role, parishId);
        Users[user.UserId] = user;
        return user;
    }
}

public sealed class FakeDonationStore : Resource.Application.Contributions.IDonationStore
{
    public List<Resource.Domain.Contributions.Donation> Donations { get; } = [];

    public int SaveChangesCount { get; private set; }

    public Task<Resource.Domain.Contributions.Donation?> GetAsync(Guid donationId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Donations.FirstOrDefault(d => d.DonationId == donationId));

    public Task<PagedResult<Resource.Domain.Contributions.Donation>> SearchAsync(
        Resource.Application.Contributions.DonationSearch search, CancellationToken cancellationToken = default)
    {
        var filtered = Donations
            .Where(d => search.SeasonIds is null || search.SeasonIds.Contains(d.SeasonId))
            .Where(d => search.ManagedWorkAreaIds is null || d.WorkAreaId == null || search.ManagedWorkAreaIds.Contains(d.WorkAreaId.Value))
            .Where(d => search.WorkAreaId is null || d.WorkAreaId == search.WorkAreaId)
            .Where(d => search.DonorId is null || d.DonorId == search.DonorId)
            .Where(d => search.Type is null || d.Type == search.Type)
            .Where(d => search.Status is null || d.Status == search.Status)
            .OrderByDescending(d => d.DonationDate)
            .ToList();
        return Task.FromResult(new PagedResult<Resource.Domain.Contributions.Donation>(
            filtered.Skip((search.Page - 1) * search.Size).Take(search.Size).ToList(), filtered.Count));
    }

    public Task<IReadOnlyList<Resource.Application.Inventory.QuantityByMaterial>> GetOutstandingPledgesAsync(
        IReadOnlyCollection<Guid> workAreaIds, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Resource.Application.Inventory.QuantityByMaterial>>(Donations
            .Where(d => d.WorkAreaId is { } area && workAreaIds.Contains(area) &&
                        d.Status is Resource.Domain.Contributions.DonationStatus.Pledged or Resource.Domain.Contributions.DonationStatus.PartiallyReceived)
            .SelectMany(d => d.Items.Where(i => i.OutstandingQuantity > 0).Select(i => (d.WorkAreaId!.Value, i.MaterialId, i.OutstandingQuantity)))
            .GroupBy(row => (row.Item1, row.MaterialId))
            .Select(g => new Resource.Application.Inventory.QuantityByMaterial(g.Key.Item1, g.Key.MaterialId, g.Sum(row => row.OutstandingQuantity)))
            .ToList());

    public void Add(Resource.Domain.Contributions.Donation donation) => Donations.Add(donation);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveChangesCount++;
        return Task.CompletedTask;
    }
}

public sealed class FakeTaskProjectionStore : Resource.Application.Scope.ITaskProjectionStore
{
    public List<Resource.Domain.Scope.TaskProjection> Tasks { get; } = [];

    public Task<Resource.Domain.Scope.TaskProjection?> GetAsync(Guid taskId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Tasks.FirstOrDefault(t => t.TaskId == taskId));

    public Task<IReadOnlyList<Resource.Domain.Scope.TaskProjection>> ListByPurchaseRequestAsync(Guid purchaseRequestId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Resource.Domain.Scope.TaskProjection>>(Tasks.Where(t => t.PurchaseRequestId == purchaseRequestId).ToList());

    public void Add(Resource.Domain.Scope.TaskProjection task) => Tasks.Add(task);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Resource.Domain.Scope.TaskProjection Seed(
        Guid workAreaId,
        Resource.Domain.Scope.ProjectedTaskStatus status = Resource.Domain.Scope.ProjectedTaskStatus.InProgress,
        params Guid[] assignees)
    {
        var task = Resource.Domain.Scope.TaskProjection.FromSnapshot(
            new Resource.Domain.Scope.TaskSnapshot(Guid.NewGuid(), workAreaId, "Treo đèn", Resource.Domain.Scope.ProjectedTaskType.Work,
                status, null, assignees, 1, Creator),
            DateTimeOffset.UtcNow);
        Tasks.Add(task);
        return task;
    }

    /// <summary>02/12/2026: leader của việc (người lập task) — có quyền báo cáo vật tư dư.</summary>
    public Guid? Creator { get; set; }

    /// <summary>03/12/2026: việc thu dọn (DISMANTLE) — báo cáo vật tư được nộp trước khi nghiệm thu.</summary>
    public Resource.Domain.Scope.TaskProjection SeedDismantle(
        Guid workAreaId,
        Resource.Domain.Scope.ProjectedTaskStatus status = Resource.Domain.Scope.ProjectedTaskStatus.Submitted,
        params Guid[] assignees)
    {
        var task = Resource.Domain.Scope.TaskProjection.FromSnapshot(
            new Resource.Domain.Scope.TaskSnapshot(Guid.NewGuid(), workAreaId, "Thu dọn", Resource.Domain.Scope.ProjectedTaskType.Dismantle,
                status, null, assignees, 1, Creator),
            DateTimeOffset.UtcNow);
        Tasks.Add(task);
        return task;
    }
}

/// <summary>Allocations live in the inventory fake so balances see them (same unit of work).</summary>
public sealed class FakeAllocationStore(FakeInventoryStore inventory) : Resource.Application.Inventory.IAllocationStore
{
    public Task<PagedResult<Resource.Domain.Inventory.MaterialAllocation>> SearchAsync(
        Resource.Application.Inventory.AllocationSearch search, CancellationToken cancellationToken = default)
    {
        var filtered = inventory.Allocations
            .Where(a => search.WorkAreaIds.Contains(a.WorkAreaId))
            .Where(a => search.TaskId is null || a.TaskId == search.TaskId)
            .Where(a => search.MaterialId is null || a.Items.Any(i => i.MaterialId == search.MaterialId))
            .OrderByDescending(a => a.AllocationDate)
            .ToList();
        return Task.FromResult(new PagedResult<Resource.Domain.Inventory.MaterialAllocation>(
            filtered.Skip((search.Page - 1) * search.Size).Take(search.Size).ToList(), filtered.Count));
    }

    public Task<IReadOnlyList<Resource.Domain.Inventory.MaterialAllocationItem>> ListItemsOfTaskAsync(Guid taskId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Resource.Domain.Inventory.MaterialAllocationItem>>(
            inventory.Allocations.Where(a => a.TaskId == taskId).SelectMany(a => a.Items).ToList());

    /// <summary>06/12/2026: mọi dòng cấp phát của KHU cho các nhiệm vụ — báo cáo vật tư thu dọn cuối mùa.</summary>
    public Task<IReadOnlyList<Resource.Domain.Inventory.MaterialAllocationItem>> ListItemsOfWorkAreaTasksAsync(Guid workAreaId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Resource.Domain.Inventory.MaterialAllocationItem>>(
            inventory.Allocations.Where(a => a.WorkAreaId == workAreaId && a.TaskId != null).SelectMany(a => a.Items).ToList());

    public Task<IReadOnlyList<Resource.Domain.Inventory.MaterialAllocationItem>> ListItemsByIdsAsync(
        IReadOnlyCollection<Guid> allocationItemIds, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Resource.Domain.Inventory.MaterialAllocationItem>>(
            inventory.Allocations.SelectMany(a => a.Items)
                .Where(i => allocationItemIds.Contains(i.MaterialAllocationItemId)).ToList());

    public void Add(Resource.Domain.Inventory.MaterialAllocation allocation) => inventory.Allocations.Add(allocation);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}

/// <summary>In-memory returns of unused stock to the parish warehouse (F-RES-23).</summary>
public sealed class FakeParishReturnStore : Resource.Application.Inventory.IParishReturnStore
{
    public List<Resource.Domain.Inventory.ParishReturn> Returns { get; } = [];

    public int SaveChangesCount { get; private set; }

    public Task<T> InTransactionAsync<T>(Func<Task<T>> operation, CancellationToken cancellationToken = default) => operation();

    public Task<Resource.Domain.Inventory.ParishReturn?> GetAsync(Guid parishReturnId, CancellationToken cancellationToken = default, Guid? communityId = null) =>
        Task.FromResult(Returns.FirstOrDefault(parishReturn => parishReturn.CommunityId == communityId && parishReturn.ParishReturnId == parishReturnId));

    public Task<PagedResult<Resource.Domain.Inventory.ParishReturn>> SearchAsync(
        Resource.Application.Inventory.ParishReturnSearch search,
        CancellationToken cancellationToken = default)
    {
        var rows = Returns
            .Where(parishReturn => parishReturn.CommunityId == search.CommunityId && parishReturn.ParishId == search.ParishId &&
                                   (search.SeasonId is null || parishReturn.SeasonId == search.SeasonId) &&
                                   (search.WorkAreaIds is null || search.WorkAreaIds.Contains(parishReturn.SourceWorkAreaId)) &&
                                   (search.Status is null || parishReturn.Status == search.Status))
            .OrderByDescending(parishReturn => parishReturn.IssuedAt)
            .ToList();
        return Task.FromResult(new PagedResult<Resource.Domain.Inventory.ParishReturn>(
            rows.Skip((search.Page - 1) * search.Size).Take(search.Size).ToList(), rows.Count));
    }

    public void Add(Resource.Domain.Inventory.ParishReturn parishReturn) => Returns.Add(parishReturn);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveChangesCount++;
        return Task.CompletedTask;
    }
}

/// <summary>In-memory physical counts (F-RES-22).</summary>
public sealed class FakeStocktakeStore : Resource.Application.Inventory.IStocktakeStore
{
    public List<Resource.Domain.Inventory.Stocktake> Stocktakes { get; } = [];

    public int SaveChangesCount { get; private set; }

    public void Add(Resource.Domain.Inventory.Stocktake stocktake) => Stocktakes.Add(stocktake);

    public Task<Resource.Domain.Inventory.Stocktake?> GetAsync(Guid stocktakeId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Stocktakes.FirstOrDefault(stocktake => stocktake.StocktakeId == stocktakeId));

    public Task<bool> HasOpenAsync(Guid parishId, Guid seasonId, Guid? workAreaId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Stocktakes.Any(stocktake => stocktake.ParishId == parishId && stocktake.SeasonId == seasonId &&
                                                    stocktake.WorkAreaId == workAreaId &&
                                                    stocktake.Status is Resource.Domain.Inventory.StocktakeStatus.Draft
                                                        or Resource.Domain.Inventory.StocktakeStatus.Submitted));

    public Task<PagedResult<Resource.Domain.Inventory.Stocktake>> SearchAsync(
        Resource.Application.Inventory.StocktakeSearch search,
        CancellationToken cancellationToken = default)
    {
        var rows = Stocktakes
            .Where(stocktake => (search.ParishId is null || stocktake.ParishId == search.ParishId) &&
                                (search.SeasonId is null || stocktake.SeasonId == search.SeasonId) &&
                                (search.WorkAreaIds is null ||
                                 (stocktake.WorkAreaId != null && search.WorkAreaIds.Contains(stocktake.WorkAreaId.Value))) &&
                                (search.Status is null || stocktake.Status == search.Status))
            .OrderByDescending(stocktake => stocktake.CreatedAt)
            .ToList();
        return Task.FromResult(new PagedResult<Resource.Domain.Inventory.Stocktake>(
            rows.Skip((search.Page - 1) * search.Size).Take(search.Size).ToList(), rows.Count));
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveChangesCount++;
        return Task.CompletedTask;
    }
}

public sealed class FakeStockLock : Resource.Application.Abstractions.IWorkAreaStockLock
{
    public int Acquired { get; private set; }

    public int Committed { get; private set; }

    public Task<Resource.Application.Abstractions.IStockLease> AcquireAsync(Guid workAreaId, CancellationToken cancellationToken = default)
    {
        Acquired++;
        return Task.FromResult<Resource.Application.Abstractions.IStockLease>(new Lease(this));
    }

    private sealed class Lease(FakeStockLock owner) : Resource.Application.Abstractions.IStockLease
    {
        public Task CommitAsync(CancellationToken cancellationToken = default)
        {
            owner.Committed++;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

public sealed class FakeTaskMaterialReportStore : Resource.Application.Inventory.ITaskMaterialReportStore
{
    public List<Resource.Domain.Inventory.TaskMaterialReport> Reports { get; } = [];

    public int SaveChangesCount { get; private set; }

    public Task<Resource.Domain.Inventory.TaskMaterialReport?> GetAsync(Guid reportId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Reports.FirstOrDefault(r => r.TaskMaterialReportId == reportId));

    public Task<Resource.Domain.Inventory.TaskMaterialReport?> GetByTaskAsync(Guid taskId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Reports.FirstOrDefault(r => r.TaskId == taskId));

    /// <summary>06/12/2026: dòng cấp phát đã nằm trong báo cáo khác (bỏ qua báo cáo đang sửa).</summary>
    public Task<IReadOnlyCollection<Guid>> ListReportedAllocationItemIdsAsync(IReadOnlyCollection<Guid> allocationItemIds,
        Guid? excludeReportId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyCollection<Guid>>(Reports
            .Where(r => excludeReportId is null || r.TaskMaterialReportId != excludeReportId)
            .SelectMany(r => r.Items)
            .Where(i => i.MaterialAllocationItemId is { } itemId && allocationItemIds.Contains(itemId))
            .Select(i => i.MaterialAllocationItemId!.Value)
            .Distinct()
            .ToList());

    public Task<IReadOnlyCollection<Guid>> ListReportedSelfPurchaseItemIdsAsync(
        IReadOnlyCollection<Guid> itemIds,
        Guid? excludeReportId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyCollection<Guid>>(Reports
            .Where(r => excludeReportId is null || r.TaskMaterialReportId != excludeReportId)
            .SelectMany(r => r.Items)
            .Where(i => i.SelfPurchaseItemId is { } itemId && itemIds.Contains(itemId))
            .Select(i => i.SelfPurchaseItemId!.Value)
            .Distinct()
            .ToList());

    /// <summary>
    /// 09/12/2026: tổng (còn dư + hỏng + mất) của báo cáo khác đã NGHIỆM THU cho mỗi dòng — phần đã rời hiện trường.
    /// </summary>
    public Task<IReadOnlyDictionary<Guid, decimal>> SumVerifiedConsumedAllocationItemsAsync(
        IReadOnlyCollection<Guid> allocationItemIds,
        Guid? excludeReportId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyDictionary<Guid, decimal>>(Reports
            .Where(r => (excludeReportId is null || r.TaskMaterialReportId != excludeReportId) &&
                        r.Status == Resource.Domain.Inventory.MaterialReportStatus.Verified)
            .SelectMany(r => r.Items)
            .Where(i => i.MaterialAllocationItemId is { } itemId && allocationItemIds.Contains(itemId))
            .GroupBy(i => i.MaterialAllocationItemId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(i => i.VerifiedRemaining!.Value + i.VerifiedDamaged!.Value + i.VerifiedLost!.Value)));

    public Task<IReadOnlyDictionary<Guid, decimal>> SumVerifiedConsumedSelfPurchaseItemsAsync(
        IReadOnlyCollection<Guid> itemIds,
        Guid? excludeReportId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyDictionary<Guid, decimal>>(Reports
            .Where(r => (excludeReportId is null || r.TaskMaterialReportId != excludeReportId) &&
                        r.Status == Resource.Domain.Inventory.MaterialReportStatus.Verified)
            .SelectMany(r => r.Items)
            .Where(i => i.SelfPurchaseItemId is { } itemId && itemIds.Contains(itemId))
            .GroupBy(i => i.SelfPurchaseItemId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(i => i.VerifiedRemaining!.Value + i.VerifiedDamaged!.Value + i.VerifiedLost!.Value)));

    public void Add(Resource.Domain.Inventory.TaskMaterialReport report) => Reports.Add(report);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveChangesCount++;
        return Task.CompletedTask;
    }
}

public sealed class FakeSupportTransferStore : Resource.Application.Inventory.ISupportTransferStore
{
    public bool InTransaction {get;private set;}
    public int Commits {get;private set;}
    public int Failures {get;private set;}
    public async Task<T> InTransactionAsync<T>(Func<Task<T>> operation,CancellationToken cancellationToken=default)
    {
        InTransaction=true;
        try {var result=await operation();Commits++;return result;}
        catch {Failures++;throw;}
        finally {InTransaction=false;}
    }
    public List<Resource.Domain.Inventory.SupportTransfer> Transfers { get; } = [];

    public Task<Resource.Domain.Inventory.SupportTransfer?> GetAsync(Guid supportResponseMaterialId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Transfers.FirstOrDefault(t => t.SupportResponseMaterialId == supportResponseMaterialId));

    public void Add(Resource.Domain.Inventory.SupportTransfer transfer) => Transfers.Add(transfer);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}

public sealed class FakeBorrowedItemStore : Resource.Application.Contributions.IBorrowedItemStore
{
    public List<Resource.Domain.Contributions.BorrowedItem> Items { get; } = [];

    public Task<Resource.Domain.Contributions.BorrowedItem?> GetAsync(Guid itemId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Items.FirstOrDefault(i => i.BorrowedItemId == itemId));

    public Task<PagedResult<Resource.Domain.Contributions.BorrowedItem>> SearchAsync(
        Resource.Application.Contributions.BorrowedItemSearch search, CancellationToken cancellationToken = default)
    {
        var filtered = Items
            .Where(i => search.SeasonIds.Contains(i.SeasonId) && search.Statuses.Contains(i.Status))
            .Where(i => search.ManagedWorkAreaIds is null || i.WorkAreaId == null || search.ManagedWorkAreaIds.Contains(i.WorkAreaId.Value))
            .Where(i => search.WorkAreaId is null || i.WorkAreaId == search.WorkAreaId)
            .Where(i => search.DueOnOrBefore is null || i.ExpectedReturnDate <= search.DueOnOrBefore)
            .OrderBy(i => i.ExpectedReturnDate)
            .ToList();
        return Task.FromResult(new PagedResult<Resource.Domain.Contributions.BorrowedItem>(
            filtered.Skip((search.Page - 1) * search.Size).Take(search.Size).ToList(), filtered.Count));
    }

    public Task<IReadOnlyList<Resource.Domain.Contributions.BorrowedItem>> ListToRemindAsync(DateOnly dueOnOrBefore, DateOnly today, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Resource.Domain.Contributions.BorrowedItem>>(Items
            .Where(i => i.IsOut && i.ExpectedReturnDate <= dueOnOrBefore && (i.LastRemindedOn is null || i.LastRemindedOn < today))
            .ToList());

    public void Add(Resource.Domain.Contributions.BorrowedItem item) => Items.Add(item);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}

public sealed class FakePurchaseStore : Resource.Application.Purchases.IPurchaseStore
{
    public List<Resource.Domain.Purchases.Purchase> Purchases { get; } = [];

    public Task<Resource.Domain.Purchases.Purchase?> GetAsync(Guid purchaseId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Purchases.FirstOrDefault(p => p.PurchaseId == purchaseId));

    public Task<IReadOnlyList<Resource.Domain.Purchases.Purchase>> ListByRequestAsync(Guid purchaseRequestId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Resource.Domain.Purchases.Purchase>>(Purchases.Where(p => p.PurchaseRequestId == purchaseRequestId).ToList());

    public void Add(Resource.Domain.Purchases.Purchase purchase) => Purchases.Add(purchase);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}

/// <summary>In-memory parish purchase receipts (materials the parish committee bought).</summary>
public sealed class FakeParishPurchaseStore : Resource.Application.Inventory.IParishPurchaseStore
{
    public List<Resource.Domain.Inventory.ParishPurchaseReceipt> Receipts { get; } = [];

    public int SaveChangesCount { get; private set; }

    public void Add(Resource.Domain.Inventory.ParishPurchaseReceipt receipt) => Receipts.Add(receipt);

    public Task<IReadOnlyList<Resource.Domain.Inventory.ParishPurchaseReceipt>> ListAsync(
        Guid parishId, Guid seasonId, int limit, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Resource.Domain.Inventory.ParishPurchaseReceipt>>(Receipts
            .Where(receipt => receipt.ParishId == parishId && receipt.SeasonId == seasonId)
            .OrderByDescending(receipt => receipt.CreatedAt)
            .Take(limit)
            .ToList());

    public Task<decimal> TotalCostAsync(Guid parishId, Guid seasonId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Receipts
            .Where(receipt => receipt.ParishId == parishId && receipt.SeasonId == seasonId)
            .Sum(receipt => receipt.TotalCost));

    public Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveChangesCount++;
        return Task.CompletedTask;
    }
}

/// <summary>In-memory self-purchase receipts (materials bought outside the purchase flow).</summary>
public sealed class FakeSelfPurchaseStore : Resource.Application.Inventory.ISelfPurchaseStore
{
    public List<Resource.Domain.Purchases.SelfPurchaseReceipt> Receipts { get; } = [];

    public int SaveChangesCount { get; private set; }

    public void Add(Resource.Domain.Purchases.SelfPurchaseReceipt receipt) => Receipts.Add(receipt);

    public Task<Resource.Domain.Purchases.SelfPurchaseReceipt?> GetAsync(Guid selfPurchaseReceiptId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Receipts.FirstOrDefault(receipt => receipt.SelfPurchaseReceiptId == selfPurchaseReceiptId));

    public Task<IReadOnlyList<Resource.Domain.Purchases.SelfPurchaseReceipt>> ListAsync(
        Guid parishId, Guid? workAreaId, Guid? seasonId, int limit, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Resource.Domain.Purchases.SelfPurchaseReceipt>>(Receipts
            .Where(r => r.ParishId == parishId && (workAreaId is null || r.WorkAreaId == workAreaId) &&
                        (seasonId is null || r.SeasonId == seasonId))
            .OrderByDescending(r => r.CreatedAt)
            .Take(limit)
            .ToList());

    public Task<IReadOnlyList<Resource.Domain.Purchases.SelfPurchaseReceipt>> ListTaskReceiptsAsync(
        Guid workAreaId, Guid? taskId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Resource.Domain.Purchases.SelfPurchaseReceipt>>(Receipts
            .Where(receipt => receipt.WorkAreaId == workAreaId && receipt.TaskId != null &&
                              (taskId is null || receipt.TaskId == taskId))
            .ToList());

    public Task<IReadOnlyList<Resource.Domain.Purchases.SelfPurchaseItem>> ListItemsByIdsAsync(
        IReadOnlyCollection<Guid> itemIds, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Resource.Domain.Purchases.SelfPurchaseItem>>(Receipts
            .SelectMany(receipt => receipt.Items)
            .Where(item => itemIds.Contains(item.SelfPurchaseItemId))
            .ToList());

    public Task<decimal> TotalCostAsync(Guid parishId, Guid seasonId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Receipts
            .Where(receipt => receipt.ParishId == parishId && receipt.SeasonId == seasonId)
            .Sum(receipt => receipt.TotalCost));

    public Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveChangesCount++;
        return Task.CompletedTask;
    }
}

/// <summary>Accepts every file unless <see cref="Reject"/> is set (then throws it, like the NotificationAudit check).</summary>
public sealed class FakeFileVerifier : Resource.Application.Files.IFileVerifier
{
    public async Task<IAsyncDisposable> ReserveAsync(IReadOnlyCollection<Guid> ids, string purpose, Guid userId, Guid referenceId, CancellationToken ct = default)
    {
        await EnsureAttachableAsync(ids, purpose, userId, ct);
        return new TestReservation();
    }
    private sealed class TestReservation : IAsyncDisposable { public ValueTask DisposeAsync() => ValueTask.CompletedTask; }

    public List<(IReadOnlyCollection<Guid> Ids, string Purpose, Guid Uploader)> Calls { get; } = [];

    public Resource.Domain.DomainRuleException? Reject { get; set; }

    public Task EnsureAttachableAsync(IReadOnlyCollection<Guid> fileIds, string purpose, Guid uploaderUserId, CancellationToken cancellationToken = default)
    {
        Calls.Add((fileIds, purpose, uploaderUserId));
        return Reject is null || fileIds.Count == 0 ? Task.CompletedTask : Task.FromException(Reject);
    }
}


/// <summary>Runs the operation inline and records whether a caller is inside the unit of work (outbox atomicity checks).</summary>
public sealed class FakeUnitOfWork : Resource.Application.Abstractions.IUnitOfWork
{
    public int Depth { get; private set; }

    public bool IsActive => Depth > 0;

    public int Committed { get; private set; }

    public async Task<T> ExecuteAsync<T>(Func<Task<T>> operation, CancellationToken cancellationToken = default)
    {
        Depth++;
        try
        {
            var result = await operation();
            if (Depth == 1)
            {
                Committed++;
            }

            return result;
        }
        finally
        {
            Depth--;
        }
    }
}

/// <summary>In-memory parish warehouse ledger.</summary>
public sealed class FakeParishInventoryStore : Resource.Application.Inventory.IParishInventoryStore
{
    public List<Resource.Domain.Inventory.ParishMaterialTransaction> Ledger { get; } = [];

    public int SaveChangesCount { get; private set; }

    public void Append(Resource.Domain.Inventory.ParishMaterialTransaction transaction) => Ledger.Add(transaction);

    public Task<bool> OpeningStockExistsAsync(Guid parishId, Guid seasonId, Guid materialId, CancellationToken cancellationToken = default, Guid? communityId = null) =>
        Task.FromResult(Ledger.Any(transaction => transaction.CommunityId == communityId && transaction.ParishId == parishId && transaction.SeasonId == seasonId &&
                                                  transaction.MaterialId == materialId &&
                                                  transaction.Type == Resource.Domain.Inventory.TransactionType.OpeningStock));

    public Task<IReadOnlyList<Resource.Application.Inventory.ParishQuantityByMaterial>> GetTotalsAsync(
        Guid parishId,
        Guid seasonId,
        Guid? materialId,
        CancellationToken cancellationToken = default, Guid? communityId = null) =>
        Task.FromResult<IReadOnlyList<Resource.Application.Inventory.ParishQuantityByMaterial>>(Ledger
            .Where(transaction => transaction.CommunityId == communityId && transaction.ParishId == parishId && transaction.SeasonId == seasonId &&
                                  (materialId is null || transaction.MaterialId == materialId))
            .GroupBy(transaction => transaction.MaterialId)
            .Select(group => new Resource.Application.Inventory.ParishQuantityByMaterial(group.Key, group.Sum(transaction => transaction.Quantity)))
            .ToList());

    public Task<IReadOnlyList<Resource.Domain.Inventory.ParishMaterialTransaction>> ListTransactionsAsync(
        Resource.Application.Inventory.ParishTransactionQuery query,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Resource.Domain.Inventory.ParishMaterialTransaction>>(Ledger
            .Where(transaction => transaction.CommunityId == query.CommunityId && transaction.ParishId == query.ParishId && transaction.SeasonId == query.SeasonId &&
                                  transaction.MaterialId == query.MaterialId &&
                                  (query.From is null || transaction.TransactionDate >= query.From) &&
                                  (query.To is null || transaction.TransactionDate <= query.To))
            .OrderByDescending(transaction => transaction.TransactionDate)
            .Take(query.Limit)
            .ToList());

    public Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveChangesCount++;
        return Task.CompletedTask;
    }
}

/// <summary>In-memory parish distributions.</summary>
public sealed class FakeParishDistributionStore : Resource.Application.Inventory.IParishDistributionStore
{
    public List<Resource.Domain.Inventory.ParishDistribution> Distributions { get; } = [];

    public int SaveChangesCount { get; private set; }

    public Task<T> InTransactionAsync<T>(Func<Task<T>> operation, CancellationToken cancellationToken = default) => operation();

    public Task<Resource.Domain.Inventory.ParishDistribution?> GetAsync(Guid distributionId, CancellationToken cancellationToken = default, Guid? communityId = null) =>
        Task.FromResult(Distributions.FirstOrDefault(distribution => distribution.CommunityId == communityId && distribution.ParishDistributionId == distributionId));

    public Task<PagedResult<Resource.Domain.Inventory.ParishDistribution>> SearchAsync(
        Resource.Application.Inventory.ParishDistributionSearch search,
        CancellationToken cancellationToken = default)
    {
        var rows = Distributions
            .Where(distribution => distribution.CommunityId == search.CommunityId && distribution.ParishId == search.ParishId &&
                                   (search.SeasonId is null || distribution.SeasonId == search.SeasonId) &&
                                   (search.WorkAreaIds is null || search.WorkAreaIds.Contains(distribution.TargetWorkAreaId)) &&
                                   (search.Status is null || distribution.Status == search.Status))
            .OrderByDescending(distribution => distribution.IssuedAt)
            .ToList();
        return Task.FromResult(new PagedResult<Resource.Domain.Inventory.ParishDistribution>(
            rows.Skip((search.Page - 1) * search.Size).Take(search.Size).ToList(), rows.Count));
    }

    public void Add(Resource.Domain.Inventory.ParishDistribution distribution) => Distributions.Add(distribution);

    public Task<bool> ExistsAsync(
        Guid targetWorkAreaId,
        Guid seasonId,
        Resource.Domain.Inventory.ParishDistributionKind kind,
        CancellationToken cancellationToken = default, Guid? communityId = null) =>
        Task.FromResult(Distributions.Any(distribution => distribution.CommunityId == communityId && distribution.TargetWorkAreaId == targetWorkAreaId &&
                                                          distribution.SeasonId == seasonId &&
                                                          distribution.Kind == kind &&
                                                          distribution.Status != Resource.Domain.Inventory.ParishDistributionStatus.Cancelled));

    public Task<IReadOnlyList<Resource.Application.Inventory.ParishQuantityByMaterial>> GetIssuedQuantitiesAsync(
        Guid targetWorkAreaId,
        Guid seasonId,
        Resource.Domain.Inventory.ParishDistributionKind? kind,
        Guid? purchaseRequestId,
        CancellationToken cancellationToken = default, Guid? communityId = null) =>
        Task.FromResult<IReadOnlyList<Resource.Application.Inventory.ParishQuantityByMaterial>>(Distributions
            .Where(distribution => distribution.CommunityId == communityId && distribution.TargetWorkAreaId == targetWorkAreaId &&
                                   distribution.SeasonId == seasonId &&
                                   distribution.Status != Resource.Domain.Inventory.ParishDistributionStatus.Cancelled &&
                                   (kind is null || distribution.Kind == kind) &&
                                   (purchaseRequestId is null || distribution.PurchaseRequestId == purchaseRequestId))
            .SelectMany(distribution => distribution.Items)
            .GroupBy(item => item.MaterialId)
            .Select(group => new Resource.Application.Inventory.ParishQuantityByMaterial(
                group.Key, group.Sum(item => item.IssuedQuantity)))
            .ToList());

    public Task<IReadOnlyList<Resource.Application.Inventory.ParishQuantityByMaterial>> GetReceivedUsableQuantitiesAsync(
        Guid purchaseRequestId,
        CancellationToken cancellationToken = default, Guid? communityId = null) =>
        Task.FromResult<IReadOnlyList<Resource.Application.Inventory.ParishQuantityByMaterial>>(Distributions
            .Where(distribution => distribution.CommunityId == communityId && distribution.PurchaseRequestId == purchaseRequestId &&
                                   distribution.Status != Resource.Domain.Inventory.ParishDistributionStatus.Cancelled)
            .SelectMany(distribution => distribution.Items)
            .Where(item => item.ReceivedUsableQuantity is not null)
            .GroupBy(item => item.MaterialId)
            .Select(group => new Resource.Application.Inventory.ParishQuantityByMaterial(
                group.Key, group.Sum(item => item.ReceivedUsableQuantity!.Value)))
            .ToList());

    public Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveChangesCount++;
        return Task.CompletedTask;
    }
}

public sealed class FakeParishStockLock : Resource.Application.Inventory.IParishStockLock
{
    public int Acquired { get; private set; }

    public int Committed { get; private set; }

    public Task<Resource.Application.Abstractions.IStockLease> AcquireAsync(
        Guid parishId,
        Guid seasonId,
        CancellationToken cancellationToken = default, Guid? communityId = null)
    {
        Acquired++;
        return Task.FromResult<Resource.Application.Abstractions.IStockLease>(new Lease(this));
    }

    private sealed class Lease(FakeParishStockLock owner) : Resource.Application.Abstractions.IStockLease
    {
        public Task CommitAsync(CancellationToken cancellationToken = default)
        {
            owner.Committed++;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

/// <summary>03/12/2026: TaskExecution chưa gọi được trong unit test → fake snapshot yêu cầu hỗ trợ.</summary>
public sealed class FakeSupportAppealLookup : Resource.Application.Contributions.ISupportAppealLookup
{
    public Dictionary<Guid, Resource.Application.Contributions.SupportAppealSnapshot> Appeals { get; } = [];

    /// <summary>true = service không gọi được → handler phải fail-closed (503).</summary>
    public bool Unavailable { get; set; }

    public Task<Resource.Application.Contributions.SupportAppealSnapshot?> FindAsync(Guid supportRequestId, CancellationToken cancellationToken = default)
    {
        if (Unavailable)
        {
            throw new Resource.Application.Contributions.SupportAppealLookupUnavailableException("Simulated outage.");
        }

        return Task.FromResult(Appeals.TryGetValue(supportRequestId, out var snapshot) ? snapshot : null);
    }
}

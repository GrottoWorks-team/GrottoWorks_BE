using BuildingBlocks.Security;
using Resource.Application.Inventory;
using Resource.Application.Scope;
using Resource.Domain;
using Resource.Domain.Inventory;
using Resource.Domain.Scope;
using Resource.Infrastructure.SystemExport;

namespace Resource.UnitTests.Inventory;

public sealed class CommunityWarehouseTests
{
    private readonly Guid _parish = Guid.NewGuid();
    private readonly Guid _community = Guid.NewGuid();
    private readonly Guid _season = Guid.NewGuid();
    private readonly Guid _material = Guid.NewGuid();

    [Fact]
    public async Task Parish_cannot_write_a_community_warehouse()
    {
        var access = new CommunityWarehouseAccess(new FakeScopeStore(), new FakeCurrentUser(Guid.NewGuid(), GrottoWorksRoles.Parish, _parish));
        var exception = await Assert.ThrowsAsync<DomainRuleException>(() => access.RequireWritableSeasonAsync(_season));
        Assert.Equal("COMMUNITY_SCOPE_REQUIRED", exception.Code);
    }

    [Fact]
    public async Task Parish_must_choose_a_community_present_in_its_parish_snapshots()
    {
        var scopes = new FakeScopeStore();
        var access = new CommunityWarehouseAccess(scopes, new FakeCurrentUser(Guid.NewGuid(), GrottoWorksRoles.Parish, _parish));
        await Assert.ThrowsAsync<DomainRuleException>(() => access.RequireReadCommunityAsync(_community));
        scopes.Scopes.Add(WorkAreaScope.FromSnapshot(new WorkAreaSnapshot(Guid.NewGuid(), _season, _parish, "Area",
            WorkAreaStatus.InProgress, SeasonStatus.Active, _community, null, null, 1), DateTimeOffset.UtcNow));
        Assert.Equal(_community, await access.RequireReadCommunityAsync(_community));
    }

    [Fact]
    public async Task Community_cannot_select_another_community()
    {
        var access = new CommunityWarehouseAccess(new FakeScopeStore(), new FakeCurrentUser(Guid.NewGuid(), GrottoWorksRoles.Community, _parish, _community));
        await Assert.ThrowsAsync<DomainRuleException>(() => access.RequireReadCommunityAsync(Guid.NewGuid()));
        Assert.Equal(_community, await access.RequireReadCommunityAsync());
    }

    [Fact]
    public async Task Manual_physical_receipt_posts_only_community_stock()
    {
        var scopes = new FakeScopeStore();
        scopes.AddSeason(SeasonScope.Create(_season, _parish, SeasonStatus.Active, 1, DateTimeOffset.UtcNow));
        var catalog = new FakeCatalogStore();
        var material = catalog.SeedMaterial(catalog.SeedCategory(), "SAND", "Sand", "kg");
        var user = new FakeCurrentUser(Guid.NewGuid(), GrottoWorksRoles.Community, _parish, _community);
        var inventory = new FakeParishInventoryStore();
        var handler = new RecordCommunityReceiptCommandHandler(new CommunityWarehouseAccess(scopes, user), catalog, inventory, user, new FakeUnitOfWork());
        await handler.HandleAsync(new(_season, material.MaterialId, 7, null, "Physically received"));
        Assert.Empty(await inventory.GetTotalsAsync(_parish, _season, null));
        Assert.Equal(7, Assert.Single(await inventory.GetTotalsAsync(_parish, _season, null, communityId: _community)).Quantity);
        Assert.Equal(_community, Assert.Single(inventory.Ledger).CommunityId);
    }


}

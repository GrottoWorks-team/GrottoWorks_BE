using BuildingBlocks.Security;
using Resource.Application.Inventory;
using Resource.Application.Scope;
using Resource.Domain.Inventory;
using Resource.Domain.Scope;

namespace Resource.UnitTests.Inventory;

public sealed class CommunityDistributionReturnTests
{
    [Fact]
    public async Task Receipt_posts_to_persisted_community_after_source_area_reassignment()
    {
        var parish = Guid.NewGuid();
        var community = Guid.NewGuid();
        var season = Guid.NewGuid();
        var scopes = new FakeScopeStore();
        scopes.AddSeason(SeasonScope.Create(season, parish, SeasonStatus.Active, 1, DateTimeOffset.UtcNow));
        var source = scopes.Seed(parish, Guid.NewGuid(), season);
        var catalog = new FakeCatalogStore();
        var material = catalog.SeedMaterial(catalog.SeedCategory(), "CABLE", "Cable", "m");
        var document = ParishReturn.Issue(parish, season, source.WorkAreaId, [new(material.MaterialId, 10)],
            null, Guid.NewGuid(), DateTimeOffset.UtcNow, community);
        var returns = new FakeParishReturnStore();
        returns.Add(document);
        var user = new FakeCurrentUser(Guid.NewGuid(), GrottoWorksRoles.Community, parish, community);
        var inventory = new FakeParishInventoryStore();
        var handler = new ConfirmCommunityReturnCommandHandler(new CommunityWarehouseAccess(scopes, user), inventory,
            new FakeParishStockLock(), scopes, catalog, returns, new FakeIntegrationEventPublisher(), user);
        await handler.HandleAsync(new(document.ParishReturnId, null,
            [new(document.Items[0].ParishReturnItemId, 7, 3)], null));
        Assert.Equal(ParishReturnStatus.Received, document.Status);
        Assert.Equal(7, Assert.Single(await inventory.GetTotalsAsync(parish, season, null, communityId: community)).Quantity);
        Assert.Empty(await inventory.GetTotalsAsync(parish, season, null));
        await Assert.ThrowsAsync<Resource.Domain.DomainRuleException>(() => handler.HandleAsync(new(document.ParishReturnId, null,
            [new(document.Items[0].ParishReturnItemId, 7, 3)], null)));
        Assert.Single(inventory.Ledger);
    }

    [Fact]
    public async Task Cancellation_restores_only_the_issuing_community_stock()
    {
        var parish = Guid.NewGuid();
        var community = Guid.NewGuid();
        var season = Guid.NewGuid();
        var scopes = new FakeScopeStore();
        var catalog = new FakeCatalogStore();
        var material = catalog.SeedMaterial(catalog.SeedCategory(), "CABLE", "Cable", "m");
        var document = ParishDistribution.Issue(parish, season, Guid.NewGuid(), [new(material.MaterialId, 5)],
            ParishDistributionOrigin.Manual, ParishDistributionKind.Initial, null, null, Guid.NewGuid(), DateTimeOffset.UtcNow, community);
        var distributions = new FakeParishDistributionStore();
        distributions.Add(document);
        var user = new FakeCurrentUser(Guid.NewGuid(), GrottoWorksRoles.Community, parish, community);
        var inventory = new FakeParishInventoryStore();
        var handler = new CancelCommunityDistributionCommandHandler(new CommunityWarehouseAccess(scopes, user), distributions,
            inventory, catalog, new CommunityDistributionProjector(scopes, catalog), user);
        await handler.HandleAsync(new(document.ParishDistributionId, null, "Shipment withdrawn"));
        Assert.Equal(5, Assert.Single(await inventory.GetTotalsAsync(parish, season, null, communityId: community)).Quantity);
        Assert.Empty(await inventory.GetTotalsAsync(parish, season, null));
    }
}

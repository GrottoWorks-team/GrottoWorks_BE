using BuildingBlocks.Security;
using Resource.Application.Inventory;
using Resource.Application.Requirements;
using Resource.Application.Scope;
using Resource.Application.Shortages;
using Resource.Domain;
using Resource.Domain.Inventory;
using Resource.Domain.Purchases;
using Resource.Domain.Scope;

namespace Resource.UnitTests.Inventory;

public sealed class CommunityPlanningExtensionTests
{
    private readonly Guid parish = Guid.NewGuid(), community = Guid.NewGuid(), season = Guid.NewGuid(), area = Guid.NewGuid();
    private readonly FakeScopeStore scopes = new();
    private readonly FakeCatalogStore catalog = new();
    private readonly FakeRequirementStore requirements = new();
    private readonly FakePurchaseRequestStore requests = new();
    private readonly FakeParishDistributionStore distributions = new();
    private readonly Guid material;
    public CommunityPlanningExtensionTests()
    {
        material = catalog.SeedMaterial(catalog.SeedCategory(), "CABLE", "Cable", "m").MaterialId;
        Seed(community, SeasonStatus.Planning);
    }
    private FakeCurrentUser User(Guid? unit = null, Guid? owner = null) => new(Guid.NewGuid(), GrottoWorksRoles.Community, owner ?? parish, unit ?? community);
    private void Seed(Guid? unit, SeasonStatus status) {
        scopes.Scopes.Clear();
        scopes.Seasons.Clear();
        scopes.Scopes.Add(WorkAreaScope.FromSnapshot(new(area, season, parish, "Area", WorkAreaStatus.Planned, status, unit, null, null, 1), DateTimeOffset.UtcNow));
        scopes.AddSeason(SeasonScope.Create(season, parish, status, 1, DateTimeOffset.UtcNow));
    }
    private CreateMaterialRequirementCommandHandler Create(FakeCurrentUser user) => new(new(scopes, user), requirements, catalog,
        new ShortageTracker(new InventoryReader(new FakeInventoryStore(requirements), catalog), new FakeIntegrationEventPublisher()), user, new FakeUnitOfWork());
    private ListCommunitySupplementCandidatesHandler Candidates(FakeCurrentUser user) => new(new(scopes, user), scopes, requests, distributions, catalog);
    [Fact]
    public async Task Community_creates_and_updates_own_planning_estimate() {
        var user = User();
        var created = await Create(user).HandleAsync(new(area, material, 10, null, null));
        var update = new UpdateMaterialRequirementCommandHandler(new(scopes, user), requirements, catalog,
            new ShortageTracker(new InventoryReader(new FakeInventoryStore(requirements), catalog), new FakeIntegrationEventPublisher()), user, new FakeUnitOfWork());
        var updated = await update.HandleAsync(new(created.Id, null, 15, null, null, null));
        Assert.Equal(15, updated.RequiredQuantity);
    }
    [Fact]
    public async Task Community_cannot_edit_another_unit_or_parish() {
        await Assert.ThrowsAsync<DomainRuleException>(() => Create(User(Guid.NewGuid())).HandleAsync(new(area, material, 10, null, null)));
        await Assert.ThrowsAsync<DomainRuleException>(() => Create(User(owner: Guid.NewGuid())).HandleAsync(new(area, material, 10, null, null)));
        Seed(null, SeasonStatus.Planning);
        await Assert.ThrowsAsync<DomainRuleException>(() => Create(User()).HandleAsync(new(area, material, 10, null, null)));
        Assert.Empty(requirements.Requirements);
    }
    [Theory]
    [InlineData(SeasonStatus.Active)] [InlineData(SeasonStatus.Completed)] [InlineData(SeasonStatus.Archived)]
    public async Task Estimates_remain_frozen_outside_planning(SeasonStatus status) {
        Seed(community, status);
        await Assert.ThrowsAsync<DomainRuleException>(() => Create(User()).HandleAsync(new(area, material, 10, null, null)));
    }
    [Fact]
    public async Task Candidates_include_only_approved_remaining_quantities_without_costs() {
        var request = PurchaseRequest.Create(area, Guid.NewGuid(), "Need cable", [new(material, 10, 999, null, null)], DateTimeOffset.UtcNow);
        request.Submit(Guid.NewGuid(), DateTimeOffset.UtcNow); request.Approve(Guid.NewGuid(), null, DateTimeOffset.UtcNow);
        requests.Add(request);
        requests.Add(PurchaseRequest.Create(area, Guid.NewGuid(), "Unapproved", [new(material, 10, null, null, null)], DateTimeOffset.UtcNow));
        distributions.Add(ParishDistribution.Issue(parish, season, area, [new(material, 4)], ParishDistributionOrigin.Manual,
            ParishDistributionKind.Supplement, request.PurchaseRequestId, null, Guid.NewGuid(), DateTimeOffset.UtcNow, community));
        var result = Assert.Single(await Candidates(User()).HandleAsync(area));
        Assert.Equal(request.PurchaseRequestId, result.Id);
        Assert.Equal(6, Assert.Single(result.Items).RemainingQuantity);
        Assert.DoesNotContain(result.GetType().GetProperties(), p => p.Name.Contains("Cost"));
    }
    [Fact]
    public async Task Candidate_scope_rejects_foreign_unit_parish_and_closed_season() {
        await Assert.ThrowsAsync<DomainRuleException>(() => Candidates(User(Guid.NewGuid())).HandleAsync(area));
        await Assert.ThrowsAsync<DomainRuleException>(() => Candidates(User(owner: Guid.NewGuid())).HandleAsync(area));
        Seed(community, SeasonStatus.Completed);
        await Assert.ThrowsAsync<DomainRuleException>(() => Candidates(User()).HandleAsync(area));
    }
}

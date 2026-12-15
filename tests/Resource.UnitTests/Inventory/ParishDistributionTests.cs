using BuildingBlocks.Security;
using Resource.Application.Inventory;
using Resource.Application.Scope;
using Resource.Application.Shortages;
using Resource.Domain;
using Resource.Domain.Catalog;
using Resource.Domain.Inventory;
using Resource.Domain.Purchases;
using Resource.Domain.Scope;

namespace Resource.UnitTests.Inventory;

/// <summary>
/// 26/11/2026: phiếu phân xuống phải phân biệt PHÂN BAN ĐẦU (theo ước lượng vật tư của khu, mỗi mùa một phiếu) và
/// PHÂN BỔ SUNG (chỉ khi có yêu cầu đã duyệt, không vượt số lượng còn lại của yêu cầu). Khi khu xác nhận nhận hàng,
/// yêu cầu bổ sung tự chuyển PARTIALLY_RECEIVED/COMPLETED.
/// </summary>
public sealed class ParishDistributionTests
{
    private static readonly Guid Parish = Guid.NewGuid();

    private readonly Guid _officer = Guid.NewGuid();
    private readonly Guid _parishUser = Guid.NewGuid();
    private readonly Guid _leader = Guid.NewGuid();
    private readonly Guid _seasonId = Guid.NewGuid();
    private readonly FakeScopeStore _scopes = new();
    private readonly FakeCatalogStore _catalog = new();
    private readonly FakeRequirementStore _requirements = new();
    private readonly FakeInventoryStore _inventory;
    private readonly FakePurchaseRequestStore _requests = new();
    private readonly FakeParishInventoryStore _parishInventory = new();
    private readonly FakeParishDistributionStore _distributions = new();
    private readonly FakeParishStockLock _parishLock = new();
    private readonly FakeIntegrationEventPublisher _events = new();
    private readonly WorkAreaScope _area;
    private readonly Material _cable;
    private readonly Material _sand;

    public ParishDistributionTests()
    {
        _inventory = new FakeInventoryStore(_requirements);
        _cable = _catalog.SeedMaterial(_catalog.SeedCategory(), "CABLE", "Dây điện", "m");
        _sand = _catalog.SeedMaterial(_catalog.SeedCategory(), "SAND", "Cát", "m3");
        _scopes.AddSeason(SeasonScope.Create(_seasonId, Parish, SeasonStatus.Active, 1, DateTimeOffset.UtcNow));
        _area = _scopes.Seed(Parish, _officer, _seasonId);
        _requirements.Add(MaterialRequirement.Create(_area.WorkAreaId, _cable.MaterialId, 50, 0, null, DateTimeOffset.UtcNow));
        _requirements.Add(MaterialRequirement.Create(_area.WorkAreaId, _sand.MaterialId, 20, 0, null, DateTimeOffset.UtcNow));
        _parishInventory.Append(ParishMaterialTransaction.Post(
            Parish, _seasonId, _cable.MaterialId, TransactionType.OpeningStock, 100, DateTimeOffset.UtcNow, _parishUser, null));
        _parishInventory.Append(ParishMaterialTransaction.Post(
            Parish, _seasonId, _sand.MaterialId, TransactionType.OpeningStock, 100, DateTimeOffset.UtcNow, _parishUser, null));
    }

    private CreateParishDistributionCommandHandler Create()
    {
        var user = new FakeCurrentUser(_parishUser, GrottoWorksRoles.Parish, Parish);
        var issuer = new ParishDistributionIssuer(_parishInventory, _distributions, _parishLock, _catalog, _scopes, _events, user);
        return new CreateParishDistributionCommandHandler(
            new ParishWarehouseAccess(_scopes, user),
            new ParishDistributionLimits(_requirements, _requests, _distributions),
            issuer,
            new ParishDistributionProjector(_scopes, _catalog));
    }

    private ConfirmParishDistributionCommandHandler Confirm()
    {
        var user = new FakeCurrentUser(_officer, GrottoWorksRoles.MaterialOfficer, Parish);
        var shortages = new ShortageTracker(new InventoryReader(_inventory, _catalog), _events);
        return new ConfirmParishDistributionCommandHandler(
            new WorkAreaAccess(_scopes, user), _distributions, _requests, _inventory, shortages,
            new ParishDistributionProjector(_scopes, _catalog), _events, user);
    }

    private CreateParishDistributionCommand Initial(params (Guid MaterialId, decimal Quantity)[] lines) =>
        new(_seasonId, _area.WorkAreaId, lines.Select(line => new DistributionLineInput(line.MaterialId, line.Quantity)).ToList(),
            null, ParishDistributionKind.Initial);

    private CreateParishDistributionCommand Supplement(Guid requestId, params (Guid MaterialId, decimal Quantity)[] lines) =>
        new(_seasonId, _area.WorkAreaId, lines.Select(line => new DistributionLineInput(line.MaterialId, line.Quantity)).ToList(),
            null, ParishDistributionKind.Supplement, requestId);

    private PurchaseRequest ApprovedRequest(decimal quantity)
    {
        var request = PurchaseRequest.Create(_area.WorkAreaId, _officer, "Thiếu cát",
            [new PurchaseRequestItemInput(_sand.MaterialId, quantity, null, null, null)], DateTimeOffset.UtcNow);
        request.Submit(_officer, DateTimeOffset.UtcNow);
        request.Approve(_leader, null, DateTimeOffset.UtcNow);
        _requests.Add(request);
        return request;
    }

    private static async Task<DomainRuleException> Fails(Func<Task> act) =>
        (await act.Should().ThrowAsync<DomainRuleException>()).Which;

    private void AssignCommunityToArea()
    {
        _area.Apply(new WorkAreaSnapshot(_area.WorkAreaId, _seasonId, Parish, _area.Name,
            WorkAreaStatus.InProgress, SeasonStatus.Active, Guid.NewGuid(), _leader, _officer, 2), DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task Parish_distribution_rejects_a_community_target_before_stock_changes()
    {
        AssignCommunityToArea();
        var exception = await Fails(() => Create().HandleAsync(Initial((_cable.MaterialId, 5))));
        exception.Code.Should().Be("PARISH_WAREHOUSE_AREA_REQUIRED");
        _distributions.Distributions.Should().BeEmpty();
        _parishInventory.Ledger.Should().HaveCount(2);
        _parishLock.Acquired.Should().Be(0);
        _events.Events.Should().BeEmpty();
    }

    [Fact]
    public async Task Direct_parish_issuer_rejects_a_community_target()
    {
        AssignCommunityToArea();
        var user = new FakeCurrentUser(_parishUser, GrottoWorksRoles.Parish, Parish);
        var issuer = new ParishDistributionIssuer(_parishInventory, _distributions, _parishLock, _catalog, _scopes, _events, user);
        var exception = await Fails(() => issuer.IssueAsync(Parish, _seasonId, _area.WorkAreaId,
            [new DistributionLineInput(_cable.MaterialId, 5)], ParishDistributionOrigin.Manual, null,
            ParishDistributionKind.Initial));
        exception.Code.Should().Be("PARISH_WAREHOUSE_AREA_REQUIRED");
        _distributions.Distributions.Should().BeEmpty();
        _parishInventory.Ledger.Should().HaveCount(2);
        _parishLock.Acquired.Should().Be(0);
    }

    [Fact]
    public async Task Parish_receipt_rejects_a_target_reassigned_to_a_community()
    {
        var distribution = await Create().HandleAsync(Initial((_cable.MaterialId, 5)));
        AssignCommunityToArea();
        var exception = await Fails(() => Confirm().HandleAsync(new ConfirmParishDistributionCommand(
            distribution.Id, null, [new DistributionReceiptLineInput(distribution.Items[0].Id, 5, 0)], null)));
        exception.Code.Should().Be("PARISH_WAREHOUSE_AREA_REQUIRED");
        _inventory.Ledger.Should().BeEmpty();
        _distributions.Distributions.Single().Status.Should().Be(ParishDistributionStatus.InTransit);
    }

    [Fact]
    public async Task Initial_issue_follows_the_material_estimate()
    {
        var dto = await Create().HandleAsync(Initial((_cable.MaterialId, 50)));

        dto.Kind.Should().Be(ParishDistributionKind.Initial);
        dto.PurchaseRequestId.Should().BeNull();
        dto.Status.Should().Be(ParishDistributionStatus.InTransit);
        dto.Items.Should().ContainSingle().Which.IssuedQuantity.Should().Be(50);
    }

    [Fact]
    public async Task Only_one_initial_issue_per_area_and_season()
    {
        await Create().HandleAsync(Initial((_cable.MaterialId, 10)));

        (await Fails(() => Create().HandleAsync(Initial((_sand.MaterialId, 5)))))
            .Code.Should().Be("PARISH_DISTRIBUTION_INITIAL_ALREADY_ISSUED");
    }

    [Fact]
    public async Task Initial_issue_above_the_estimate_points_to_a_supplement()
    {
        (await Fails(() => Create().HandleAsync(Initial((_cable.MaterialId, 60)))))
            .Code.Should().Be("PARISH_DISTRIBUTION_EXCEEDS_ESTIMATE");
    }

    [Fact]
    public async Task Initial_issue_of_a_material_without_estimate_is_rejected()
    {
        var unknown = _catalog.SeedMaterial(_catalog.SeedCategory(), "BRICK", "Gạch", "viên");

        (await Fails(() => Create().HandleAsync(Initial((unknown.MaterialId, 5)))))
            .Code.Should().Be("PARISH_DISTRIBUTION_WITHOUT_ESTIMATE");
    }

    [Fact]
    public async Task Supplement_requires_an_approved_request_of_the_same_area()
    {
        (await Fails(() => Create().HandleAsync(Supplement(Guid.NewGuid(), (_sand.MaterialId, 5)))))
            .Code.Should().Be("PARISH_DISTRIBUTION_REQUEST_NOT_FOUND");

        var request = PurchaseRequest.Create(_area.WorkAreaId, _officer, "Thiếu cát",
            [new PurchaseRequestItemInput(_sand.MaterialId, 10, null, null, null)], DateTimeOffset.UtcNow);
        _requests.Add(request);
        (await Fails(() => Create().HandleAsync(Supplement(request.PurchaseRequestId, (_sand.MaterialId, 5)))))
            .Code.Should().Be("PARISH_DISTRIBUTION_REQUEST_NOT_APPROVED");
    }

    [Fact]
    public async Task Supplement_stays_within_the_request_balance()
    {
        var request = ApprovedRequest(20);

        var dto = await Create().HandleAsync(Supplement(request.PurchaseRequestId, (_sand.MaterialId, 20)));
        dto.Kind.Should().Be(ParishDistributionKind.Supplement);
        dto.PurchaseRequestId.Should().Be(request.PurchaseRequestId);

        (await Fails(() => Create().HandleAsync(Supplement(request.PurchaseRequestId, (_sand.MaterialId, 5)))))
            .Code.Should().Be("PARISH_DISTRIBUTION_EXCEEDS_REQUEST");
        (await Fails(() => Create().HandleAsync(Supplement(request.PurchaseRequestId, (_cable.MaterialId, 1)))))
            .Code.Should().Be("PARISH_DISTRIBUTION_REQUEST_ITEM_UNKNOWN");
    }

    [Fact]
    public async Task Receiving_a_supplement_closes_the_request_step_by_step()
    {
        var request = ApprovedRequest(20);
        var handler = Create();

        var first = await handler.HandleAsync(Supplement(request.PurchaseRequestId, (_sand.MaterialId, 10)));
        await Confirm().HandleAsync(new ConfirmParishDistributionCommand(
            first.Id, null, [new DistributionReceiptLineInput(first.Items[0].Id, 10, 0)], null));
        request.Status.Should().Be(PurchaseRequestStatus.PartiallyReceived);

        var second = await handler.HandleAsync(Supplement(request.PurchaseRequestId, (_sand.MaterialId, 10)));
        await Confirm().HandleAsync(new ConfirmParishDistributionCommand(
            second.Id, null, [new DistributionReceiptLineInput(second.Items[0].Id, 10, 0)], null));
        request.Status.Should().Be(PurchaseRequestStatus.Completed);
        _inventory.Ledger.Where(row => row.Type == TransactionType.TransferIn).Sum(row => row.Quantity).Should().Be(20);
    }

    [Fact]
    public async Task A_short_receipt_keeps_the_request_open()
    {
        var request = ApprovedRequest(20);
        var created = await Create().HandleAsync(Supplement(request.PurchaseRequestId, (_sand.MaterialId, 20)));

        await Confirm().HandleAsync(new ConfirmParishDistributionCommand(
            created.Id, null, [new DistributionReceiptLineInput(created.Items[0].Id, 18, 2)], null));

        request.Status.Should().Be(PurchaseRequestStatus.PartiallyReceived);
        _inventory.Ledger.Single(row => row.Type == TransactionType.TransferIn).Quantity.Should().Be(18);
    }
}

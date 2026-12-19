using BuildingBlocks.Security;
using Resource.Application.Contributions;
using Resource.Application.Inventory;
using Resource.Application.Scope;
using Resource.Application.Shortages;
using Resource.Contracts.Events;
using Resource.Domain;
using Resource.Domain.Catalog;
using Resource.Domain.Contributions;
using Resource.Domain.Inventory;
using Resource.Domain.Scope;

namespace Resource.UnitTests.Contributions;

/// <summary>F-RES-13b: pledges — volunteer donor link, never stock (BR-39), contribution needs, cancel with reason.</summary>
public sealed class PledgeTests
{
    private static readonly Guid Parish = Guid.NewGuid();
    private readonly Guid _officer = Guid.NewGuid();
    private readonly Guid _volunteerId = Guid.NewGuid();
    private readonly FakeScopeStore _scopes = new();
    private readonly FakeCatalogStore _catalog = new();
    private readonly FakeRequirementStore _requirements = new();
    private readonly FakeInventoryStore _inventory;
    private readonly FakeDonorStore _donors = new();
    private readonly FakeDonationStore _store = new();
    private readonly FakeIdentityUserLookup _identity = new();
    private readonly FakeIntegrationEventPublisher _events = new();
    private readonly FakeSupportAppealLookup _appeals = new();
    private readonly Guid _appealId = Guid.NewGuid();
    private readonly WorkAreaScope _area;
    private readonly Material _cable;
    private readonly Material _paint;

    public PledgeTests()
    {
        _inventory = new FakeInventoryStore(_requirements);
        _area = _scopes.Seed(Parish, _officer);
        var category = _catalog.SeedCategory();
        _cable = _catalog.SeedMaterial(category, "CABLE", "Dây điện", "m");
        _paint = _catalog.SeedMaterial(category, "PAINT", "Sơn", "lít");
        _requirements.Add(MaterialRequirement.Create(_area.WorkAreaId, _cable.MaterialId, 50, 0, null, DateTimeOffset.UtcNow));
        _inventory.Append(MaterialTransaction.Post(_area.WorkAreaId, _cable.MaterialId, TransactionType.OpeningStock, 20, DateTimeOffset.UtcNow, _officer, null));
        _identity.Users[_volunteerId] = new Resource.Application.Users.IdentityUser(_volunteerId, "Phêrô Minh", "ACTIVE", "VOLUNTEER", Parish);
        // 03/12/2026: yêu cầu kêu gọi quyên góp đã phát hành của MO cho đúng khu/mùa.
        _appeals.Appeals[_appealId] = new SupportAppealSnapshot(_appealId, _area.SeasonId, _area.WorkAreaId,
            "MATERIAL_DONATION", "PUBLISHED", [new SupportAppealMaterial(_cable.MaterialId, 50)]);
    }

    private FakeCurrentUser Volunteer(Guid? id = null, Guid? parish = null) => new(id ?? _volunteerId, GrottoWorksRoles.Volunteer, parish ?? Parish);

    private FakeCurrentUser Officer(Guid? id = null) => new(id ?? _officer, GrottoWorksRoles.MaterialOfficer, Parish);

    private DonationProjector Projector() => new(_donors, _catalog);

    private PledgeMaterialCommandHandler PledgeMaterial(FakeCurrentUser? user = null)
    {
        var current = user ?? Volunteer();
        return new(new WorkAreaAccess(_scopes, current), _appeals, _requirements, _catalog, new VolunteerDonorResolver(_donors, _identity, current),
            _store, Projector(), _events, current, new FakeUnitOfWork());
    }

    private PledgeMoneyCommandHandler PledgeMoney(FakeCurrentUser? user = null)
    {
        var current = user ?? Volunteer();
        return new(new WorkAreaAccess(_scopes, current), _scopes, new VolunteerDonorResolver(_donors, _identity, current), _store, Projector(), _events, current, new FakeUnitOfWork());
    }

    private CancelPledgeCommandHandler Cancel(FakeCurrentUser user) =>
        new(new MaterialOfficerScope(new WorkAreaAccess(_scopes, user), new ParishWarehouseAccess(_scopes, user), _scopes, user),
            _store, _donors, Projector(), user);

    private ListContributionNeedsQueryHandler Needs(FakeCurrentUser? user = null)
    {
        var current = user ?? Volunteer();
        return new(new WorkAreaAccess(_scopes, current), _scopes, new InventoryReader(_inventory, _catalog), _store);
    }

    private PledgeMaterialCommand Cable(decimal quantity) =>
        new(_area.WorkAreaId, _appealId, [new PledgedMaterialInput(_cable.MaterialId, quantity, null)], "Tuần sau mang tới");

    private static async Task<DomainRuleException> Fails(Func<Task> act) =>
        (await act.Should().ThrowAsync<DomainRuleException>()).Which;

    [Fact]
    public async Task First_pledge_creates_the_volunteer_donor_and_later_ones_reuse_it()
    {
        var first = await PledgeMaterial().HandleAsync(Cable(10));
        var second = await PledgeMoney().HandleAsync(new PledgeMoneyCommand(_area.SeasonId, null, 500_000m, null));

        _donors.Donors.Should().ContainSingle();
        var donor = _donors.Donors.Single();
        donor.UserId.Should().Be(_volunteerId);
        donor.DonorName.Should().Be("Phêrô Minh");
        donor.ParishId.Should().Be(Parish);
        first.DonorId.Should().Be(donor.DonorId);
        second.DonorId.Should().Be(donor.DonorId);
    }

    [Fact]
    public async Task Material_pledge_never_touches_stock()
    {
        var dto = await PledgeMaterial().HandleAsync(Cable(10));

        dto.Status.Should().Be(DonationStatus.Pledged);
        dto.Items.Single().PledgedQuantity.Should().Be(10);
        dto.Items.Single().ReceivedQuantity.Should().Be(0);
        dto.Items.Single().Status.Should().Be(DonationItemStatus.Pledged);
        dto.Receipts.Should().BeEmpty();
        _inventory.Ledger.Should().ContainSingle(t => t.Type == TransactionType.OpeningStock);
        _events.Events.Should().NotContain(e => e.EventType == MaterialShortageChanged.EventType);

        var payload = _events.Events.Single().Payload.Should().BeOfType<ContributionPledged>().Which;
        payload.DonationType.Should().Be("MATERIAL");
        payload.MaterialOfficerUserId.Should().Be(_officer);
        payload.DonorUserId.Should().Be(_volunteerId);
        payload.Items.Should().ContainSingle(line => line.PledgedQuantity == 10);
    }

    [Fact]
    public async Task Money_pledge_keeps_the_amount_as_pledged_not_received()
    {
        var dto = await PledgeMoney().HandleAsync(new PledgeMoneyCommand(_area.SeasonId, _area.WorkAreaId, 1_000_000m, null));

        dto.PledgedAmount!.Amount.Should().Be(1_000_000m);
        dto.ReceivedAmount.Should().BeNull();
        dto.Status.Should().Be(DonationStatus.Pledged);
    }

    [Fact]
    public async Task Pledges_are_for_listed_needs_in_the_own_parish()
    {
        (await Fails(() => PledgeMaterial().HandleAsync(new PledgeMaterialCommand(_area.WorkAreaId, _appealId,
            [new PledgedMaterialInput(_paint.MaterialId, 1, null)], null)))).Code.Should().Be("PLEDGE_MATERIAL_NOT_REQUIRED");
        (await Fails(() => PledgeMaterial().HandleAsync(Cable(0)))).Code.Should().Be("DONATION_PLEDGED_QUANTITY_INVALID");
        (await Fails(() => PledgeMaterial(Volunteer(parish: Guid.NewGuid())).HandleAsync(Cable(1)))).Code.Should().Be("WORK_AREA_NOT_FOUND");
        (await Fails(() => PledgeMoney().HandleAsync(new PledgeMoneyCommand(Guid.NewGuid(), null, 10, null)))).Code.Should().Be("SEASON_NOT_FOUND");
        (await Fails(() => PledgeMoney().HandleAsync(new PledgeMoneyCommand(_area.SeasonId, null, 0, null)))).Code.Should().Be("DONATION_AMOUNT_INVALID");

        var archived = _scopes.Seed(Parish, _officer, seasonStatus: SeasonStatus.Archived);
        (await Fails(() => PledgeMoney().HandleAsync(new PledgeMoneyCommand(archived.SeasonId, null, 10, null)))).Code.Should().Be("SEASON_READ_ONLY");
        _store.Donations.Should().BeEmpty();
        _store.SaveChangesCount.Should().Be(0);
    }

    [Fact]
    public async Task Identity_down_still_accepts_the_pledge_with_a_placeholder_name()
    {
        _identity.Unavailable = true;

        await PledgeMaterial().HandleAsync(Cable(1));

        _donors.Donors.Single().DonorName.Should().Be("Tình nguyện viên");
    }

    [Fact]
    public async Task Contribution_needs_subtract_outstanding_pledges()
    {
        // Required 50, stock 20 → shortage 30; 12 already pledged → 18 still needed.
        await PledgeMaterial().HandleAsync(Cable(12));

        var need = (await Needs().HandleAsync(new MaterialNeedFilter(1, 20, _area.SeasonId))).Items.Should().ContainSingle().Which;

        need.Kind.Should().Be("MATERIAL");
        need.Shortage.Should().Be(30);
        need.PledgedOutstanding.Should().Be(12);
        need.RemainingNeed.Should().Be(18);
    }

    [Fact]
    public async Task Owner_or_officer_cancels_the_outstanding_pledge_with_a_reason()
    {
        var pledge = await PledgeMaterial().HandleAsync(Cable(12));

        (await Fails(() => Cancel(Volunteer()).HandleAsync(new CancelPledgeCommand(pledge.Id, null, " ")))).Code.Should().Be("DONATION_CANCEL_REASON_REQUIRED");
        (await Fails(() => Cancel(Volunteer(Guid.NewGuid())).HandleAsync(new CancelPledgeCommand(pledge.Id, null, "x")))).Code.Should().Be("DONATION_NOT_FOUND");
        (await Fails(() => Cancel(Officer(Guid.NewGuid())).HandleAsync(new CancelPledgeCommand(pledge.Id, null, "x")))).Code.Should().Be("WORK_AREA_SCOPE_DENIED");

        var cancelled = await Cancel(Officer()).HandleAsync(new CancelPledgeCommand(pledge.Id, pledge.Version, "Người tặng đổi ý"));

        cancelled.Status.Should().Be(DonationStatus.Cancelled);
        cancelled.CancelReason.Should().Be("Người tặng đổi ý");
        cancelled.Items.Single().Status.Should().Be(DonationItemStatus.Cancelled);
        (await Needs().HandleAsync(new MaterialNeedFilter(1, 20, _area.SeasonId))).Items.Single().RemainingNeed.Should().Be(30);
        (await Fails(() => Cancel(Volunteer()).HandleAsync(new CancelPledgeCommand(pledge.Id, null, "lần nữa")))).Code.Should().Be("DONATION_INVALID_STATE");
    }

    [Fact]
    public async Task Direct_donations_cannot_be_cancelled()
    {
        var donor = Donor.Create(Parish, null, "Bà Lan", null, null, null, null, _officer, DateTimeOffset.UtcNow);
        _donors.Add(donor);
        var direct = Donation.RecordDirect(donor.DonorId, _area.SeasonId, _area.WorkAreaId, DonationType.Material, null,
            [new ReceivedMaterialInput(_cable.MaterialId, 1, 0, null)], DateTimeOffset.UtcNow, null, _officer, DateTimeOffset.UtcNow);
        _store.Add(direct);

        (await Fails(() => Cancel(Officer()).HandleAsync(new CancelPledgeCommand(direct.DonationId, null, "x")))).Code.Should().Be("DONATION_INVALID_STATE");
    }

    // ── 03/12/2026: quyên góp phải dựa trên YÊU CẦU HỖ TRỢ VẬT TƯ của MO ───────────────────────

    [Fact]
    public async Task Material_pledge_requires_a_support_request()
    {
        var noAppeal = new PledgeMaterialCommand(_area.WorkAreaId, Guid.Empty,
            [new PledgedMaterialInput(_cable.MaterialId, 1, null)], null);

        (await Fails(() => PledgeMaterial().HandleAsync(noAppeal))).Code.Should().Be("PLEDGE_APPEAL_REQUIRED");
        _store.Donations.Should().BeEmpty();
    }

    [Fact]
    public async Task Pledge_is_rejected_when_the_appeal_is_missing_or_not_a_request_for_donations()
    {
        var unknown = new PledgeMaterialCommand(_area.WorkAreaId, Guid.NewGuid(),
            [new PledgedMaterialInput(_cable.MaterialId, 1, null)], null);
        (await Fails(() => PledgeMaterial().HandleAsync(unknown))).Code.Should().Be("PLEDGE_APPEAL_NOT_FOUND");

        var staffing = Guid.NewGuid();
        _appeals.Appeals[staffing] = _appeals.Appeals[_appealId] with { Id = staffing, SupportType = "STAFFING" };
        (await Fails(() => PledgeMaterial().HandleAsync(new PledgeMaterialCommand(_area.WorkAreaId, staffing,
            [new PledgedMaterialInput(_cable.MaterialId, 1, null)], null)))).Code.Should().Be("PLEDGE_APPEAL_TYPE_INVALID");
    }

    [Fact]
    public async Task Pledge_is_rejected_when_the_appeal_is_closed_or_of_another_area()
    {
        var closed = Guid.NewGuid();
        _appeals.Appeals[closed] = _appeals.Appeals[_appealId] with { Id = closed, Status = "CLOSED" };
        (await Fails(() => PledgeMaterial().HandleAsync(new PledgeMaterialCommand(_area.WorkAreaId, closed,
            [new PledgedMaterialInput(_cable.MaterialId, 1, null)], null)))).Code.Should().Be("PLEDGE_APPEAL_NOT_OPEN");

        var otherArea = Guid.NewGuid();
        _appeals.Appeals[otherArea] = _appeals.Appeals[_appealId] with { Id = otherArea, WorkAreaId = Guid.NewGuid() };
        (await Fails(() => PledgeMaterial().HandleAsync(new PledgeMaterialCommand(_area.WorkAreaId, otherArea,
            [new PledgedMaterialInput(_cable.MaterialId, 1, null)], null)))).Code.Should().Be("PLEDGE_APPEAL_SCOPE_MISMATCH");
    }

    [Fact]
    public async Task Pledge_only_lists_materials_of_the_appeal_within_its_quantity()
    {
        var narrow = Guid.NewGuid();
        _appeals.Appeals[narrow] = _appeals.Appeals[_appealId] with { Id = narrow, Materials = [new SupportAppealMaterial(_paint.MaterialId, 5)] };

        _requirements.Add(MaterialRequirement.Create(_area.WorkAreaId, _paint.MaterialId, 5, 0, null, DateTimeOffset.UtcNow));
        (await Fails(() => PledgeMaterial().HandleAsync(new PledgeMaterialCommand(_area.WorkAreaId, narrow,
            [new PledgedMaterialInput(_cable.MaterialId, 1, null)], null)))).Code.Should().Be("PLEDGE_MATERIAL_NOT_IN_APPEAL");
        (await Fails(() => PledgeMaterial().HandleAsync(new PledgeMaterialCommand(_area.WorkAreaId, narrow,
            [new PledgedMaterialInput(_paint.MaterialId, 6, null)], null)))).Code.Should().Be("PLEDGE_QUANTITY_EXCEEDS_APPEAL");

        var ok = await PledgeMaterial().HandleAsync(new PledgeMaterialCommand(_area.WorkAreaId, narrow,
            [new PledgedMaterialInput(_paint.MaterialId, 5, null)], null));
        ok.SupportRequestId.Should().Be(narrow);
        ok.Items.Single().PledgedQuantity.Should().Be(5);
    }

    [Fact]
    public async Task Pledge_accepts_the_appeal_snapshot_even_when_the_contract_uses_raw_enum_names()
    {
        // TaskExecution từng trả `MATERIALDONATION` / `PARTIALLYFULFILLED` (tên enum) — Resource phải đọc được cả hai.
        var raw = Guid.NewGuid();
        _appeals.Appeals[raw] = _appeals.Appeals[_appealId] with
        {
            Id = raw,
            SupportType = "MATERIALDONATION",
            Status = "PARTIALLYFULFILLED",
        };

        var donation = await PledgeMaterial().HandleAsync(new PledgeMaterialCommand(_area.WorkAreaId, raw,
            [new PledgedMaterialInput(_cable.MaterialId, 2, null)], null));

        donation.SupportRequestId.Should().Be(raw);
    }

    [Fact]
    public async Task Pledge_fails_closed_when_the_appeal_cannot_be_verified()
    {
        _appeals.Unavailable = true;

        var error = await Assert.ThrowsAsync<BuildingBlocks.Web.Exceptions.DomainException>(
            () => PledgeMaterial().HandleAsync(Cable(1)));

        error.Code.Should().Be("PLEDGE_APPEAL_UNAVAILABLE");
        error.StatusCode.Should().Be(503);
    }
}

using BuildingBlocks.Security;
using Resource.Application.Inventory;
using Resource.Application.Purchases;
using Resource.Application.Scope;
using Resource.Application.Shortages;
using Resource.Contracts.Events;
using Resource.Domain;
using Resource.Domain.Catalog;
using Resource.Domain.Inventory;
using Resource.Domain.Purchases;
using Resource.Domain.Scope;

namespace Resource.UnitTests.Purchases;

/// <summary>F-RES-09/10/11: buyer records, officer confirms usable delivery, leader approves cost overrun.</summary>
public sealed class PurchaseTests
{
    private static readonly Guid Parish = Guid.NewGuid();
    private readonly Guid _officer = Guid.NewGuid();
    private readonly Guid _buyer = Guid.NewGuid();
    private readonly FakeScopeStore _scopes = new();
    private readonly FakeCatalogStore _catalog = new();
    private readonly FakeRequirementStore _requirements = new();
    private readonly FakeInventoryStore _inventory;
    private readonly FakePurchaseRequestStore _requests = new();
    private readonly FakePurchaseStore _purchases = new();
    private readonly FakeTaskProjectionStore _tasks = new();
    private readonly FakeIntegrationEventPublisher _events = new();
    private readonly FakeFileVerifier _files = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly FakeParishInventoryStore _parishInventory = new();
    private readonly FakeParishDistributionStore _distributions = new();
    private readonly FakeParishStockLock _parishLock = new();
    private readonly FakeIdentityUserLookup _identity = new();
    private readonly WorkAreaScope _area;
    private readonly Guid _leader;
    private readonly Guid _parishUser = Guid.NewGuid();
    private readonly Material _cable;
    private readonly PurchaseRequest _request;
    private readonly TaskProjection _task;

    public PurchaseTests()
    {
        _inventory = new FakeInventoryStore(_requirements);
        _area = _scopes.Seed(Parish, _officer);
        _scopes.AddSeason(SeasonScope.Create(_area.SeasonId, Parish, SeasonStatus.Active, 1, DateTimeOffset.UtcNow));
        _leader = _area.LeaderUserId!.Value;
        _identity.Users[_buyer] = new Resource.Application.Users.IdentityUser(
            _buyer, "Ban hành giáo", "ACTIVE", GrottoWorksRoles.Parish, Parish);
        _cable = _catalog.SeedMaterial(_catalog.SeedCategory(), "CABLE", "Dây điện", "m");
        _requirements.Add(MaterialRequirement.Create(_area.WorkAreaId, _cable.MaterialId, 50, 0, null, DateTimeOffset.UtcNow));

        // Approved request: 50 m estimated at 500,000 VND.
        _request = PurchaseRequest.Create(_area.WorkAreaId, _officer, "Thiếu dây",
            [new PurchaseRequestItemInput(_cable.MaterialId, 50, 500_000m, null, null)], DateTimeOffset.UtcNow);
        _request.Submit(_officer, DateTimeOffset.UtcNow);
        _request.Approve(_leader, null, DateTimeOffset.UtcNow);
        _requests.Add(_request);

        var sync = new PurchaseBuyerSync(_requests);
        _task = TaskProjection.FromSnapshot(new TaskSnapshot(Guid.NewGuid(), _area.WorkAreaId, "Mua dây", ProjectedTaskType.Purchase,
            ProjectedTaskStatus.InProgress, _request.PurchaseRequestId, [_buyer], 1), DateTimeOffset.UtcNow);
        _tasks.Add(_task);
        sync.ApplyAsync(_task, CancellationToken.None).GetAwaiter().GetResult();
    }

    private FakeCurrentUser User(Guid id, string role) => new(id, role, Parish);

    private PurchaseRequestLoader Loader(FakeCurrentUser user) => new(_requests, new WorkAreaAccess(_scopes, user), _catalog, user);

    private PurchaseContext Context(FakeCurrentUser user) => new(_purchases, Loader(user));

    private RecordPurchaseCommandHandler Record(Guid? officer = null)
    {
        var user = User(officer ?? _officer, GrottoWorksRoles.MaterialOfficer);
        return new(Loader(user), _tasks, _purchases, Context(user), new WorkAreaAccess(_scopes, user), _identity, user, _files);
    }

    private ConfirmPurchaseDeliveryCommandHandler Confirm(Guid? officer = null)
    {
        var user = User(officer ?? _officer, GrottoWorksRoles.MaterialOfficer);
        var issuer = new ParishDistributionIssuer(_parishInventory, _distributions, _parishLock, _catalog, _scopes, _events, user);
        return new(Context(user), _purchases, new WorkAreaAccess(_scopes, user), _parishInventory, issuer, _events, user, _unitOfWork);
    }

    private PurchaseReviewCommandHandler Review(Guid userId, string role)
    {
        var user = User(userId, role);
        return new(Context(user), _purchases, new WorkAreaAccess(_scopes, user), new ParishWarehouseAccess(_scopes, user), user);
    }

    private RecordPurchaseCommand Bought(decimal quantity, decimal unitPrice = 10_000m) =>
        new(_request.PurchaseRequestId, "Điện Quang", null,
            [new PurchaseLineInput(_request.Items.Single().PurchaseRequestItemId, quantity, unitPrice, null)], [Guid.NewGuid()]);

    private static ConfirmDeliveryCommand Delivered(PurchaseDto purchase, decimal usable, decimal unusable = 0) =>
        new(purchase.Id, null, [new DeliveryLineInput(purchase.Items.Single().Id, usable, unusable)]);

    private static async Task<DomainRuleException> Fails(Func<Task> act) =>
        (await act.Should().ThrowAsync<DomainRuleException>()).Which;

    [Fact]
    public void Accepted_purchase_task_marks_the_request_buyer_assigned()
    {
        _request.Status.Should().Be(PurchaseRequestStatus.BuyerAssigned);
    }

    [Fact]
    public async Task Officer_records_the_purchase_without_touching_stock()
    {
        var dto = await Record().HandleAsync(Bought(50));

        dto.Status.Should().Be(PurchaseStatus.Submitted);
        dto.TotalCost.Amount.Should().Be(500_000m);
        dto.TaskId.Should().Be(_task.TaskId);
        dto.BuyerUserId.Should().Be(_buyer);
        dto.RecordedBy.Should().Be(_officer);
        dto.CostOverrun.Should().BeFalse();
        _request.Status.Should().Be(PurchaseRequestStatus.Purchased);
        _inventory.Ledger.Should().BeEmpty(); // BR-26
        _parishInventory.Ledger.Should().BeEmpty();
    }

    [Fact]
    public async Task Purchase_without_a_purchase_task_is_recorded_by_the_officer_as_buyer()
    {
        // 02/12/2026: leader khu không còn tạo nhiệm vụ đi mua; MO ghi nhận lần mua không gắn nhiệm vụ.
        _tasks.Tasks.Clear();
        _identity.Users[_officer] = new Resource.Application.Users.IdentityUser(
            _officer, "Thư ký Ban", "ACTIVE", GrottoWorksRoles.MaterialOfficer, Parish);

        var dto = await Record().HandleAsync(Bought(10));

        dto.TaskId.Should().BeNull();
        dto.BuyerUserId.Should().Be(_officer);
        dto.RecordedBy.Should().Be(_officer);
        _request.Status.Should().Be(PurchaseRequestStatus.Purchased);
    }

    [Fact]
    public async Task Only_the_material_officer_of_the_area_records_and_the_buyer_must_be_parish()
    {
        (await Fails(() => Record(Guid.NewGuid()).HandleAsync(Bought(1)))).Code.Should().Be("WORK_AREA_SCOPE_DENIED");
        (await Fails(() => Record().HandleAsync(Bought(1) with { Items = [new PurchaseLineInput(Guid.NewGuid(), 1, 1, null)] })))
            .Code.Should().Be("PURCHASE_REQUEST_ITEM_UNKNOWN");
        (await Fails(() => Record().HandleAsync(Bought(1) with { PurchaseDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(3)) })))
            .Code.Should().Be("PURCHASE_DATE_IN_FUTURE");

        // 26/11/2026 (rev 2): volunteers no longer take purchase tasks; a non-parish assignee is rejected.
        _identity.Users[_buyer] = new Resource.Application.Users.IdentityUser(
            _buyer, "Tình nguyện viên", "ACTIVE", GrottoWorksRoles.Volunteer, Parish);
        (await Fails(() => Record().HandleAsync(Bought(1)))).Code.Should().Be("PURCHASE_BUYER_NOT_PARISH");
    }

    [Fact]
    public async Task Purchase_task_without_a_parish_assignee_uses_the_approving_parish_user_as_buyer()
    {
        _identity.Users[_buyer] = new Resource.Application.Users.IdentityUser(
            _buyer, "Tình nguyện viên", "ACTIVE", GrottoWorksRoles.Volunteer, Parish);
        _identity.Users[_leader] = new Resource.Application.Users.IdentityUser(
            _leader, "Ban hành giáo", "ACTIVE", GrottoWorksRoles.Parish, Parish);

        var dto = await Record().HandleAsync(Bought(10));

        dto.BuyerUserId.Should().Be(_leader);
        dto.RecordedBy.Should().Be(_officer);
    }

    [Fact]
    public async Task Short_delivery_posts_usable_and_keeps_the_request_open_then_completes()
    {
        var first = await Record().HandleAsync(Bought(30));
        var confirmed = await Confirm().HandleAsync(Delivered(first, 28, 2));

        confirmed.Status.Should().Be(PurchaseStatus.Confirmed);
        _request.Status.Should().Be(PurchaseRequestStatus.PartiallyReceived);
        var posted = _parishInventory.Ledger.Single(row => row.Type == TransactionType.PurchaseDelivery);
        posted.Quantity.Should().Be(28);
        posted.ReferenceType.Should().Be(TransactionReferenceType.PurchaseItem);
        _inventory.Ledger.Should().BeEmpty(); // the work area receives stock only after confirming the distribution
        var distribution = _distributions.Distributions.Single();
        distribution.Origin.Should().Be(ParishDistributionOrigin.Purchase);
        distribution.Status.Should().Be(ParishDistributionStatus.InTransit);
        distribution.Items.Single().IssuedQuantity.Should().Be(28);
        var payload = _events.Events.Single(e => e.EventType == PurchaseDeliveryConfirmed.EventType).Payload.Should().BeOfType<PurchaseDeliveryConfirmed>().Which;
        payload.TaskId.Should().Be(_task.TaskId);
        payload.RequestStatus.Should().Be("PARTIALLY_RECEIVED");

        var second = await Record().HandleAsync(Bought(22, 9_000m)); // 300,000 + 198,000 stays within the 500,000 estimate
        await Confirm().HandleAsync(Delivered(second, 22));
        _request.Status.Should().Be(PurchaseRequestStatus.Completed);
        _parishInventory.Ledger.Where(row => row.Type == TransactionType.PurchaseDelivery).Sum(row => row.Quantity).Should().Be(50);
    }

    [Fact]
    public async Task Delivery_stock_and_events_are_written_in_one_unit_of_work()
    {
        // A crash between the ledger commit and the outbox write used to lose purchase.delivery.confirmed,
        // leaving TaskExecution's PURCHASE task open although the stock had arrived.
        var purchase = await Record().HandleAsync(Bought(10));
        var publishedOutside = new List<int>();
        _events.BeforePublish = () => { if (!_unitOfWork.IsActive) publishedOutside.Add(_events.Events.Count); };

        await Confirm().HandleAsync(Delivered(purchase, 10));

        publishedOutside.Should().BeEmpty();
        _unitOfWork.Committed.Should().Be(1);
        _events.Events.Select(e => e.EventType).Should().Contain(PurchaseDeliveryConfirmed.EventType);
    }

    [Fact]
    public async Task Delivery_is_validated_and_confirmed_once_by_the_officer_of_the_area()
    {
        var purchase = await Record().HandleAsync(Bought(10));

        (await Fails(() => Confirm().HandleAsync(Delivered(purchase, 9, 2)))).Code.Should().Be("PURCHASE_DELIVERY_QUANTITY_INVALID");
        (await Fails(() => Confirm(Guid.NewGuid()).HandleAsync(Delivered(purchase, 10)))).Code.Should().Be("WORK_AREA_SCOPE_DENIED");
        await Confirm().HandleAsync(Delivered(purchase, 10));
        (await Fails(() => Confirm().HandleAsync(Delivered(purchase, 10)))).Code.Should().Be("PURCHASE_INVALID_STATE");
    }

    [Fact]
    public async Task Cost_above_the_estimate_needs_the_parish_before_confirmation()
    {
        var purchase = await Record().HandleAsync(Bought(50, 11_000m)); // 550,000 > 500,000

        purchase.CostOverrun.Should().BeTrue();
        (await Fails(() => Confirm().HandleAsync(Delivered(purchase, 50)))).Code.Should().Be("PURCHASE_COST_OVERRUN_NOT_APPROVED");
        (await Fails(() => Review(_officer, GrottoWorksRoles.MaterialOfficer).ApproveCostOverrunAsync(new PurchaseDecisionCommand(purchase.Id, null, null))))
            .Code.Should().Be("PARISH_SCOPE_REQUIRED");

        var approved = await Review(_parishUser, GrottoWorksRoles.Parish)
            .ApproveCostOverrunAsync(new PurchaseDecisionCommand(purchase.Id, null, "Giá tăng"));
        approved.CostOverrunApprovedBy.Should().Be(_parishUser);
        (await Confirm().HandleAsync(Delivered(purchase, 50))).Status.Should().Be(PurchaseStatus.Confirmed);
    }

    [Fact]
    public async Task Overrun_approval_only_when_the_cost_is_above_the_estimate()
    {
        var purchase = await Record().HandleAsync(Bought(10));

        (await Fails(() => Review(_parishUser, GrottoWorksRoles.Parish).ApproveCostOverrunAsync(new PurchaseDecisionCommand(purchase.Id, null, null))))
            .Code.Should().Be("PURCHASE_NO_COST_OVERRUN");
    }

    [Fact]
    public async Task Invalid_receipt_goes_to_needs_info_and_back_with_new_files()
    {
        var purchase = await Record().HandleAsync(Bought(10));

        (await Fails(() => Review(_officer, GrottoWorksRoles.MaterialOfficer).RequestInfoAsync(new PurchaseDecisionCommand(purchase.Id, null, ""))))
            .Code.Should().Be("PURCHASE_INFO_REASON_REQUIRED");
        var needsInfo = await Review(_officer, GrottoWorksRoles.MaterialOfficer).RequestInfoAsync(new PurchaseDecisionCommand(purchase.Id, null, "Hóa đơn mờ"));
        needsInfo.Status.Should().Be(PurchaseStatus.NeedsInfo);
        (await Fails(() => Confirm().HandleAsync(Delivered(purchase, 10)))).Code.Should().Be("PURCHASE_INVALID_STATE");

        var buyer = User(_buyer, GrottoWorksRoles.Parish);
        var resubmitted = await new AttachPurchaseReceiptsCommandHandler(Context(buyer), _purchases, buyer, _files)
            .HandleAsync(new AttachPurchaseReceiptsCommand(purchase.Id, [Guid.NewGuid()]));
        resubmitted.Status.Should().Be(PurchaseStatus.Submitted);
        resubmitted.ReceiptFileIds.Should().HaveCount(2); // the recorded one + the new file
        resubmitted.InfoRequestReason.Should().BeNull();

        var stranger = User(Guid.NewGuid(), GrottoWorksRoles.Volunteer);
        (await Fails(() => new AttachPurchaseReceiptsCommandHandler(Context(stranger), _purchases, stranger, _files)
            .HandleAsync(new AttachPurchaseReceiptsCommand(purchase.Id, [Guid.NewGuid()])))).Code.Should().Be("PURCHASE_NOT_FOUND");
    }

    [Fact]
    public async Task Buyer_sees_the_request_with_its_purchases()
    {
        await Record().HandleAsync(Bought(10));
        var buyer = User(_buyer, GrottoWorksRoles.Volunteer);

        var dto = await new GetPurchaseRequestQueryHandler(Loader(buyer), _tasks, _purchases, buyer).HandleAsync(_request.PurchaseRequestId);

        dto.Purchases.Should().ContainSingle().Which.BuyerUserId.Should().Be(_buyer);
    }

    [Fact]
    public async Task Receipts_must_be_completed_purchase_receipt_uploads_of_the_buyer()
    {
        var receipt = Guid.NewGuid();
        _files.Reject = DomainRuleException.Validation("FILE_NOT_OWNED", "someone else's file");

        var command = Bought(10) with { ReceiptFileIds = [receipt] };
        (await Fails(() => Record().HandleAsync(command))).Code.Should().Be("FILE_NOT_OWNED");

        _purchases.Purchases.Should().BeEmpty();
        var call = _files.Calls.Should().ContainSingle().Subject;
        call.Ids.Should().Equal(receipt);
        (call.Purpose, call.Uploader).Should().Be(("PURCHASE_RECEIPT", _officer));
    }
}

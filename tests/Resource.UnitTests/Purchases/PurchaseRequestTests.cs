using BuildingBlocks.Security;
using Resource.Application.Inventory;
using Resource.Application.Purchases;
using Resource.Application.Scope;
using Resource.Contracts.Events;
using Resource.Domain;
using Resource.Domain.Catalog;
using Resource.Domain.Inventory;
using Resource.Domain.Purchases;
using Resource.Domain.Scope;

namespace Resource.UnitTests.Purchases;

/// <summary>F-RES-06/07: purchase requests — planning, shortage guard, submit, leader approve/reject, history.</summary>
public sealed class PurchaseRequestTests
{
    private static readonly Guid Parish = Guid.NewGuid();
    private readonly Guid _officer = Guid.NewGuid();
    private readonly FakeScopeStore _scopes = new();
    private readonly FakeCatalogStore _catalog = new();
    private readonly FakeRequirementStore _requirements = new();
    private readonly FakeInventoryStore _inventory;
    private readonly FakePurchaseRequestStore _store = new();
    private readonly FakeIntegrationEventPublisher _events = new();
    private readonly WorkAreaScope _area;
    private readonly Guid _leader;
    private readonly Guid _parishUserId = Guid.NewGuid();
    private readonly Material _cable;
    private readonly Material _paint;

    public PurchaseRequestTests()
    {
        _inventory = new FakeInventoryStore(_requirements);
        _area = _scopes.Seed(Parish, _officer);
        _scopes.AddSeason(SeasonScope.Create(_area.SeasonId, Parish, SeasonStatus.Active, 1, DateTimeOffset.UtcNow));
        _leader = _area.LeaderUserId!.Value;
        var category = _catalog.SeedCategory();
        _cable = _catalog.SeedMaterial(category, "CABLE", "Dây điện", "m");
        _paint = _catalog.SeedMaterial(category, "PAINT", "Sơn", "lít");

        // Cable: required 50, 20 in stock → shortage 30. Paint: no requirement → shortage 0.
        _requirements.Add(MaterialRequirement.Create(_area.WorkAreaId, _cable.MaterialId, 50, 0, null, DateTimeOffset.UtcNow));
        _inventory.Append(MaterialTransaction.Post(
            _area.WorkAreaId, _cable.MaterialId, TransactionType.OpeningStock, 20, DateTimeOffset.UtcNow, _officer, null));
    }

    private FakeCurrentUser User(Guid? id = null, string role = GrottoWorksRoles.MaterialOfficer, Guid? parish = null) =>
        new(id ?? _officer, role, parish ?? Parish);

    private FakeCurrentUser Leader(Guid? id = null) => User(id ?? _leader, GrottoWorksRoles.Leader);

    private FakeCurrentUser ParishUser(Guid? id = null) => User(id ?? _parishUserId, GrottoWorksRoles.Parish);

    private WorkAreaAccess Access(ICurrentUser user) => new(_scopes, user);

    private ParishWarehouseAccess ParishAccess(ICurrentUser user) => new(_scopes, user);

    private PurchaseRequestLoader Loader(ICurrentUser user) => new(_store, Access(user), _catalog, user);

    private PurchaseShortageGuard Guard() => new(new InventoryReader(_inventory, _catalog), _store);

    private CreatePurchaseRequestCommandHandler Create(FakeCurrentUser? user = null)
    {
        var current = user ?? User();
        return new(Access(current), _store, _catalog, Guard(), Loader(current), current);
    }

    private UpdatePurchaseRequestCommandHandler Update(FakeCurrentUser? user = null)
    {
        var current = user ?? User();
        return new(Access(current), _store, _catalog, Guard(), Loader(current));
    }

    private SubmitPurchaseRequestCommandHandler Submit(FakeCurrentUser? user = null)
    {
        var current = user ?? User();
        return new(Access(current), _store, Guard(), Loader(current), _events, current);
    }

    private DecidePurchaseRequestCommandHandler Decide(FakeCurrentUser? user = null)
    {
        var current = user ?? ParishUser();
        return new(ParishAccess(current), new CommunityWarehouseAccess(_scopes, current), _store, Loader(current), _events, current);
    }

    private static PurchaseRequestItemInput Line(Material material, decimal quantity, decimal? cost = null, string? overrideReason = null) =>
        new(material.MaterialId, quantity, cost, null, overrideReason);

    private Task<PurchaseRequestDto> Planning(params PurchaseRequestItemInput[] items) =>
        Create().HandleAsync(new CreatePurchaseRequestCommand(_area.WorkAreaId, "Thiếu dây cho hang đá", items));

    private async Task<PurchaseRequestDto> Pending(params PurchaseRequestItemInput[] items)
    {
        var planning = await Planning(items);
        return await Submit().HandleAsync(new PurchaseRequestCommand(planning.Id, planning.Version));
    }

    private static async Task<DomainRuleException> Fails(Func<Task> act) =>
        (await act.Should().ThrowAsync<DomainRuleException>()).Which;

    [Fact]
    public async Task Submission_keeps_business_save_and_outbox_write_inside_one_transaction()
    {
        var request = await Planning(Line(_cable, 30));
        _events.BeforePublish = () => _store.IsInTransaction.Should().BeTrue();
        await Submit().HandleAsync(new PurchaseRequestCommand(request.Id, request.Version));
        _store.TransactionCommits.Should().Be(1);
        _store.IsInTransaction.Should().BeFalse();
        _events.Events.Should().ContainSingle(row => row.EventType == PurchaseRequestSubmitted.EventType);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Both_decisions_write_the_event_before_the_transaction_commits(bool approve)
    {
        var request = await Pending(Line(_cable, 30));
        _events.BeforePublish = () => _store.IsInTransaction.Should().BeTrue();
        var command = new PurchaseRequestCommand(request.Id, request.Version, approve ? null : "Not needed");
        if (approve) await Decide().ApproveAsync(command);
        else await Decide().RejectAsync(command);
        _store.TransactionCommits.Should().Be(2);
        _events.Events.Should().ContainSingle(row => row.EventType == PurchaseRequestDecided.EventType);
    }

    [Fact]
    public async Task Outbox_failure_aborts_the_command_without_committing_the_transaction()
    {
        var request = await Planning(Line(_cable, 30));
        _events.BeforePublish = () => throw new TimeoutException("Simulated outbox storage failure");
        Func<Task> submit = () => Submit().HandleAsync(new PurchaseRequestCommand(request.Id, request.Version));
        await submit.Should().ThrowAsync<TimeoutException>();
        _store.TransactionCommits.Should().Be(0);
        _store.TransactionFailures.Should().Be(1);
        _store.IsInTransaction.Should().BeFalse();
    }

    [Fact]
    public async Task Officer_creates_a_planning_request_with_estimated_total()
    {
        var dto = await Planning(Line(_cable, 30, 450_000m));

        dto.Status.Should().Be(PurchaseRequestStatus.Planning);
        dto.RequestedBy.Should().Be(_officer);
        dto.SeasonId.Should().Be(_area.SeasonId);
        dto.EstimatedTotal.Should().Be(new MoneyDto(450_000m, "VND"));
        dto.Items.Select(item => item.MaterialCode).Should().Equal("CABLE");
        dto.Items[0].Unit.Should().Be("m");
        _store.History.Should().ContainSingle(change => change.FromStatus == null && change.ToStatus == PurchaseRequestStatus.Planning);
        _events.Events.Should().BeEmpty();
    }

    [Fact]
    public async Task A_planning_request_may_start_without_lines_or_reason()
    {
        var dto = await Create().HandleAsync(new CreatePurchaseRequestCommand(_area.WorkAreaId, null, []));

        dto.Items.Should().BeEmpty();
        dto.EstimatedTotal.Amount.Should().Be(0);
    }

    [Theory]
    [InlineData(0, null, "PURCHASE_ITEM_QUANTITY_INVALID")]
    [InlineData(1.001, null, "PURCHASE_ITEM_QUANTITY_INVALID")]
    [InlineData(1, -1.0, "PURCHASE_ITEM_COST_INVALID")]
    [InlineData(1, 0.001, "PURCHASE_ITEM_COST_INVALID")]
    public async Task Lines_are_validated(decimal quantity, double? cost, string code)
    {
        (await Fails(() => Planning(Line(_cable, quantity, (decimal?)cost)))).Code.Should().Be(code);
    }

    [Fact]
    public async Task A_material_appears_once_and_must_be_active()
    {
        (await Fails(() => Planning(Line(_cable, 1), Line(_cable, 2)))).Code.Should().Be("PURCHASE_REQUEST_DUPLICATE_MATERIAL");

        (await Fails(() => Planning(new PurchaseRequestItemInput(Guid.NewGuid(), 1, null, null, "x")))).Code.Should().Be("MATERIAL_UNKNOWN");

        _cable.Update(null, null, null, CatalogStatus.Inactive, isReferenced: true);
        (await Fails(() => Planning(Line(_cable, 1)))).Code.Should().Be("MATERIAL_INACTIVE");
    }

    [Fact]
    public async Task Only_the_assigned_officer_of_a_writable_season()
    {
        (await Fails(() => Create(User(Guid.NewGuid())).HandleAsync(
            new CreatePurchaseRequestCommand(_area.WorkAreaId, null, [])))).Code.Should().Be("WORK_AREA_SCOPE_DENIED");

        (await Fails(() => Create(User(parish: Guid.NewGuid())).HandleAsync(
            new CreatePurchaseRequestCommand(_area.WorkAreaId, null, [])))).Kind.Should().Be(DomainErrorKind.NotFound);

        var archived = _scopes.Seed(Parish, _officer, seasonStatus: SeasonStatus.Archived);
        (await Fails(() => Create().HandleAsync(new CreatePurchaseRequestCommand(archived.WorkAreaId, null, []))))
            .Code.Should().Be("SEASON_READ_ONLY");
    }

    [Fact]
    public async Task Lines_are_limited_to_materials_that_are_actually_short()
    {
        (await Planning(Line(_cable, 30))).Items.Should().ContainSingle();

        (await Fails(() => Planning(Line(_cable, 30.5m)))).Code.Should().Be("PURCHASE_EXCEEDS_SHORTAGE");

        // 26/11/2026: paint has no shortage → no supplementary-supply request at all, override cannot bypass it.
        (await Fails(() => Planning(Line(_paint, 1)))).Code.Should().Be("PURCHASE_NO_SHORTAGE");
        (await Fails(() => Planning(Line(_paint, 1, overrideReason: "Dự phòng hư hỏng")))).Code.Should().Be("PURCHASE_NO_SHORTAGE");
    }

    [Fact]
    public async Task Open_requests_already_cover_part_of_the_shortage()
    {
        await Pending(Line(_cable, 20));

        // 30 short, 20 already asked for and waiting for approval → only 10 left.
        (await Fails(() => Planning(Line(_cable, 15)))).Code.Should().Be("PURCHASE_EXCEEDS_SHORTAGE");
        (await Planning(Line(_cable, 10))).Items.Should().ContainSingle();
    }

    [Fact]
    public async Task Planning_and_rejected_requests_do_not_reserve_the_shortage()
    {
        await Planning(Line(_cable, 30));
        var rejected = await Pending(Line(_cable, 30));
        await Decide().RejectAsync(new PurchaseRequestCommand(rejected.Id, rejected.Version, "Đã có người tặng"));

        (await Planning(Line(_cable, 30))).Items.Should().ContainSingle();
    }

    [Fact]
    public async Task Submit_needs_lines_and_a_reason_then_notifies_the_leader()
    {
        var empty = await Create().HandleAsync(new CreatePurchaseRequestCommand(_area.WorkAreaId, "Lý do", []));
        (await Fails(() => Submit().HandleAsync(new PurchaseRequestCommand(empty.Id, null)))).Code.Should().Be("PURCHASE_REQUEST_ITEMS_REQUIRED");

        var noReason = await Create().HandleAsync(new CreatePurchaseRequestCommand(_area.WorkAreaId, "  ", [Line(_cable, 5)]));
        (await Fails(() => Submit().HandleAsync(new PurchaseRequestCommand(noReason.Id, null)))).Code.Should().Be("PURCHASE_REQUEST_REASON_REQUIRED");

        var submitted = await Pending(Line(_cable, 5, 75_000m));

        submitted.Status.Should().Be(PurchaseRequestStatus.PendingApproval);
        var published = _events.Events.Should().ContainSingle().Which;
        published.EventType.Should().Be("purchase.request.submitted");
        published.AggregateId.Should().Be(submitted.Id);
        var payload = published.Payload.Should().BeOfType<PurchaseRequestSubmitted>().Which;
        payload.LeaderUserId.Should().Be(_leader);
        payload.ParishId.Should().Be(Parish);
        payload.EstimatedTotal.Should().Be(75_000m);
        payload.Items.Should().ContainSingle(line => line.MaterialId == _cable.MaterialId && line.RequestedQuantity == 5);
    }

    [Fact]
    public async Task Submit_rechecks_the_shortage_against_current_stock()
    {
        var planning = await Planning(Line(_cable, 30));
        _inventory.Append(MaterialTransaction.Post(
            _area.WorkAreaId, _cable.MaterialId, TransactionType.DonationReceipt, 10, DateTimeOffset.UtcNow, _officer, null,
            TransactionReferenceType.DonationReceiptItem, Guid.NewGuid()));

        (await Fails(() => Submit().HandleAsync(new PurchaseRequestCommand(planning.Id, null)))).Code.Should().Be("PURCHASE_EXCEEDS_SHORTAGE");
    }

    [Fact]
    public async Task Only_planning_requests_are_edited_or_submitted()
    {
        var pending = await Pending(Line(_cable, 5));

        (await Fails(() => Submit().HandleAsync(new PurchaseRequestCommand(pending.Id, null)))).Code.Should().Be("PURCHASE_REQUEST_INVALID_STATE");
        (await Fails(() => Update().HandleAsync(new UpdatePurchaseRequestCommand(pending.Id, null, "Khác", null))))
            .Code.Should().Be("PURCHASE_REQUEST_INVALID_STATE");
    }

    [Fact]
    public async Task Update_replaces_lines_and_clears_an_empty_reason()
    {
        var planning = await Planning(Line(_cable, 5));

        var updated = await Update().HandleAsync(
            new UpdatePurchaseRequestCommand(planning.Id, planning.Version, "", [Line(_cable, 8, 100m)]));

        updated.Reason.Should().BeNull();
        updated.Items.Should().ContainSingle();
        updated.Items.Single(item => item.MaterialId == _cable.MaterialId).RequestedQuantity.Should().Be(8);
        updated.EstimatedTotal.Amount.Should().Be(100m);
    }

    [Fact]
    public async Task Stale_version_is_rejected()
    {
        var planning = await Planning(Line(_cable, 5));

        var failure = await Fails(() => Update().HandleAsync(new UpdatePurchaseRequestCommand(planning.Id, planning.Version + 1, "x", null)));

        failure.Code.Should().Be("PURCHASE_REQUEST_VERSION_MISMATCH");
        failure.Kind.Should().Be(DomainErrorKind.PreconditionFailed);
    }

    [Fact]
    public async Task Parish_approves_and_Task_is_told()
    {
        var pending = await Pending(Line(_cable, 5));
        _events.Events.Clear();

        var approved = await Decide().ApproveAsync(new PurchaseRequestCommand(pending.Id, pending.Version, " Đồng ý "));

        approved.Status.Should().Be(PurchaseRequestStatus.Approved);
        approved.ApprovedBy.Should().Be(_parishUserId);
        approved.ApprovedAt.Should().NotBeNull();
        approved.DecisionNote.Should().Be("Đồng ý");
        var payload = _events.Events.Should().ContainSingle(e => e.EventType == "purchase.request.decided")
            .Which.Payload.Should().BeOfType<PurchaseRequestDecided>().Which;
        payload.Decision.Should().Be("APPROVED");
        payload.DecidedByUserId.Should().Be(_parishUserId);
        payload.WorkAreaId.Should().Be(_area.WorkAreaId);
    }

    [Fact]
    public async Task Leader_cannot_decide_and_a_planning_request_cannot_be_approved()
    {
        var pending = await Pending(Line(_cable, 5));
        (await Fails(() => Decide(Leader(Guid.NewGuid())).ApproveAsync(new PurchaseRequestCommand(pending.Id, null))))
            .Code.Should().Be("PURCHASE_APPROVAL_SCOPE_DENIED");

        var planning = await Planning(Line(_cable, 5));
        (await Fails(() => Decide().ApproveAsync(new PurchaseRequestCommand(planning.Id, null)))).Code.Should().Be("PURCHASE_REQUEST_INVALID_STATE");

        await Decide().ApproveAsync(new PurchaseRequestCommand(pending.Id, null));
        (await Fails(() => Decide().RejectAsync(new PurchaseRequestCommand(pending.Id, null, "Muộn"))))
            .Code.Should().Be("PURCHASE_REQUEST_INVALID_STATE");
    }

    [Fact]
    public async Task The_requester_cannot_decide_their_own_request()
    {
        // P2-12: cùng một người vừa lập vừa duyệt thì mất kiểm soát nội bộ.
        var pending = await Pending(Line(_cable, 5));

        // A parish account that happens to be the same person who raised the request.
        (await Fails(() => Decide(ParishUser(_officer)).ApproveAsync(new PurchaseRequestCommand(pending.Id, null))))
            .Code.Should().Be("PURCHASE_SELF_APPROVAL_DENIED");
        (await Fails(() => Decide(ParishUser(_officer)).RejectAsync(new PurchaseRequestCommand(pending.Id, null, "Tự từ chối"))))
            .Code.Should().Be("PURCHASE_SELF_APPROVAL_DENIED");

        var stillPending = await Decide().ApproveAsync(new PurchaseRequestCommand(pending.Id, null));
        stillPending.Status.Should().Be(PurchaseRequestStatus.Approved);
    }

    [Fact]
    public async Task Rejection_needs_a_reason()
    {
        var pending = await Pending(Line(_cable, 5));

        (await Fails(() => Decide().RejectAsync(new PurchaseRequestCommand(pending.Id, null, "   "))))
            .Code.Should().Be("PURCHASE_REQUEST_REJECT_REASON_REQUIRED");

        var rejected = await Decide().RejectAsync(new PurchaseRequestCommand(pending.Id, null, "Vượt ngân sách"));

        rejected.Status.Should().Be(PurchaseRequestStatus.Rejected);
        rejected.ApprovedBy.Should().Be(_parishUserId);
        rejected.RejectedAt.Should().NotBeNull();
        rejected.DecisionNote.Should().Be("Vượt ngân sách");
        _events.Events.Last().Payload.Should().BeOfType<PurchaseRequestDecided>().Which.Decision.Should().Be("REJECTED");
    }

    [Fact]
    public async Task History_lists_every_transition_in_order()
    {
        var pending = await Pending(Line(_cable, 5));
        await Decide().ApproveAsync(new PurchaseRequestCommand(pending.Id, null, "OK"));

        var history = await new GetPurchaseRequestHistoryQueryHandler(Loader(Leader()), _store).HandleAsync(pending.Id);

        history.Select(change => change.ToStatus).Should().Equal(
            PurchaseRequestStatus.Planning, PurchaseRequestStatus.PendingApproval, PurchaseRequestStatus.Approved);
        history[0].FromStatus.Should().BeNull();
        history[1].ChangedBy.Should().Be(_officer);
        history[2].ChangedBy.Should().Be(_parishUserId);
        history[2].Note.Should().Be("OK");
    }

    [Fact]
    public async Task Reads_are_limited_to_the_parish_and_hidden_from_volunteers_who_are_not_buyers()
    {
        var planning = await Planning(Line(_cable, 5));

        var parishUser = User(Guid.NewGuid(), GrottoWorksRoles.Parish);
        (await new GetPurchaseRequestQueryHandler(Loader(parishUser), new FakeTaskProjectionStore(), new FakePurchaseStore(), parishUser).HandleAsync(planning.Id)).Id.Should().Be(planning.Id);

        var outsider = User(Guid.NewGuid(), GrottoWorksRoles.Parish, Guid.NewGuid());
        (await Fails(() => new GetPurchaseRequestQueryHandler(Loader(outsider), new FakeTaskProjectionStore(), new FakePurchaseStore(), outsider).HandleAsync(planning.Id)))
            .Code.Should().Be("PURCHASE_REQUEST_NOT_FOUND");

        var volunteer = User(Guid.NewGuid(), GrottoWorksRoles.Volunteer);
        var tasks = new FakeTaskProjectionStore();
        var detail = new GetPurchaseRequestQueryHandler(Loader(volunteer), tasks, new FakePurchaseStore(), volunteer);
        (await Fails(() => detail.HandleAsync(planning.Id))).Code.Should().Be("PURCHASE_REQUEST_NOT_FOUND");

        tasks.Add(TaskProjection.FromSnapshot(
            new TaskSnapshot(Guid.NewGuid(), _area.WorkAreaId, "Mua dây", ProjectedTaskType.Purchase,
                ProjectedTaskStatus.InProgress, planning.Id, [volunteer.UserId], 1), DateTimeOffset.UtcNow));
        (await detail.HandleAsync(planning.Id)).Id.Should().Be(planning.Id);
    }

    [Fact]
    public async Task List_filters_by_status_within_the_parish()
    {
        await Planning(Line(_cable, 5));
        var pending = await Pending(Line(_cable, 5));
        var otherParish = _scopes.Seed(Guid.NewGuid(), _officer);
        _store.Add(PurchaseRequest.Create(otherParish.WorkAreaId, _officer, "x", [], DateTimeOffset.UtcNow));

        var leader = Leader();
        var handler = new ListPurchaseRequestsQueryHandler(Access(leader), _scopes, _store, Loader(leader));

        var all = await handler.HandleAsync(new PurchaseRequestFilter(1, 20, null, null, null, true));
        all.TotalItems.Should().Be(2);

        var waiting = await handler.HandleAsync(new PurchaseRequestFilter(1, 20, null, _area.WorkAreaId, PurchaseRequestStatus.PendingApproval, true));
        waiting.Items.Should().ContainSingle().Which.Id.Should().Be(pending.Id);
    }

    [Theory]
    [InlineData(GrottoWorksRoles.Leader)]
    [InlineData(GrottoWorksRoles.MaterialOfficer)]
    [InlineData(GrottoWorksRoles.Parish)]
    public async Task Purchase_reads_respect_the_callers_work_area_scope(string role)
    {
        var own = await Planning(Line(_cable, 5));
        var otherArea = _scopes.Seed(Parish, Guid.NewGuid(), _area.SeasonId);
        var other = PurchaseRequest.Create(otherArea.WorkAreaId, otherArea.MaterialOfficerUserId!.Value,
            "Khu vực khác", [], DateTimeOffset.UtcNow.AddMinutes(1));
        _store.Add(other);
        await _store.SaveChangesAsync();

        var user = role == GrottoWorksRoles.Leader ? Leader() : User(role: role);
        var loader = Loader(user);
        var list = new ListPurchaseRequestsQueryHandler(Access(user), _scopes, _store, loader);
        var detail = new GetPurchaseRequestQueryHandler(loader, new FakeTaskProjectionStore(), new FakePurchaseStore(), user);
        var history = new GetPurchaseRequestHistoryQueryHandler(loader, _store);
        var filter = new PurchaseRequestFilter(1, 1, _area.SeasonId, null, null, true);

        (await detail.HandleAsync(own.Id)).Id.Should().Be(own.Id);
        (await history.HandleAsync(own.Id)).Should().ContainSingle();
        var page = await list.HandleAsync(filter);
        var filtered = await list.HandleAsync(filter with { WorkAreaId = otherArea.WorkAreaId });

        if (role == GrottoWorksRoles.Parish)
        {
            page.TotalItems.Should().Be(2);
            page.Items.Should().ContainSingle().Which.Id.Should().Be(other.PurchaseRequestId);
            filtered.TotalItems.Should().Be(1);
            (await detail.HandleAsync(other.PurchaseRequestId)).Id.Should().Be(other.PurchaseRequestId);
            (await history.HandleAsync(other.PurchaseRequestId)).Should().ContainSingle();
            return;
        }

        page.TotalItems.Should().Be(1);
        page.Items.Should().ContainSingle().Which.Id.Should().Be(own.Id);
        filtered.TotalItems.Should().Be(0);
        filtered.Items.Should().BeEmpty();
        var detailError = await Fails(() => detail.HandleAsync(other.PurchaseRequestId));
        detailError.Kind.Should().Be(DomainErrorKind.NotFound);
        detailError.Code.Should().Be("PURCHASE_REQUEST_NOT_FOUND");
        var historyError = await Fails(() => history.HandleAsync(other.PurchaseRequestId));
        historyError.Kind.Should().Be(DomainErrorKind.NotFound);
        historyError.Code.Should().Be("PURCHASE_REQUEST_NOT_FOUND");
    }

    [Theory]
    [InlineData(GrottoWorksRoles.Leader)]
    [InlineData(GrottoWorksRoles.MaterialOfficer)]
    public async Task New_assignment_snapshot_transfers_read_access(string role)
    {
        var request = await Planning(Line(_cable, 5));
        var previous = role == GrottoWorksRoles.Leader ? Leader() : User();
        var replacement = User(Guid.NewGuid(), role);
        var snapshot = new WorkAreaSnapshot(_area.WorkAreaId, _area.SeasonId, Parish, _area.Name,
            _area.Status, _area.SeasonStatus, _area.CommunityId,
            role == GrottoWorksRoles.Leader ? replacement.UserId : _leader,
            role == GrottoWorksRoles.MaterialOfficer ? replacement.UserId : _officer,
            _area.SourceVersion + 1);

        _area.Apply(snapshot, DateTimeOffset.UtcNow).Should().BeTrue();

        var previousHistory = new GetPurchaseRequestHistoryQueryHandler(Loader(previous), _store);
        var replacementHistory = new GetPurchaseRequestHistoryQueryHandler(Loader(replacement), _store);
        (await Fails(() => previousHistory.HandleAsync(request.Id))).Code.Should().Be("PURCHASE_REQUEST_NOT_FOUND");
        (await replacementHistory.HandleAsync(request.Id)).Should().ContainSingle();
    }

    private void TransferToCommunity(Guid communityId)
    {
        _area.Apply(new WorkAreaSnapshot(_area.WorkAreaId, _area.SeasonId, Parish, _area.Name,
            WorkAreaStatus.InProgress, SeasonStatus.Active, communityId, _leader, _officer, 50), DateTimeOffset.UtcNow);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Owning_community_can_read_history_and_decide_its_request(bool approve)
    {
        var community = Guid.NewGuid();
        TransferToCommunity(community);
        var pending = await Pending(Line(_cable, 5));
        var manager = new FakeCurrentUser(Guid.NewGuid(), GrottoWorksRoles.Community, Parish, community);
        var loader = Loader(manager);
        var list = await new ListPurchaseRequestsQueryHandler(Access(manager), _scopes, _store, loader)
            .HandleAsync(new(1, 100, _area.SeasonId, null, null, true));
        list.Items.Should().ContainSingle().Which.CommunityId.Should().Be(community);
        (await new GetPurchaseRequestHistoryQueryHandler(loader, _store).HandleAsync(pending.Id)).Should().NotBeEmpty();
        var decided = approve
            ? await Decide(manager).ApproveAsync(new(pending.Id, pending.Version))
            : await Decide(manager).RejectAsync(new(pending.Id, pending.Version, "Không cần bổ sung"));
        decided.Status.Should().Be(approve ? PurchaseRequestStatus.Approved : PurchaseRequestStatus.Rejected);
        decided.ApprovedBy.Should().Be(manager.UserId);
        _events.Events.First(e => e.EventType == PurchaseRequestSubmitted.EventType).Payload
            .Should().BeOfType<PurchaseRequestSubmitted>().Which.CommunityId.Should().Be(community);
    }

    [Theory]
    [InlineData(GrottoWorksRoles.Parish)]
    [InlineData(GrottoWorksRoles.Community)]
    public async Task Committee_cannot_read_or_decide_another_community_request(string role)
    {
        TransferToCommunity(Guid.NewGuid());
        var pending = await Pending(Line(_cable, 5));
        var outsider = new FakeCurrentUser(Guid.NewGuid(), role, Parish, role == GrottoWorksRoles.Community ? Guid.NewGuid() : null);
        var loader = Loader(outsider);
        (await new ListPurchaseRequestsQueryHandler(Access(outsider), _scopes, _store, loader)
            .HandleAsync(new(1, 100, _area.SeasonId, null, null, true))).Items.Should().BeEmpty();
        (await Fails(() => loader.ForReadAsync(pending.Id, default))).Code.Should().Be("PURCHASE_REQUEST_NOT_FOUND");
        (await Fails(() => new GetPurchaseRequestHistoryQueryHandler(loader, _store).HandleAsync(pending.Id)))
            .Code.Should().Be("PURCHASE_REQUEST_NOT_FOUND");
        (await Fails(() => Decide(outsider).ApproveAsync(new(pending.Id, null)))).Code.Should().Be("PURCHASE_REQUEST_NOT_FOUND");
        (await Fails(() => Decide(outsider).RejectAsync(new(pending.Id, null, "Không")))).Code.Should().Be("PURCHASE_REQUEST_NOT_FOUND");
        _store.Requests.Single().Status.Should().Be(PurchaseRequestStatus.PendingApproval);
    }

    [Fact]
    public async Task Current_community_owner_decides_after_a_work_area_transfer()
    {
        var pending = await Pending(Line(_cable, 5));
        var community = Guid.NewGuid();
        TransferToCommunity(community);
        (await Fails(() => Decide().ApproveAsync(new(pending.Id, null)))).Code.Should().Be("PURCHASE_REQUEST_NOT_FOUND");
        var manager = new FakeCurrentUser(Guid.NewGuid(), GrottoWorksRoles.Community, Parish, community);
        (await Decide(manager).ApproveAsync(new(pending.Id, null))).Status.Should().Be(PurchaseRequestStatus.Approved);
    }

    [Fact]
    public async Task Community_cannot_decide_parish_requests_or_self_approve_or_decide_closed_season()
    {
        var pending = await Pending(Line(_cable, 5));
        var community = Guid.NewGuid();
        var manager = new FakeCurrentUser(Guid.NewGuid(), GrottoWorksRoles.Community, Parish, community);
        (await Fails(() => Decide(manager).ApproveAsync(new(pending.Id, null)))).Code.Should().Be("PURCHASE_REQUEST_NOT_FOUND");
        TransferToCommunity(community);
        var requester = new FakeCurrentUser(_officer, GrottoWorksRoles.Community, Parish, community);
        (await Fails(() => Decide(requester).ApproveAsync(new(pending.Id, null)))).Code.Should().Be("PURCHASE_SELF_APPROVAL_DENIED");
        _area.ApplySeasonStatus(SeasonStatus.Completed, DateTimeOffset.UtcNow);
        (await Fails(() => Decide(manager).ApproveAsync(new(pending.Id, null)))).Code.Should().Be("SEASON_CLOSED");
    }

    private CancelPurchaseRequestCommandHandler Cancel(FakeCurrentUser? user = null)
    {
        var current = user ?? User();
        return new(_events, Access(current), _store, Loader(current), current);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Assigned_MO_can_cancel_planning_or_pending_requests_and_free_requested_quantity(bool pending)
    {
        var dto = pending ? await Pending(Line(_cable, 20)) : await Planning(Line(_cable, 20));
        var cancelled = await Cancel().HandleAsync(new(dto.Id, dto.Version));
        cancelled.Status.Should().Be(PurchaseRequestStatus.Cancelled);
        var history = await new GetPurchaseRequestHistoryQueryHandler(Loader(User()), _store).HandleAsync(dto.Id);
        history.Last().ToStatus.Should().Be(PurchaseRequestStatus.Cancelled);
        history.Last().ChangedBy.Should().Be(_officer);
        (await _store.GetOpenRequestedQuantitiesAsync(_area.WorkAreaId, Guid.Empty)).Should().BeEmpty();
        (await Planning(Line(_cable, 30))).Status.Should().Be(PurchaseRequestStatus.Planning);
    }

    [Theory]
    [InlineData(PurchaseRequestStatus.Approved)]
    [InlineData(PurchaseRequestStatus.BuyerAssigned)]
    [InlineData(PurchaseRequestStatus.Purchased)]
    [InlineData(PurchaseRequestStatus.PartiallyReceived)]
    [InlineData(PurchaseRequestStatus.Completed)]
    [InlineData(PurchaseRequestStatus.Rejected)]
    [InlineData(PurchaseRequestStatus.Cancelled)]
    public async Task Cancel_rejects_any_request_after_a_decision_or_previous_cancellation(PurchaseRequestStatus status)
    {
        var dto = await Pending(Line(_cable, 5));
        var request = _store.Requests.Single();
        var now = DateTimeOffset.UtcNow;
        if (status == PurchaseRequestStatus.Rejected) request.Reject(_parishUserId, "Không", now);
        else if (status == PurchaseRequestStatus.Cancelled) request.Cancel(_officer, now);
        else
        {
            request.Approve(_parishUserId, null, now);
            if (status == PurchaseRequestStatus.BuyerAssigned) request.MarkBuyerAssigned(Guid.NewGuid(), now);
            if (status is PurchaseRequestStatus.Purchased or PurchaseRequestStatus.PartiallyReceived or PurchaseRequestStatus.Completed)
                request.MarkPurchased(Guid.NewGuid(), now);
            if (status is PurchaseRequestStatus.PartiallyReceived or PurchaseRequestStatus.Completed)
                request.MarkDelivered(request.Items.ToDictionary(i => i.PurchaseRequestItemId,
                    i => status == PurchaseRequestStatus.Completed ? i.RequestedQuantity : 0), _officer, now);
        }
        var failure = await Fails(() => Cancel().HandleAsync(new(dto.Id, null)));
        failure.Code.Should().Be("PURCHASE_REQUEST_INVALID_STATE");
        request.Status.Should().Be(status);
    }

    [Theory]
    [InlineData(GrottoWorksRoles.Parish)]
    [InlineData(GrottoWorksRoles.Community)]
    [InlineData(GrottoWorksRoles.Leader)]
    [InlineData(GrottoWorksRoles.Volunteer)]
    [InlineData(GrottoWorksRoles.Admin)]
    public async Task Other_roles_cannot_cancel_requests_even_with_the_assigned_MO_user_id(string role)
    {
        var dto = await Pending(Line(_cable, 5));
        (await Fails(() => Cancel(User(_officer, role)).HandleAsync(new(dto.Id, null))))
            .Code.Should().Be("WORK_AREA_SCOPE_DENIED");
        _store.Requests.Single().Status.Should().Be(PurchaseRequestStatus.PendingApproval);
    }

    [Fact]
    public async Task Cancellation_enforces_assigned_area_version_and_open_season()
    {
        var dto = await Pending(Line(_cable, 5));
        (await Fails(() => Cancel(User(Guid.NewGuid())).HandleAsync(new(dto.Id, null)))).Code.Should().Be("WORK_AREA_SCOPE_DENIED");
        (await Fails(() => Cancel().HandleAsync(new(dto.Id, dto.Version + 1)))).Code.Should().Be("PURCHASE_REQUEST_VERSION_MISMATCH");
        _area.ApplySeasonStatus(SeasonStatus.Completed, DateTimeOffset.UtcNow);
        (await Fails(() => Cancel().HandleAsync(new(dto.Id, null)))).Code.Should().Be("SEASON_CLOSED");
        _area.ApplySeasonStatus(SeasonStatus.Archived, DateTimeOffset.UtcNow);
        (await Fails(() => Cancel().HandleAsync(new(dto.Id, null)))).Code.Should().Be("SEASON_READ_ONLY");
        _store.Requests.Single().Status.Should().Be(PurchaseRequestStatus.PendingApproval);
    }
}

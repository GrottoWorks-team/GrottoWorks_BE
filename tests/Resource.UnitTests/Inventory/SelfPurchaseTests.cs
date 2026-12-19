using BuildingBlocks.Security;
using Resource.Application.Files;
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
/// 26/11/2026: volunteers never take a purchase task. When a task runs out of materials mid-way they may buy
/// the goods themselves, but ONLY for less than 500,000 VND and with an invoice photo attached
/// (<c>POST /tasks/{taskId}/emergency-purchases</c>). Larger shortages go through MO -> supplementary supply.
/// </summary>
public sealed class SelfPurchaseTests
{
    private static readonly Guid Parish = Guid.NewGuid();
    private readonly Guid _officer = Guid.NewGuid();
    private readonly Guid _volunteer = Guid.NewGuid();
    private readonly FakeScopeStore _scopes = new();
    private readonly FakeCatalogStore _catalog = new();
    private readonly FakeRequirementStore _requirements = new();
    private readonly FakeInventoryStore _inventory;
    private readonly FakeTaskProjectionStore _tasks = new();
    private readonly FakeSelfPurchaseStore _receipts = new();
    private readonly FakeIntegrationEventPublisher _events = new();
    private readonly FakeFileVerifier _files = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly WorkAreaScope _area;
    private readonly Material _cable;
    private readonly TaskProjection _task;

    public SelfPurchaseTests()
    {
        _inventory = new FakeInventoryStore(_requirements);
        _area = _scopes.Seed(Parish, _officer);
        _scopes.AddSeason(SeasonScope.Create(_area.SeasonId, Parish, SeasonStatus.Active, 1, DateTimeOffset.UtcNow));
        _cable = _catalog.SeedMaterial(_catalog.SeedCategory(), "CABLE", "Dây điện", "m");
        _requirements.Add(MaterialRequirement.Create(_area.WorkAreaId, _cable.MaterialId, 50, 0, null, DateTimeOffset.UtcNow));
        _task = _tasks.Seed(_area.WorkAreaId, ProjectedTaskStatus.InProgress, _volunteer);
    }

    private RecordEmergencyPurchaseCommandHandler Handler(Guid userId) =>
        new(new WorkAreaAccess(_scopes, Current(userId)), _tasks, _catalog, _receipts, _files, Current(userId), _unitOfWork);

    private static FakeCurrentUser Current(Guid userId) => new(userId, GrottoWorksRoles.Volunteer, Parish);

    private RecordEmergencyPurchaseCommand Bought(decimal quantity = 2, decimal unitPrice = 50_000m, int invoices = 1) =>
        new(_task.TaskId, "Trần Văn Tình nguyện", "Điện Quang", null,
            [new SelfPurchaseLineInput(_cable.MaterialId, quantity, unitPrice)],
            [.. Enumerable.Range(0, invoices).Select(_ => Guid.NewGuid())], "Thiếu dây giữa buổi");

    private static async Task<DomainRuleException> Fails(Func<Task> act) =>
        (await act.Should().ThrowAsync<DomainRuleException>()).Which;

    [Fact]
    public async Task Only_a_volunteer_assigned_to_the_task_records_the_emergency_purchase()
    {
        (await Fails(() => Handler(Guid.NewGuid()).HandleAsync(Bought()))).Code
            .Should().Be("EMERGENCY_PURCHASE_NOT_ASSIGNEE");
        (await Fails(() => Handler(_volunteer).HandleAsync(Bought() with { TaskId = Guid.NewGuid() }))).Code
            .Should().Be("TASK_NOT_FOUND");
    }

    [Fact]
    public async Task Purchase_can_only_be_recorded_while_the_task_is_in_progress()
    {
        var notStarted = _tasks.Seed(_area.WorkAreaId, ProjectedTaskStatus.NotStarted, _volunteer);

        (await Fails(() => Handler(_volunteer).HandleAsync(Bought() with { TaskId = notStarted.TaskId }))).Code
            .Should().Be("TASK_INVALID_STATE");
    }

    [Fact]
    public async Task Emergency_purchase_must_stay_under_the_500k_limit()
    {
        (await Fails(() => Handler(_volunteer).HandleAsync(Bought(10, 60_000m)))).Code
            .Should().Be("EMERGENCY_PURCHASE_LIMIT");
        (await Fails(() => Handler(_volunteer).HandleAsync(Bought(5, 100_000m)))).Code
            .Should().Be("EMERGENCY_PURCHASE_LIMIT"); // exactly 500,000 is already too much

        _receipts.Receipts.Should().BeEmpty();
        _inventory.Ledger.Should().BeEmpty();
    }

    [Fact]
    public async Task Invoice_photo_is_mandatory()
    {
        (await Fails(() => Handler(_volunteer).HandleAsync(Bought(invoices: 0)))).Code
            .Should().Be("SELF_PURCHASE_INVOICE_REQUIRED");
    }

    [Fact]
    public async Task Unknown_material_is_rejected()
    {
        var command = Bought() with { Lines = [new SelfPurchaseLineInput(Guid.NewGuid(), 1, 10_000m)] };

        (await Fails(() => Handler(_volunteer).HandleAsync(command))).Code.Should().Be("MATERIAL_UNKNOWN");
    }

    [Fact]
    public async Task Emergency_purchase_receipt_does_not_enter_work_area_stock()
    {
        var dto = await Handler(_volunteer).HandleAsync(Bought());

        dto.Source.Should().Be("VOLUNTEER_EMERGENCY");
        dto.TaskId.Should().Be(_task.TaskId);
        dto.WorkAreaId.Should().Be(_area.WorkAreaId);
        dto.TotalCost.Should().Be(100_000m);
        dto.RecordedBy.Should().Be(_volunteer);

        _receipts.Receipts.Should().ContainSingle();
        _receipts.SaveChangesCount.Should().Be(1);
        _inventory.Ledger.Should().BeEmpty();
        _files.Calls.Should().ContainSingle().Which.Purpose.Should().Be(FilePurposes.PurchaseReceipt);
        _unitOfWork.Committed.Should().Be(1);
    }

    private DecideSelfPurchaseCommandHandler Approver(Guid parishUserId) =>
        new(new ParishWarehouseAccess(_scopes, new FakeCurrentUser(parishUserId, GrottoWorksRoles.Parish, Parish)),
            _receipts, _catalog, _events, new FakeCurrentUser(parishUserId, GrottoWorksRoles.Parish, Parish), _unitOfWork);

    [Fact]
    public async Task Receipt_waits_for_the_parish_before_it_becomes_an_expense()
    {
        var created = await Handler(_volunteer).HandleAsync(Bought());

        created.Status.Should().Be(SelfPurchaseStatus.PendingApproval);
        created.PayeeUserId.Should().Be(_volunteer);

        var parishUser = Guid.NewGuid();
        var approved = await Approver(parishUser).HandleAsync(new DecideSelfPurchaseCommand(created.Id, true, "Đồng ý chi"));

        approved.Status.Should().Be(SelfPurchaseStatus.Approved);
        approved.ApprovedBy.Should().Be(parishUser);
        var published = _events.Events.Single(e => e.EventType == "self_purchase.approved").Payload
            .Should().BeOfType<Resource.Contracts.Events.SelfPurchaseApproved>().Which;
        published.Amount.Should().Be(100_000m);
        published.PaidByUserId.Should().Be(_volunteer);
        published.ParishId.Should().Be(Parish);
        published.SeasonId.Should().Be(_area.SeasonId);

        // Duyệt lại bởi cùng người là no-op (client retry an toàn) — không sinh bút toán thứ hai.
        await Approver(parishUser).HandleAsync(new DecideSelfPurchaseCommand(created.Id, true, null));
        _events.Events.Count(e => e.EventType == "self_purchase.approved").Should().Be(1);
    }

    [Fact]
    public async Task Rejection_requires_a_reason_and_emits_no_expense()
    {
        var created = await Handler(_volunteer).HandleAsync(Bought());

        (await Fails(() => Approver(Guid.NewGuid()).HandleAsync(new DecideSelfPurchaseCommand(created.Id, false, null))))
            .Code.Should().Be("SELF_PURCHASE_REJECT_REASON_REQUIRED");

        var rejected = await Approver(Guid.NewGuid()).HandleAsync(new DecideSelfPurchaseCommand(created.Id, false, "Hoá đơn không hợp lệ"));
        rejected.Status.Should().Be(SelfPurchaseStatus.Rejected);
        _events.Events.Should().NotContain(e => e.EventType == "self_purchase.approved");
    }

    [Fact]
    public async Task Material_officer_records_task_leader_reimbursement_without_adding_stock()
    {
        var leaderId = Guid.NewGuid();
        _tasks.Creator = leaderId;
        var leaderTask = _tasks.Seed(_area.WorkAreaId, ProjectedTaskStatus.InProgress);
        var materialOfficer = new FakeCurrentUser(_officer, GrottoWorksRoles.MaterialOfficer, Parish);
        var handler = new RecordEmergencyPurchaseCommandHandler(
            new WorkAreaAccess(_scopes, materialOfficer), _tasks, _catalog, _receipts, _files, materialOfficer, _unitOfWork);

        var dto = await handler.HandleTaskLeaderReimbursementAsync(Bought() with
        {
            TaskId = leaderTask.TaskId,
            BuyerName = "Task leader"
        });

        dto.Source.Should().Be("TASK_LEADER_REIMBURSEMENT");
        dto.PayeeUserId.Should().Be(leaderId);
        dto.RecordedBy.Should().Be(_officer);
        dto.Status.Should().Be(SelfPurchaseStatus.PendingApproval);
        _inventory.Ledger.Should().BeEmpty();

        var parishApprover = Guid.NewGuid();
        await Approver(parishApprover).HandleAsync(new DecideSelfPurchaseCommand(dto.Id, true, "Duyệt hoàn ứng"));
        var expenseEvent = _events.Events.Single(e => e.EventType == "self_purchase.approved").Payload
            .Should().BeOfType<Resource.Contracts.Events.SelfPurchaseApproved>().Which;
        expenseEvent.PaidByUserId.Should().Be(leaderId);
        expenseEvent.ApprovedByUserId.Should().Be(parishApprover);

        (await Fails(() => Handler(_volunteer).HandleTaskLeaderReimbursementAsync(Bought()))).Code
            .Should().Be("TASK_REIMBURSEMENT_MO_REQUIRED");
    }

    [Fact]
    public async Task Material_officer_can_reimburse_the_volunteer_who_paid_for_the_task()
    {
        // 08/12/2026: người bỏ tiền có thể là TNV được phân công, không chỉ trưởng nhóm; MO chọn đúng người nhận.
        var materialOfficer = new FakeCurrentUser(_officer, GrottoWorksRoles.MaterialOfficer, Parish);
        var handler = new RecordEmergencyPurchaseCommandHandler(
            new WorkAreaAccess(_scopes, materialOfficer), _tasks, _catalog, _receipts, _files, materialOfficer, _unitOfWork);

        var dto = await handler.HandleTaskLeaderReimbursementAsync(Bought() with
        {
            TaskId = _task.TaskId,
            BuyerName = "TNV mua hộ",
            PayeeUserId = _volunteer
        });

        dto.PayeeUserId.Should().Be(_volunteer);
        dto.RecordedBy.Should().Be(_officer);
        dto.Status.Should().Be(SelfPurchaseStatus.PendingApproval);

        var stranger = Guid.NewGuid();
        (await Fails(() => handler.HandleTaskLeaderReimbursementAsync(Bought() with
        {
            TaskId = _task.TaskId,
            PayeeUserId = stranger
        }))).Code.Should().Be("TASK_REIMBURSEMENT_PAYEE_INVALID");
    }
}

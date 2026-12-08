using BuildingBlocks.Security;
using Resource.Application.Inventory;
using Resource.Application.Scope;
using Resource.Application.Shortages;
using Resource.Contracts.Events;
using Resource.Domain;
using Resource.Domain.Catalog;
using Resource.Domain.Inventory;
using Resource.Domain.Scope;

namespace Resource.UnitTests.Inventory;

/// <summary>F-RES-17: task material reports — BR-44..51.</summary>
public sealed class MaterialReportTests
{
    private static readonly Guid Parish = Guid.NewGuid();
    private readonly Guid _officer = Guid.NewGuid();
    private readonly Guid _volunteer = Guid.NewGuid();
    private readonly FakeScopeStore _scopes = new();
    private readonly FakeCatalogStore _catalog = new();
    private readonly FakeRequirementStore _requirements = new();
    private readonly FakeInventoryStore _inventory;
    private readonly FakeTaskProjectionStore _tasks = new();
    private readonly FakeTaskMaterialReportStore _reports = new();
    private readonly FakeSelfPurchaseStore _selfPurchases = new();
    private readonly FakeIntegrationEventPublisher _events = new();
    private readonly WorkAreaScope _area;
    private readonly Material _cable;
    private readonly Material _bulb;
    private readonly TaskProjection _task;
    private readonly MaterialAllocation _allocation;

    public MaterialReportTests()
    {
        _inventory = new FakeInventoryStore(_requirements);
        _area = _scopes.Seed(Parish, _officer);
        var category = _catalog.SeedCategory();
        _cable = _catalog.SeedMaterial(category, "CABLE", "Dây điện", "m");
        _bulb = _catalog.SeedMaterial(category, "BULB", "Bóng đèn", "cái");
        _requirements.Add(MaterialRequirement.Create(_area.WorkAreaId, _cable.MaterialId, 100, 0, null, DateTimeOffset.UtcNow));
        _inventory.Append(MaterialTransaction.Post(_area.WorkAreaId, _cable.MaterialId, TransactionType.OpeningStock, 100, DateTimeOffset.UtcNow, _officer, null));
        _task = _tasks.Seed(_area.WorkAreaId, ProjectedTaskStatus.Completed, _volunteer);
        _allocation = MaterialAllocation.Create(_area.WorkAreaId, _task.TaskId,
            [new AllocationLineInput(_cable.MaterialId, 30), new AllocationLineInput(_bulb.MaterialId, 10)], DateTimeOffset.UtcNow, null, _officer, DateTimeOffset.UtcNow);
        _inventory.Allocations.Add(_allocation);
    }

    private FakeCurrentUser Volunteer(Guid? id = null) => new(id ?? _volunteer, GrottoWorksRoles.Volunteer, Parish);

    private FakeCurrentUser Officer(Guid? id = null) => new(id ?? _officer, GrottoWorksRoles.MaterialOfficer, Parish);

    private MaterialReportContext Context(FakeCurrentUser user) =>
        new(_tasks, new FakeAllocationStore(_inventory), _selfPurchases, _reports, _catalog, new WorkAreaAccess(_scopes, user));

    private SubmitMaterialReportCommandHandler Submit(FakeCurrentUser? user = null)
    {
        var current = user ?? Volunteer();
        return new(Context(current), _reports, _events, current, new FakeUnitOfWork());
    }

    private VerifyMaterialReportCommandHandler Verify(FakeCurrentUser? user = null)
    {
        var current = user ?? Officer();
        var reader = new InventoryReader(_inventory, _catalog);
        return new(Context(current), _reports, _inventory, new ShortageTracker(reader, _events), new WorkAreaAccess(_scopes, current), _events, current, new FakeUnitOfWork());
    }

    private RequestReportRevisionCommandHandler Revise(FakeCurrentUser? user = null)
    {
        var current = user ?? Officer();
        return new(Context(current), _reports, new WorkAreaAccess(_scopes, current), _events, current, new FakeUnitOfWork());
    }

    private Guid ItemOf(Material material) => _allocation.Items.Single(item => item.MaterialId == material.MaterialId).MaterialAllocationItemId;

    private SubmitMaterialReportCommand Report(decimal cableRemaining = 8, decimal cableDamaged = 2, decimal cableLost = 0, decimal bulbRemaining = 0) =>
        new(_task.TaskId,
            [new ReportedLineInput(ItemOf(_cable), cableRemaining, cableDamaged, cableLost, null), new ReportedLineInput(ItemOf(_bulb), bulbRemaining, 1, 0, "1 bóng vỡ")],
            "Xong việc");

    private VerifyMaterialReportCommand Verified(TaskMaterialReportDto report, decimal cableRemaining = 7, decimal cableDamaged = 2, decimal cableLost = 1) =>
        new(report.Id, report.Version, report.Items.Select(item =>
        {
            if (item.SelfPurchaseItemId is not null)
            {
                return new VerifiedLineInput(item.Id, item.ReportedRemainingQuantity, item.ReportedDamagedQuantity, item.ReportedLostQuantity);
            }

            return item.MaterialAllocationItemId == ItemOf(_cable)
                ? new VerifiedLineInput(item.Id, cableRemaining, cableDamaged, cableLost)
                : new VerifiedLineInput(item.Id, 0, 1, 0);
        }).ToList());

    private Resource.Domain.Purchases.SelfPurchaseReceipt AddTaskPurchase(decimal quantity = 3)
    {
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var receipt = Resource.Domain.Purchases.SelfPurchaseReceipt.Record(
            _area.WorkAreaId, Parish, _area.SeasonId, _volunteer, "Task leader", "Supplier", today,
            [new Resource.Domain.Purchases.SelfPurchaseLineInput(_cable.MaterialId, quantity, 10_000m)],
            [Guid.NewGuid()], null, today, now, _task.TaskId,
            Resource.Domain.Purchases.SelfPurchaseReceipt.SourceVolunteerEmergency, _volunteer);
        _selfPurchases.Add(receipt);
        return receipt;
    }

    private static async Task<DomainRuleException> Fails(Func<Task> act) =>
        (await act.Should().ThrowAsync<DomainRuleException>()).Which;

    [Fact]
    public async Task Volunteer_reports_every_allocated_item_after_completion()
    {
        var dto = await Submit().HandleAsync(Report());

        dto.Status.Should().Be(MaterialReportStatus.Submitted);
        dto.Items.Should().HaveCount(2);
        var cable = dto.Items.Single(i => i.MaterialId == _cable.MaterialId);
        cable.AllocatedQuantity.Should().Be(30);
        cable.ReportedRemainingQuantity.Should().Be(8);
        cable.VerifiedRemainingQuantity.Should().BeNull();
        cable.UsedQuantity.Should().BeNull();
        _inventory.Ledger.Should().ContainSingle(); // BR-46: reporting changes nothing
        var payload = _events.Events.Single().Payload.Should().BeOfType<MaterialReportSubmitted>().Which;
        payload.MaterialOfficerUserId.Should().Be(_officer);
        payload.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task Task_purchase_does_not_enter_stock_until_verified_remaining_is_returned()
    {
        var purchase = AddTaskPurchase();
        _inventory.Ledger.Should().ContainSingle(); // Opening stock only; the task purchase is not a stock receipt.

        var reportItems = Report().Items.Append(
            new ReportedLineInput(null, 2, 0, 0, null, purchase.Items.Single().SelfPurchaseItemId)).ToList();
        var report = await Submit().HandleAsync(new SubmitMaterialReportCommand(_task.TaskId, reportItems, "Task done"));
        var purchaseLine = report.Items.Single(item => item.SelfPurchaseItemId == purchase.Items.Single().SelfPurchaseItemId);
        purchaseLine.AllocatedQuantity.Should().Be(3);

        var verification = new VerifyMaterialReportCommand(report.Id, report.Version,
            report.Items.Select(item => new VerifiedLineInput(
                item.Id,
                item.SelfPurchaseItemId is null ? 0 : 2,
                item.SelfPurchaseItemId is null ? 0 : 0,
                item.SelfPurchaseItemId is null ? 0 : 1)).ToList());
        await Verify().HandleAsync(verification);

        _inventory.Ledger.Where(row => row.Type == TransactionType.TaskReturn)
            .Should().ContainSingle(row => row.Quantity == 2 && row.MaterialId == _cable.MaterialId);
    }

    [Fact]
    public async Task Report_waits_for_completion_and_comes_from_an_assignee()
    {
        var running = _tasks.Seed(_area.WorkAreaId, ProjectedTaskStatus.InProgress, _volunteer);
        (await Fails(() => Submit().HandleAsync(Report() with { TaskId = running.TaskId }))).Code.Should().Be("TASK_NOT_COMPLETED");
        (await Fails(() => Submit(Volunteer(Guid.NewGuid())).HandleAsync(Report()))).Code.Should().Be("MATERIAL_REPORT_NOT_ASSIGNEE");
        (await Fails(() => Submit().HandleAsync(Report() with { TaskId = Guid.NewGuid() }))).Code.Should().Be("TASK_NOT_FOUND");

        var nothingAllocated = _tasks.Seed(_area.WorkAreaId, ProjectedTaskStatus.Completed, _volunteer);
        (await Fails(() => Submit().HandleAsync(new SubmitMaterialReportCommand(nothingAllocated.TaskId, [], null)))).Code.Should().Be("TASK_HAS_NO_ALLOCATION");
    }

    [Fact]
    public async Task Dismantle_task_files_its_report_while_in_review()
    {
        // 03/12/2026: TaskExecution chỉ cho nghiệm thu DISMANTLE khi đã có báo cáo vật tư, nên báo cáo phải nộp
        // được lúc task còn SUBMITTED (trước approve), không đợi tới COMPLETED.
        // 06/12/2026: báo cáo thu dọn phải gồm TẤT CẢ vật tư đã phân cho công trình (mọi nhiệm vụ của khu),
        // không chỉ phiếu cấp cho chính việc thu dọn.
        var dismantle = _tasks.SeedDismantle(_area.WorkAreaId, ProjectedTaskStatus.Submitted, _volunteer);
        var allocation = MaterialAllocation.Create(_area.WorkAreaId, dismantle.TaskId,
            [new AllocationLineInput(_cable.MaterialId, 12)], DateTimeOffset.UtcNow, null, _officer, DateTimeOffset.UtcNow);
        _inventory.Allocations.Add(allocation);
        var item = allocation.Items.Single(i => i.MaterialId == _cable.MaterialId).MaterialAllocationItemId;

        var dto = await Submit().HandleAsync(new SubmitMaterialReportCommand(dismantle.TaskId,
            [
                new ReportedLineInput(ItemOf(_cable), 30, 0, 0, null),
                new ReportedLineInput(ItemOf(_bulb), 10, 0, 0, null),
                new ReportedLineInput(item, 12, 0, 0, null)
            ], "Thu hồi dây điện"));

        dto.TaskId.Should().Be(dismantle.TaskId);
        dto.Items.Should().HaveCount(3); // 2 dòng của việc thường trong khu + 1 dòng của việc thu dọn
        _events.Events.Single().Payload.Should().BeOfType<MaterialReportSubmitted>().Which.TaskId.Should().Be(dismantle.TaskId);
    }

    [Fact]
    public async Task Dismantle_report_lists_every_task_allocation_of_the_work_area()
    {
        // 06/12/2026: trưởng nhóm nhiệm vụ báo cáo THU DỌN phải thấy ĐỦ vật tư đã cấp cho các nhiệm vụ của công trình,
        // kể cả dòng đã được báo cáo ở nhiệm vụ khác (khi tháo dỡ phải đối chiếu lại toàn bộ).
        await Submit().HandleAsync(Report());
        var dismantle = _tasks.SeedDismantle(_area.WorkAreaId, ProjectedTaskStatus.Submitted, _volunteer);

        var dto = await Submit().HandleAsync(new SubmitMaterialReportCommand(dismantle.TaskId,
            [new ReportedLineInput(ItemOf(_cable), 30, 0, 0, null), new ReportedLineInput(ItemOf(_bulb), 10, 0, 0, null)],
            "Thu dọn cuối mùa"));

        dto.TaskId.Should().Be(dismantle.TaskId);
        dto.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task Dismantle_report_reconciles_only_what_the_construction_task_left_on_site()
    {
        // 09/12/2026: nhiệm vụ xây dựng đã nghiệm thu phần dư (còn 10 m dây + 0 bóng, 1 bóng hỏng, mua 3 cây đã dùng hết)
        // → báo cáo thu dọn chỉ còn 20 m dây và 9 bóng để đối chiếu, dòng mua không còn gì trên công trình.
        var purchase = AddTaskPurchase();
        var purchaseItemId = purchase.Items.Single().SelfPurchaseItemId;
        var firstItems = Report(cableRemaining: 10, cableDamaged: 0, cableLost: 0).Items
            .Append(new ReportedLineInput(null, 0, 3, 0, null, purchaseItemId))
            .ToList();
        var first = await Submit().HandleAsync(new SubmitMaterialReportCommand(_task.TaskId, firstItems, "Xong việc"));
        await Verify().HandleAsync(new VerifyMaterialReportCommand(first.Id, first.Version,
            [
                new VerifiedLineInput(first.Items.Single(i => i.MaterialAllocationItemId == ItemOf(_cable)).Id, 10, 0, 0),
                new VerifiedLineInput(first.Items.Single(i => i.MaterialId == _bulb.MaterialId).Id, 0, 1, 0),
                new VerifiedLineInput(first.Items.Single(i => i.SelfPurchaseItemId == purchaseItemId).Id, 0, 3, 0)
            ]));
        var returnsAfterFirst = _inventory.Ledger.Count(row => row.Type == TransactionType.TaskReturn);

        var dismantle = _tasks.SeedDismantle(_area.WorkAreaId, ProjectedTaskStatus.Submitted, _volunteer);
        var user = Volunteer();
        var lines = await new ListTaskAllocationLinesQueryHandler(Context(user), user).HandleAsync(dismantle.TaskId);

        // Form chỉ đưa ra phần còn ở hiện trường: 30 − 10 = 20 m dây, 10 − 1 = 9 bóng; dòng mua đã dùng hết nên bị loại.
        lines.Should().HaveCount(2);
        lines.Single(line => line.MaterialId == _cable.MaterialId).ReportableQuantity.Should().Be(20);
        lines.Single(line => line.MaterialId == _bulb.MaterialId).ReportableQuantity.Should().Be(9);

        var report = await Submit().HandleAsync(new SubmitMaterialReportCommand(dismantle.TaskId,
            [new ReportedLineInput(ItemOf(_cable), 20, 0, 0, null), new ReportedLineInput(ItemOf(_bulb), 9, 0, 0, null)],
            "Thu dọn"));
        await Verify().HandleAsync(new VerifyMaterialReportCommand(report.Id, report.Version,
            report.Items.Select(item => new VerifiedLineInput(item.Id, item.ReportedRemainingQuantity, 0, 0)).ToList()));

        // Cả hai dòng đều thực sự còn vật tư trên công trình nên đều cộng tồn khu.
        _inventory.Ledger.Count(row => row.Type == TransactionType.TaskReturn).Should().Be(returnsAfterFirst + 2);
    }

    [Fact]
    public async Task Dismantle_report_cannot_exceed_the_material_left_on_site()
    {
        // 09/12/2026: 30 m đã cấp, xây dựng trả dư 10 m (nghiệm thu) → thu dọn báo 30 m là báo nhiều hơn thực tế.
        var first = await Submit().HandleAsync(Report(cableRemaining: 10, cableDamaged: 0, cableLost: 0));
        await Verify().HandleAsync(new VerifyMaterialReportCommand(first.Id, first.Version,
            [
                new VerifiedLineInput(first.Items.Single(i => i.MaterialId == _cable.MaterialId).Id, 10, 0, 0),
                new VerifiedLineInput(first.Items.Single(i => i.MaterialId == _bulb.MaterialId).Id, 0, 1, 0)
            ]));

        var dismantle = _tasks.SeedDismantle(_area.WorkAreaId, ProjectedTaskStatus.Submitted, _volunteer);
        var tooMuch = await Fails(() => Submit().HandleAsync(new SubmitMaterialReportCommand(dismantle.TaskId,
            [new ReportedLineInput(ItemOf(_cable), 20, 10, 0, null), new ReportedLineInput(ItemOf(_bulb), 9, 0, 0, null)],
            "Thu dọn")));

        tooMuch.Code.Should().Be("MATERIAL_REPORT_QUANTITY_INVALID");
    }

    [Fact]
    public async Task Verified_values_of_a_later_report_cannot_return_more_than_is_left_on_site()
    {
        // 09/12/2026: nếu báo cáo thu dọn đã trả hết vật tư về kho thì báo cáo của nhiệm vụ xây dựng nghiệm thu sau
        // không được cộng tồn nữa (trước đây dòng đó bị bỏ qua im lặng, nay MO nhận lỗi rõ ràng để đối chiếu lại).
        var first = await Submit().HandleAsync(Report(cableRemaining: 10, cableDamaged: 0, cableLost: 0));
        var dismantle = _tasks.SeedDismantle(_area.WorkAreaId, ProjectedTaskStatus.Submitted, _volunteer);
        var report = await Submit().HandleAsync(new SubmitMaterialReportCommand(dismantle.TaskId,
            [new ReportedLineInput(ItemOf(_cable), 30, 0, 0, null), new ReportedLineInput(ItemOf(_bulb), 10, 0, 0, null)],
            "Thu dọn"));
        await Verify().HandleAsync(new VerifyMaterialReportCommand(report.Id, report.Version,
            report.Items.Select(item => new VerifiedLineInput(item.Id, item.ReportedRemainingQuantity, 0, 0)).ToList()));

        var conflict = await Fails(() => Verify().HandleAsync(Verified(first)));

        conflict.Code.Should().Be("MATERIAL_REPORT_VERIFIED_QUANTITY_INVALID");
    }

    [Fact]
    public async Task Dismantle_report_returns_materials_whose_earlier_report_was_not_verified()
    {
        // 08/12/2026: báo cáo của nhiệm vụ thường mới SUBMITTED (MO chưa nghiệm thu) không được chặn việc nhập kho
        // phần vật tư thu hồi được ở báo cáo thu dọn — trước đây các dòng này bị bỏ qua nên "trả về sau thu dọn"
        // không bao giờ cộng vào kho.
        await Submit().HandleAsync(Report());
        var returnsBefore = _inventory.Ledger.Count(row => row.Type == TransactionType.TaskReturn);

        var dismantle = _tasks.SeedDismantle(_area.WorkAreaId, ProjectedTaskStatus.Submitted, _volunteer);
        var report = await Submit().HandleAsync(new SubmitMaterialReportCommand(dismantle.TaskId,
            [new ReportedLineInput(ItemOf(_cable), 30, 0, 0, null), new ReportedLineInput(ItemOf(_bulb), 10, 0, 0, null)],
            "Thu dọn"));

        await Verify().HandleAsync(new VerifyMaterialReportCommand(report.Id, report.Version,
            report.Items.Select(item => new VerifiedLineInput(item.Id, item.ReportedRemainingQuantity, 0, 0)).ToList()));

        _inventory.Ledger.Count(row => row.Type == TransactionType.TaskReturn).Should().Be(returnsBefore + 2);
    }

    [Fact]
    public async Task Report_form_still_lists_the_lines_of_a_task_whose_report_was_sent_back()
    {
        // 06/12/2026: form nộp lại phải thấy đủ dòng của chính việc mình (chỉ loại dòng của BÁO CÁO KHÁC).
        var submitted = await Submit().HandleAsync(Report());
        await Revise().HandleAsync(new RequestReportRevisionCommand(submitted.Id, submitted.Version, "Số dư sai"));

        var user = Volunteer();
        var lines = await new ListTaskAllocationLinesQueryHandler(Context(user), user).HandleAsync(_task.TaskId);

        lines.Should().HaveCount(2);
    }

    [Fact]
    public async Task Dismantle_task_with_nothing_allocated_files_an_empty_report()
    {
        _inventory.Allocations.Clear();
        var dismantle = _tasks.SeedDismantle(_area.WorkAreaId, ProjectedTaskStatus.Submitted, _volunteer);

        var dto = await Submit().HandleAsync(new SubmitMaterialReportCommand(dismantle.TaskId, [], "Không có vật tư thu hồi"));

        dto.TaskId.Should().Be(dismantle.TaskId);
        dto.Items.Should().BeEmpty();
        _events.Events.Single().Payload.Should().BeOfType<MaterialReportSubmitted>().Which.TaskId.Should().Be(dismantle.TaskId);
    }

    [Fact]
    public async Task Officer_recovers_materials_of_a_cancelled_task_through_the_report()
    {
        // V-04: the materials of a cancelled task were stuck as allocated; the verified remainder now returns to stock.
        _task.ApplyStatus(ProjectedTaskStatus.Cancelled, _task.SourceVersion + 1, DateTimeOffset.UtcNow);
        var officerReport = await Submit(Officer()).HandleAsync(Report(cableRemaining: 30, cableDamaged: 0, bulbRemaining: 9));

        officerReport.ReportedBy.Should().Be(_officer);
        await Verify().HandleAsync(new VerifyMaterialReportCommand(officerReport.Id, officerReport.Version,
            [new VerifiedLineInput(officerReport.Items.Single(i => i.MaterialId == _cable.MaterialId).Id, 30, 0, 0),
             new VerifiedLineInput(officerReport.Items.Single(i => i.MaterialId == _bulb.MaterialId).Id, 9, 1, 0)]));

        var cable = (await new InventoryReader(_inventory, _catalog).ReadAsync([_area], _cable.MaterialId)).Single();
        cable.Unallocated.Should().Be(100); // all 30 m came back
        cable.Shortage.Should().Be(0);
        _inventory.Ledger.Where(t => t.Type == TransactionType.TaskReturn).Sum(t => t.Quantity).Should().Be(39);
    }

    [Fact]
    public async Task Cancelled_task_is_reported_by_an_assignee_or_its_own_officer_only()
    {
        _task.ApplyStatus(ProjectedTaskStatus.Cancelled, _task.SourceVersion + 1, DateTimeOffset.UtcNow);

        (await Fails(() => Submit(Officer(Guid.NewGuid())).HandleAsync(Report()))).Code.Should().Be("MATERIAL_REPORT_NOT_ASSIGNEE");
        (await Fails(() => Submit(Volunteer(Guid.NewGuid())).HandleAsync(Report()))).Code.Should().Be("MATERIAL_REPORT_NOT_ASSIGNEE");
        (await Submit().HandleAsync(Report())).ReportedBy.Should().Be(_volunteer);

        // A completed task stays the assignees' report (BR-44): the officer only verifies it.
        var completed = _tasks.Seed(_area.WorkAreaId, ProjectedTaskStatus.Completed, _volunteer);
        (await Fails(() => Submit(Officer()).HandleAsync(Report() with { TaskId = completed.TaskId }))).Code.Should().Be("MATERIAL_REPORT_NOT_ASSIGNEE");
    }

    [Fact]
    public async Task The_task_leader_reports_the_surplus_and_the_officer_returns_it_to_the_area_store()
    {
        // 02/12/2026: leader CỦA VIỆC (người lập task) giữ vật tư dư nên được báo cáo; MO nghiệm thu → hàng dư về kho khu.
        var taskLeader = Guid.NewGuid();
        _tasks.Creator = taskLeader;
        var completed = _tasks.Seed(_area.WorkAreaId, ProjectedTaskStatus.Completed, _volunteer);
        _inventory.Allocations.Clear();
        var allocation = MaterialAllocation.Create(_area.WorkAreaId, completed.TaskId,
            [new AllocationLineInput(_cable.MaterialId, 30), new AllocationLineInput(_bulb.MaterialId, 10)], DateTimeOffset.UtcNow, null, _officer, DateTimeOffset.UtcNow);
        _inventory.Allocations.Add(allocation);
        Guid ItemId(Guid materialId) => allocation.Items.Single(item => item.MaterialId == materialId).MaterialAllocationItemId;
        var leader = new FakeCurrentUser(taskLeader, GrottoWorksRoles.Leader, Parish);
        var reportCommand = new SubmitMaterialReportCommand(completed.TaskId,
            [
                new ReportedLineInput(ItemId(_cable.MaterialId), 12, 0, 1, null),
                new ReportedLineInput(ItemId(_bulb.MaterialId), 4, 1, 0, null)
            ], "Còn dư sau khi tháo");

        var report = await Submit(leader).HandleAsync(reportCommand);

        report.ReportedBy.Should().Be(taskLeader);
        report.Status.Should().Be(MaterialReportStatus.Submitted);
        // Chưa nghiệm thu thì kho khu chưa đổi.
        (await new InventoryReader(_inventory, _catalog).ReadAsync([_area], _cable.MaterialId)).Single()
            .Unallocated.Should().Be(70);

        await Verify().HandleAsync(new VerifyMaterialReportCommand(report.Id, report.Version,
            [new VerifiedLineInput(report.Items.Single(i => i.MaterialId == _cable.MaterialId).Id, 12, 0, 1),
             new VerifiedLineInput(report.Items.Single(i => i.MaterialId == _bulb.MaterialId).Id, 4, 1, 0)]));

        // 12 m dây + 4 bóng dư trở lại tồn của khu (TASK_RETURN), không cần chuyển về kho tổng.
        _inventory.Ledger.Where(t => t.Type == TransactionType.TaskReturn).Sum(t => t.Quantity).Should().Be(16);
        (await new InventoryReader(_inventory, _catalog).ReadAsync([_area], _cable.MaterialId)).Single()
            .Unallocated.Should().Be(82);

        // Trưởng khu (không phải leader của việc) và leader của việc khác đều không được báo cáo việc này.
        var areaLeader = new FakeCurrentUser(_area.LeaderUserId!.Value, GrottoWorksRoles.Leader, Parish);
        (await Fails(() => Submit(areaLeader).HandleAsync(reportCommand))).Code.Should().Be("MATERIAL_REPORT_NOT_ASSIGNEE");
        var otherTaskLeader = new FakeCurrentUser(Guid.NewGuid(), GrottoWorksRoles.Leader, Parish);
        (await Fails(() => Submit(otherTaskLeader).HandleAsync(reportCommand))).Code.Should().Be("MATERIAL_REPORT_NOT_ASSIGNEE");
    }

    [Fact]
    public async Task Lines_cover_exactly_the_allocation_items_and_never_exceed_allocated()
    {
        (await Fails(() => Submit().HandleAsync(new SubmitMaterialReportCommand(_task.TaskId, [new ReportedLineInput(ItemOf(_cable), 1, 0, 0, null)], null))))
            .Code.Should().Be("MATERIAL_REPORT_ITEMS_MISMATCH");
        (await Fails(() => Submit().HandleAsync(new SubmitMaterialReportCommand(_task.TaskId,
            [new ReportedLineInput(ItemOf(_cable), 1, 0, 0, null), new ReportedLineInput(Guid.NewGuid(), 1, 0, 0, null)], null))))
            .Code.Should().Be("MATERIAL_REPORT_ITEMS_MISMATCH");
        (await Fails(() => Submit().HandleAsync(Report(cableRemaining: 20, cableDamaged: 10, cableLost: 1)))).Code.Should().Be("MATERIAL_REPORT_QUANTITY_INVALID");
        (await Fails(() => Submit().HandleAsync(Report(cableRemaining: -1)))).Code.Should().Be("MATERIAL_REPORT_QUANTITY_INVALID");
    }

    [Fact]
    public async Task One_report_per_task_until_sent_back()
    {
        await Submit().HandleAsync(Report());
        (await Fails(() => Submit().HandleAsync(Report()))).Code.Should().Be("MATERIAL_REPORT_ALREADY_SUBMITTED");
    }

    [Fact]
    public async Task Verification_returns_only_verified_remaining_to_the_same_work_area()
    {
        var submitted = await Submit().HandleAsync(Report());

        var verified = await Verify().HandleAsync(Verified(submitted));

        verified.Status.Should().Be(MaterialReportStatus.Verified);
        verified.VerifiedBy.Should().Be(_officer);
        var cable = verified.Items.Single(i => i.MaterialId == _cable.MaterialId);
        cable.VerifiedRemainingQuantity.Should().Be(7);
        cable.UsedQuantity.Should().Be(20); // 30 − 7 − 2 − 1
        cable.AllocatedQuantity.Should().Be(30); // BR-51

        var returned = _inventory.Ledger.Single(t => t.Type == TransactionType.TaskReturn);
        returned.Quantity.Should().Be(7);
        returned.WorkAreaId.Should().Be(_area.WorkAreaId);
        returned.ReferenceType.Should().Be(TransactionReferenceType.TaskMaterialReportItem);
        _inventory.Ledger.Should().HaveCount(2); // nothing for damaged/lost (BR-50) nor for the bulbs (0 remaining)
        var row = (await new InventoryReader(_inventory, _catalog).ReadAsync([_area], _cable.MaterialId)).Single();
        row.Unallocated.Should().Be(77); // 100 − 30 allocated + 7 returned
        _events.Events.Should().Contain(e => e.EventType == MaterialReportVerified.EventType);
    }

    [Fact]
    public async Task Verified_remainder_does_not_lower_the_shortage()
    {
        // 120 m required, 100 m received: 20 m are still missing whatever the task hands back.
        _requirements.Requirements.Single(r => r.MaterialId == _cable.MaterialId).Update(120, null, null, null, DateTimeOffset.UtcNow);
        var submitted = await Submit().HandleAsync(Report());

        await Verify().HandleAsync(Verified(submitted));

        var row = (await new InventoryReader(_inventory, _catalog).ReadAsync([_area], _cable.MaterialId)).Single();
        row.Shortage.Should().Be(20);
        row.Unallocated.Should().Be(77);
        _events.Events.Should().NotContain(e => e.EventType == MaterialShortageChanged.EventType);
    }

    [Fact]
    public async Task Verified_values_are_checked_and_only_the_officer_of_the_area_verifies()
    {
        var submitted = await Submit().HandleAsync(Report());

        (await Fails(() => Verify().HandleAsync(Verified(submitted, cableRemaining: 30)))).Code.Should().Be("MATERIAL_REPORT_VERIFIED_QUANTITY_INVALID");
        (await Fails(() => Verify().HandleAsync(Verified(submitted) with { Items = [Verified(submitted).Items[0]] }))).Code.Should().Be("MATERIAL_REPORT_ITEMS_MISMATCH");
        (await Fails(() => Verify(Officer(Guid.NewGuid())).HandleAsync(Verified(submitted)))).Code.Should().Be("WORK_AREA_SCOPE_DENIED");
        _inventory.Ledger.Should().ContainSingle();

        await Verify().HandleAsync(Verified(submitted));
        (await Fails(() => Verify().HandleAsync(Verified(submitted)))).Code.Should().Be("MATERIAL_REPORT_INVALID_STATE");
    }

    [Fact]
    public async Task Revision_sends_it_back_with_a_reason_and_the_volunteer_resubmits()
    {
        var submitted = await Submit().HandleAsync(Report());

        (await Fails(() => Revise().HandleAsync(new RequestReportRevisionCommand(submitted.Id, null, "")))).Code.Should().Be("MATERIAL_REPORT_REASON_REQUIRED");
        var revised = await Revise().HandleAsync(new RequestReportRevisionCommand(submitted.Id, null, "Đếm lại số dây còn"));
        revised.Status.Should().Be(MaterialReportStatus.RevisionRequired);
        revised.RevisionReason.Should().Be("Đếm lại số dây còn");

        var resubmitted = await Submit().HandleAsync(Report(cableRemaining: 9, cableDamaged: 1));
        resubmitted.Id.Should().Be(submitted.Id);
        resubmitted.Status.Should().Be(MaterialReportStatus.Submitted);
        resubmitted.Items.Single(i => i.MaterialId == _cable.MaterialId).ReportedRemainingQuantity.Should().Be(9);
    }

    [Fact]
    public async Task Revision_request_publishes_the_event_that_resets_the_task_flag()
    {
        // 03/12/2026: báo cáo bị trả lại → TaskExecution phải hạ cờ để việc thu dọn không duyệt bằng báo cáo cũ.
        var submitted = await Submit().HandleAsync(Report());
        var revised = await Revise().HandleAsync(new RequestReportRevisionCommand(submitted.Id, null, "Đếm lại số dây còn"));

        revised.Status.Should().Be(MaterialReportStatus.RevisionRequired);
        var published = _events.Events.Last().Payload.Should().BeOfType<MaterialReportRevisionRequested>().Which;
        published.TaskId.Should().Be(_task.TaskId);
        published.TaskMaterialReportId.Should().Be(submitted.Id);
        published.RequestedBy.Should().Be(_officer);
        _events.Events.Last().EventType.Should().Be(MaterialReportRevisionRequested.EventType);
    }

    [Fact]
    public async Task List_shows_the_report_to_officers_and_assignees_only()
    {
        await Submit().HandleAsync(Report());

        (await new ListTaskMaterialReportsQueryHandler(Context(Officer()), _reports, Officer()).HandleAsync(_task.TaskId)).Should().ContainSingle();
        (await new ListTaskMaterialReportsQueryHandler(Context(Volunteer()), _reports, Volunteer()).HandleAsync(_task.TaskId)).Should().ContainSingle();
        var stranger = Volunteer(Guid.NewGuid());
        (await Fails(() => new ListTaskMaterialReportsQueryHandler(Context(stranger), _reports, stranger).HandleAsync(_task.TaskId)))
            .Code.Should().Be("TASK_NOT_FOUND");
    }
}

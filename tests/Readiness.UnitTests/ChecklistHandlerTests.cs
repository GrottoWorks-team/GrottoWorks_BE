using BuildingBlocks.Security;
using Readiness.Application.Checklists;
using Readiness.Application.Scope;
using Readiness.Contracts.Events;
using Readiness.Domain;
using Readiness.Domain.Checklists;
using Readiness.Domain.Scope;
using TaskExecution.Contracts.Events;

namespace Readiness.UnitTests;

public sealed class ChecklistHandlerTests
{
    private readonly Guid _parishId = Guid.NewGuid();
    private readonly Guid _leaderId = Guid.NewGuid();
    private readonly Guid _parishUserId = Guid.NewGuid();
    private readonly FakeScopeStore _scopes = new();
    private readonly FakeTaskProjectionStore _tasks = new();
    private readonly FakeReadinessCheckStore _store = new();
    private readonly FakeIntegrationEventPublisher _publisher = new();
    private readonly FakeFileVerifier _files = new();

    private WorkAreaAccess Access(ICurrentUser user) => new(_scopes, user);

    private FakeCurrentUser LeaderUser() => new(_leaderId, GrottoWorksRoles.Leader, _parishId);

    /// <summary>02/12/2026: the parish board defines the checklist and decides readiness.</summary>
    private FakeCurrentUser ParishUser() => new(_parishUserId, GrottoWorksRoles.Parish, _parishId);

    private InspectionCommandHandler Inspection(ICurrentUser user) =>
        new(new ChecklistLoader(_store, Access(user)), _store, _tasks, _publisher, user, _files, new FakeCorrectiveTaskCreator(), new FakeUnitOfWork());

    private SubmitChecklistForReviewCommandHandler Submit(ICurrentUser user) =>
        new(new ChecklistLoader(_store, Access(user)), _store);

    private ReadinessDecisionHandler Decision(ICurrentUser? user = null) =>
        new(new ChecklistLoader(_store, Access(user ?? ParishUser())), _store, _publisher, user ?? ParishUser(), new FakeUnitOfWork(), _tasks);

    private async Task<(WorkAreaScope Scope, ReadinessCheckDto Check)> CreateAsync(
        SeasonStatus seasonStatus = SeasonStatus.Active,
        WorkAreaStatus status = WorkAreaStatus.ReadinessReview)
    {
        // The parish defines the checklist while the season is PLANNING (02/12/2026); the tests then move the season to
        // the status they need (ACTIVE for inspection, ARCHIVED for the read-only case).
        var scope = _scopes.Seed(_parishId, _leaderId, seasonStatus: SeasonStatus.Planning, status: status);
        var check = await new CreateReadinessCheckCommandHandler(Access(ParishUser()), _store).HandleAsync(
            new CreateReadinessCheckCommand(scope.WorkAreaId, "Kiểm tra", [new("Điện an toàn", null, true), new("Hoa", null, false)]));
        if (seasonStatus != SeasonStatus.Planning)
        {
            scope.ApplySeasonStatus(seasonStatus, DateTimeOffset.UtcNow);
        }

        return (scope, check);
    }

    [Fact]
    public async Task Parish_creates_one_checklist_per_work_area()
    {
        var (scope, check) = await CreateAsync(SeasonStatus.Planning);

        check.Status.Should().Be(ChecklistStatus.Planning);
        check.WorkAreaName.Should().Be(scope.Name);
        check.Items.Should().HaveCount(2);

        var again = () => new CreateReadinessCheckCommandHandler(Access(ParishUser()), _store).HandleAsync(
            new CreateReadinessCheckCommand(scope.WorkAreaId, "Lần 2", [new("A", null, true)]));
        (await again.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("READINESS_CHECK_EXISTS");
    }

    [Fact]
    public async Task Leader_can_no_longer_create_or_record_readiness()
    {
        var (scope, check) = await CreateAsync();

        var create = () => new CreateReadinessCheckCommandHandler(Access(LeaderUser()), _store).HandleAsync(
            new CreateReadinessCheckCommand(scope.WorkAreaId, "X", [new("A", null, true)]));
        (await create.Should().ThrowAsync<DomainRuleException>()).Which.Kind.Should().Be(DomainErrorKind.Forbidden);

        var inspect = () => Inspection(LeaderUser()).RecordResultAsync(
            new ItemResultCommand(check.Id, check.Items[0].Id, null, InspectionResult.Passed, null, []));
        (await inspect.Should().ThrowAsync<DomainRuleException>()).Which.Kind.Should().Be(DomainErrorKind.Forbidden);
    }

    [Fact]
    public async Task Another_parish_member_may_decide_but_an_outsider_sees_not_found()
    {
        var (scope, check) = await CreateAsync();
        var other = new FakeCurrentUser(Guid.NewGuid(), GrottoWorksRoles.Parish, _parishId);

        // Any parish member of the parish may write; an outsider of another parish sees 404 instead.
        var inspected = await Inspection(other).RecordResultAsync(
            new ItemResultCommand(check.Id, check.Items[0].Id, null, InspectionResult.Passed, null, []));
        inspected.Status.Should().Be(ItemStatus.Passed);

        var outsider = new FakeCurrentUser(Guid.NewGuid(), GrottoWorksRoles.Parish, Guid.NewGuid());
        var denied = () => new CreateReadinessCheckCommandHandler(Access(outsider), _store).HandleAsync(
            new CreateReadinessCheckCommand(scope.WorkAreaId, "X", [new("A", null, true)]));
        (await denied.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("WORK_AREA_NOT_FOUND");
    }

    [Fact]
    public async Task Checklist_definition_is_frozen_after_activation()
    {
        var (scope, _) = await CreateAsync();
        var planning = _scopes.Seed(_parishId, _leaderId, null, "Hang đá mới", SeasonStatus.Planning, WorkAreaStatus.Planned);

        var created = await new CreateReadinessCheckCommandHandler(Access(ParishUser()), _store).HandleAsync(
            new CreateReadinessCheckCommand(planning.WorkAreaId, "Kiểm tra", [new("Điện", null, true)]));
        created.Status.Should().Be(ChecklistStatus.Planning);

        var running = () => new CreateReadinessCheckCommandHandler(Access(ParishUser()), _store).HandleAsync(
            new CreateReadinessCheckCommand(scope.WorkAreaId, "X", [new("A", null, true)]));
        (await running.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("WORK_AREA_SCOPE_DENIED");
    }

    [Fact]
    public async Task Checklist_of_another_parish_is_not_found()
    {
        var (_, check) = await CreateAsync();
        var outsider = new FakeCurrentUser(Guid.NewGuid(), GrottoWorksRoles.Parish, Guid.NewGuid());

        var get = () => new ChecklistDefinitionHandler(new ChecklistLoader(_store, Access(outsider)), _store).GetAsync(check.Id);

        (await get.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("READINESS_CHECK_NOT_FOUND");
    }

    [Fact]
    public async Task Archived_season_is_read_only()
    {
        var (_, check) = await CreateAsync();
        _scopes.Scopes[0].ApplySeasonStatus(SeasonStatus.Archived, DateTimeOffset.UtcNow);

        var inspect = () => Inspection(ParishUser()).RecordResultAsync(
            new ItemResultCommand(check.Id, check.Items[0].Id, null, InspectionResult.Passed, null, []));

        (await inspect.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("SEASON_READ_ONLY");
    }

    [Fact]
    public async Task Stale_version_is_rejected()
    {
        var (_, check) = await CreateAsync(SeasonStatus.Planning);

        var replace = () => new ChecklistDefinitionHandler(new ChecklistLoader(_store, Access(ParishUser())), _store)
            .ReplaceItemsAsync(new ReplaceItemsCommand(check.Id, check.Version + 5, [new("A", null, true)]));

        (await replace.Should().ThrowAsync<DomainRuleException>()).Which.Kind.Should().Be(DomainErrorKind.PreconditionFailed);
    }

    [Fact]
    public async Task Failed_result_publishes_item_failed_and_keeps_evidence()
    {
        var (scope, check) = await CreateAsync();
        var file = Guid.NewGuid();

        var item = await Inspection(ParishUser()).RecordResultAsync(
            new ItemResultCommand(check.Id, check.Items[0].Id, check.Version, InspectionResult.Failed, "Dây hở", [file]));

        item.Status.Should().Be(ItemStatus.Failed);
        item.EvidenceFileIds.Should().Equal(file);
        var published = _publisher.Events.Should().ContainSingle().Which;
        published.EventType.Should().Be(ReadinessItemFailed.EventType);
        published.Payload.Should().BeOfType<ReadinessItemFailed>().Which.WorkAreaId.Should().Be(scope.WorkAreaId);
    }

    [Fact]
    public async Task Corrective_task_must_be_an_open_corrective_task_of_the_area()
    {
        var (scope, check) = await CreateAsync();
        var handler = Inspection(ParishUser());
        await handler.RecordResultAsync(new ItemResultCommand(check.Id, check.Items[0].Id, null, InspectionResult.Failed, null, []));

        var missing = () => handler.LinkCorrectiveTaskAsync(new LinkCorrectiveTaskCommand(check.Id, check.Items[0].Id, null, null));
        (await missing.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("CORRECTIVE_TASK_DEFINITION_REQUIRED");

        var workTask = _tasks.Seed(scope.WorkAreaId, ProjectedTaskType.Work);
        var wrongType = () => handler.LinkCorrectiveTaskAsync(new LinkCorrectiveTaskCommand(check.Id, check.Items[0].Id, null, workTask.TaskId));
        (await wrongType.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("CORRECTIVE_TASK_INVALID");

        var otherArea = _tasks.Seed(Guid.NewGuid());
        var wrongArea = () => handler.LinkCorrectiveTaskAsync(new LinkCorrectiveTaskCommand(check.Id, check.Items[0].Id, null, otherArea.TaskId));
        (await wrongArea.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("CORRECTIVE_TASK_INVALID");

        var corrective = _tasks.Seed(scope.WorkAreaId);
        var linked = await handler.LinkCorrectiveTaskAsync(new LinkCorrectiveTaskCommand(check.Id, check.Items[0].Id, null, corrective.TaskId));
        linked.Status.Should().Be(ItemStatus.CorrectiveAction);
        linked.CorrectiveTaskId.Should().Be(corrective.TaskId);
    }

    [Fact]
    public async Task Leader_of_the_area_can_link_the_corrective_task()
    {
        var (scope, check) = await CreateAsync();
        await Inspection(ParishUser()).RecordResultAsync(
            new ItemResultCommand(check.Id, check.Items[0].Id, null, InspectionResult.Failed, null, []));

        // 03/12/2026 (BR-66): remediating a failed item belongs to the work-area leader.
        var corrective = _tasks.Seed(scope.WorkAreaId);
        var linked = await Inspection(LeaderUser()).LinkCorrectiveTaskAsync(
            new LinkCorrectiveTaskCommand(check.Id, check.Items[0].Id, null, corrective.TaskId));
        linked.Status.Should().Be(ItemStatus.CorrectiveAction);
        linked.CorrectiveTaskId.Should().Be(corrective.TaskId);

        var otherLeader = new FakeCurrentUser(Guid.NewGuid(), GrottoWorksRoles.Leader, _parishId);
        var denied = () => Inspection(otherLeader).LinkCorrectiveTaskAsync(
            new LinkCorrectiveTaskCommand(check.Id, check.Items[0].Id, null, corrective.TaskId));
        (await denied.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("WORK_AREA_SCOPE_DENIED");
    }

    [Fact]
    public async Task Leader_creates_the_corrective_task_through_the_readiness_handler()
    {
        var (_, check) = await CreateAsync();
        await Inspection(ParishUser()).RecordResultAsync(
            new ItemResultCommand(check.Id, check.Items[0].Id, null, InspectionResult.Failed, null, []));

        var definition = new CorrectiveTaskDefinition(Guid.NewGuid(), "Sửa lan can", null, null, "MEDIUM", 120, 1, null,
            DateTimeOffset.UtcNow.AddDays(3));
        var linked = await Inspection(LeaderUser()).LinkCorrectiveTaskAsync(
            new LinkCorrectiveTaskCommand(check.Id, check.Items[0].Id, null, null, definition));

        linked.Status.Should().Be(ItemStatus.CorrectiveAction);
        linked.CorrectiveTaskId.Should().NotBeNull();
    }

    [Fact]
    public async Task Completed_corrective_task_moves_the_item_to_recheck()
    {
        var (scope, check) = await CreateAsync();
        var handler = Inspection(ParishUser());
        await handler.RecordResultAsync(new ItemResultCommand(check.Id, check.Items[0].Id, null, InspectionResult.Failed, null, []));
        var corrective = _tasks.Seed(scope.WorkAreaId);
        await handler.LinkCorrectiveTaskAsync(new LinkCorrectiveTaskCommand(check.Id, check.Items[0].Id, null, corrective.TaskId));

        var apply = new ApplyTaskSnapshotHandler(_tasks, _scopes, new CorrectiveTaskSync(_store));
        await apply.HandleAsync(new TaskSnapshot(corrective.TaskId, scope.WorkAreaId, "Sửa dây điện", ProjectedTaskType.Corrective,
            ProjectedTaskStatus.Completed, null, [], 2));

        _store.Checklists[0].Items[0].Status.Should().Be(ItemStatus.Recheck);

        var rechecked = await handler.RecheckAsync(new ItemResultCommand(check.Id, check.Items[0].Id, null, InspectionResult.Passed, null, []));
        rechecked.Status.Should().Be(ItemStatus.Passed);
    }

    [Fact]
    public async Task Volunteer_of_the_corrective_task_attaches_evidence_others_cannot()
    {
        var (scope, check) = await CreateAsync();
        var volunteerId = Guid.NewGuid();
        var handler = Inspection(ParishUser());
        await handler.RecordResultAsync(new ItemResultCommand(check.Id, check.Items[0].Id, null, InspectionResult.Failed, null, []));
        var corrective = _tasks.Seed(scope.WorkAreaId, assignees: volunteerId);
        await handler.LinkCorrectiveTaskAsync(new LinkCorrectiveTaskCommand(check.Id, check.Items[0].Id, null, corrective.TaskId));

        AttachEvidenceCommandHandler Attach(Guid userId) =>
            new(new ChecklistLoader(_store, Access(new FakeCurrentUser(userId, GrottoWorksRoles.Volunteer, _parishId))), _store, _tasks,
                new FakeCurrentUser(userId, GrottoWorksRoles.Volunteer, _parishId), _files);

        var item = await Attach(volunteerId).HandleAsync(new AttachEvidenceCommand(check.Id, check.Items[0].Id, [Guid.NewGuid()]));
        item.EvidenceFileIds.Should().ContainSingle();

        var stranger = () => Attach(Guid.NewGuid()).HandleAsync(new AttachEvidenceCommand(check.Id, check.Items[0].Id, [Guid.NewGuid()]));
        (await stranger.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("READINESS_EVIDENCE_DENIED");

        // Volunteers of another item's task (none here) or an item without a corrective task are denied too.
        var noTask = () => Attach(volunteerId).HandleAsync(new AttachEvidenceCommand(check.Id, check.Items[1].Id, [Guid.NewGuid()]));
        (await noTask.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("READINESS_EVIDENCE_DENIED");
    }

    [Fact]
    public async Task Confirm_publishes_area_ready_and_parish_can_reopen()
    {
        var (_, check) = await CreateAsync();
        await Inspection(ParishUser()).RecordResultAsync(new ItemResultCommand(check.Id, check.Items[0].Id, null, InspectionResult.Passed, null, []));

        var decision = Decision();
        var ready = await decision.ConfirmAsync(new CheckCommand(check.Id, null));
        ready.Status.Should().Be(ChecklistStatus.Ready);
        _publisher.Events.Should().ContainSingle(e => e.EventType == ReadinessAreaReady.EventType);

        var parish = new FakeCurrentUser(Guid.NewGuid(), GrottoWorksRoles.Parish, _parishId);
        var parishDecision = Decision(parish);
        var reopened = await parishDecision.ReopenAsync(new CheckCommand(check.Id, null, "Mưa làm hỏng đèn"));

        reopened.Status.Should().Be(ChecklistStatus.Reopened);
        reopened.ReopenReason.Should().Be("Mưa làm hỏng đèn");
        _publisher.Events.Should().ContainSingle(e => e.EventType == ReadinessAreaReopened.EventType);
    }

    [Fact]
    public async Task Leader_submits_for_review_only_when_every_mandatory_item_has_evidence()
    {
        var (_, check) = await CreateAsync();

        var noEvidence = () => Submit(LeaderUser()).HandleAsync(new CheckCommand(check.Id, null));
        (await noEvidence.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("READINESS_EVIDENCE_MISSING");

        var attach = new AttachEvidenceCommandHandler(new ChecklistLoader(_store, Access(LeaderUser())), _store, _tasks, LeaderUser(), _files);
        await attach.HandleAsync(new AttachEvidenceCommand(check.Id, check.Items[0].Id, [Guid.NewGuid()]));

        var submitted = await Submit(LeaderUser()).HandleAsync(new CheckCommand(check.Id, null));
        submitted.Status.Should().Be(ChecklistStatus.InReview);

        // The parish still decides PASSED/FAILED and confirms.
        var record = () => Inspection(LeaderUser()).RecordResultAsync(
            new ItemResultCommand(check.Id, check.Items[0].Id, null, InspectionResult.Passed, null, []));
        (await record.Should().ThrowAsync<DomainRuleException>()).Which.Kind.Should().Be(DomainErrorKind.Forbidden);
    }

    [Fact]
    public async Task Failed_result_confirm_and_reopen_write_state_and_event_in_one_unit_of_work()
    {
        // readiness.area.ready lost after the READY commit used to leave the Parish work area in READINESS_REVIEW.
        var (_, check) = await CreateAsync();
        var unitOfWork = new FakeUnitOfWork();
        var publishedOutside = new List<int>();
        _publisher.BeforePublish = () => { if (!unitOfWork.IsActive) publishedOutside.Add(_publisher.Events.Count); };
        var inspection = new InspectionCommandHandler(new ChecklistLoader(_store, Access(ParishUser())), _store, _tasks, _publisher, ParishUser(),
            _files, new FakeCorrectiveTaskCreator(), unitOfWork);
        var decision = new ReadinessDecisionHandler(new ChecklistLoader(_store, Access(ParishUser())), _store, _publisher, ParishUser(), unitOfWork, _tasks);

        await inspection.RecordResultAsync(new ItemResultCommand(check.Id, check.Items[1].Id, null, InspectionResult.Failed, null, []));
        await inspection.RecordResultAsync(new ItemResultCommand(check.Id, check.Items[0].Id, null, InspectionResult.Passed, null, []));
        await decision.ConfirmAsync(new CheckCommand(check.Id, null));
        await decision.ReopenAsync(new CheckCommand(check.Id, null, "Mưa làm hỏng đèn"));

        _publisher.Events.Select(e => e.EventType).Should().Contain([ReadinessItemFailed.EventType, ReadinessAreaReady.EventType, ReadinessAreaReopened.EventType]);
        publishedOutside.Should().BeEmpty();
    }

    [Fact]
    public async Task Confirm_is_blocked_while_a_mandatory_item_is_not_passed()
    {
        var (_, check) = await CreateAsync();
        await Inspection(ParishUser()).RecordResultAsync(new ItemResultCommand(check.Id, check.Items[1].Id, null, InspectionResult.Passed, null, []));

        var confirm = () => Decision().ConfirmAsync(new CheckCommand(check.Id, null));

        (await confirm.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("READINESS_MANDATORY_NOT_PASSED");
        _publisher.Events.Should().BeEmpty();
    }

    [Fact]
    public async Task Season_readiness_summarises_every_work_area_of_the_parish()
    {
        var (scope, check) = await CreateAsync();
        _scopes.Seed(_parishId, Guid.NewGuid(), scope.SeasonId, "Đường kiệu");
        _scopes.Seed(Guid.NewGuid(), Guid.NewGuid(), scope.SeasonId, "Giáo xứ khác");
        await Inspection(ParishUser()).RecordResultAsync(new ItemResultCommand(check.Id, check.Items[0].Id, null, InspectionResult.Failed, null, []));

        var mo = new FakeCurrentUser(Guid.NewGuid(), GrottoWorksRoles.MaterialOfficer, _parishId);
        var season = await new GetSeasonReadinessQueryHandler(Access(mo), _scopes, _store).HandleAsync(scope.SeasonId);

        season.WorkAreas.Should().Be(2);
        season.ReadyWorkAreas.Should().Be(0);
        var area = season.Areas.Single(row => row.WorkAreaId == scope.WorkAreaId);
        area.ChecklistStatus.Should().Be(ChecklistStatus.NeedsCorrection);
        area.FailedItems.Should().Be(1);
        area.PendingItems.Should().Be(1);
        season.Areas.Single(row => row.WorkAreaName == "Đường kiệu").ReadinessCheckId.Should().BeNull();

        var unknown = () => new GetSeasonReadinessQueryHandler(Access(mo), _scopes, _store).HandleAsync(Guid.NewGuid());
        (await unknown.Should().ThrowAsync<DomainRuleException>()).Which.Kind.Should().Be(DomainErrorKind.NotFound);
    }

    [Fact]
    public async Task Confirm_needs_the_work_area_in_readiness_review()
    {
        var (_, check) = await CreateAsync(status: WorkAreaStatus.InProgress);
        await Inspection(ParishUser()).RecordResultAsync(new ItemResultCommand(check.Id, check.Items[0].Id, null, InspectionResult.Passed, null, []));

        var confirm = () => Decision().ConfirmAsync(new CheckCommand(check.Id, null));

        (await confirm.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("WORK_AREA_NOT_IN_READINESS_REVIEW");
        _store.Checklists[0].Status.Should().Be(ChecklistStatus.InReview);
    }

    [Fact]
    public async Task Reopened_area_can_be_confirmed_once_every_task_is_completed()
    {
        // 07/12/2026: after a reopen the leader resubmits the checklist without raising a corrective task. The area then
        // stays NEEDS_CORRECTION, so the area status alone used to block the parish forever (WORK_AREA_NOT_IN_READINESS_REVIEW).
        var (scope, check) = await CreateAsync(status: WorkAreaStatus.NeedsCorrection);
        await Inspection(ParishUser()).RecordResultAsync(new ItemResultCommand(check.Id, check.Items[0].Id, null, InspectionResult.Passed, null, []));
        _tasks.Seed(scope.WorkAreaId, ProjectedTaskType.Work, ProjectedTaskStatus.Completed);
        _tasks.Seed(scope.WorkAreaId, ProjectedTaskType.Corrective, ProjectedTaskStatus.Cancelled);

        var ready = await Decision().ConfirmAsync(new CheckCommand(check.Id, null));

        ready.Status.Should().Be(ChecklistStatus.Ready);
        _publisher.Events.Should().ContainSingle(e => e.EventType == ReadinessAreaReady.EventType);
    }

    [Fact]
    public async Task Reopened_area_stays_blocked_while_corrective_work_is_open()
    {
        var (scope, check) = await CreateAsync(status: WorkAreaStatus.NeedsCorrection);
        await Inspection(ParishUser()).RecordResultAsync(new ItemResultCommand(check.Id, check.Items[0].Id, null, InspectionResult.Passed, null, []));
        _tasks.Seed(scope.WorkAreaId, ProjectedTaskType.Corrective, ProjectedTaskStatus.InProgress);

        var confirm = () => Decision().ConfirmAsync(new CheckCommand(check.Id, null));

        (await confirm.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("WORK_AREA_NOT_IN_READINESS_REVIEW");
        _publisher.Events.Should().BeEmpty();
    }

    [Fact]
    public async Task Reopened_area_can_be_confirmed_while_cleanup_is_still_running()
    {
        // 07/12/2026: thu dọn cuối mùa (DISMANTLE) không phải điều kiện hoàn thành khu (BR-73, F-TSK-24) nên nó không
        // được chặn xác nhận sẵn sàng — đúng cách ParishCoordination bỏ qua DISMANTLE khi reconcile.
        var (scope, check) = await CreateAsync(status: WorkAreaStatus.NeedsCorrection);
        await Inspection(ParishUser()).RecordResultAsync(new ItemResultCommand(check.Id, check.Items[0].Id, null, InspectionResult.Passed, null, []));
        _tasks.Seed(scope.WorkAreaId, ProjectedTaskType.Work, ProjectedTaskStatus.Completed);
        _tasks.Seed(scope.WorkAreaId, ProjectedTaskType.Dismantle, ProjectedTaskStatus.InProgress);

        var ready = await Decision().ConfirmAsync(new CheckCommand(check.Id, null));

        ready.Status.Should().Be(ChecklistStatus.Ready);
    }

    [Fact]
    public async Task Corrective_task_completed_event_moves_the_item_to_recheck()
    {
        var (scope, check) = await CreateAsync();
        var handler = Inspection(ParishUser());
        await handler.RecordResultAsync(new ItemResultCommand(check.Id, check.Items[0].Id, null, InspectionResult.Failed, null, []));
        var corrective = _tasks.Seed(scope.WorkAreaId);
        await handler.LinkCorrectiveTaskAsync(new LinkCorrectiveTaskCommand(check.Id, check.Items[0].Id, null, corrective.TaskId));

        var completed = new TaskIntegrationEvent(Guid.NewGuid(), TaskEventTypes.StatusChanged, 1, DateTimeOffset.UtcNow, "c", Guid.NewGuid(),
            scope.ParishId, scope.SeasonId, "task", corrective.TaskId, 2,
            System.Text.Json.JsonSerializer.SerializeToElement(new { taskId = corrective.TaskId, status = "COMPLETED" }));
        (await new ApplyTaskEventHandler(_tasks, new CorrectiveTaskSync(_store)).HandleAsync(completed)).Should().BeTrue();

        _store.Checklists[0].Items[0].Status.Should().Be(ItemStatus.Recheck);
    }

    [Theory]
    [InlineData(false, InspectionResult.Passed)]
    [InlineData(false, InspectionResult.Failed)]
    [InlineData(true, InspectionResult.Passed)]
    [InlineData(true, InspectionResult.Failed)]
    public async Task Evidence_must_be_a_completed_readiness_upload_of_the_caller(bool recheck, InspectionResult result)
    {
        var (_, check) = await CreateAsync();
        var checklist = _store.Checklists[0];
        var item = checklist.Items[0];
        if (recheck)
        {
            checklist.RecordResult(item.ReadinessItemId, InspectionResult.Failed, "Original inspection", _leaderId, DateTimeOffset.UtcNow);
            checklist.LinkCorrectiveTask(item.ReadinessItemId, Guid.NewGuid(), taskCompleted: true);
            item.AttachEvidence([Guid.NewGuid()]);
        }

        var original = ReadinessItemDto.From(item, checklist.Version);
        var originalStatus = checklist.Status;
        var saves = _store.SaveChangesCount;
        var file = Guid.NewGuid();
        _files.Reject = DomainRuleException.Validation("FILE_PURPOSE_MISMATCH", "wrong purpose");

        var handler = Inspection(ParishUser());
        var command = new ItemResultCommand(check.Id, item.ReadinessItemId, checklist.Version, result, "Rejected inspection", [file]);
        var act = () => recheck ? handler.RecheckAsync(command) : handler.RecordResultAsync(command);

        (await act.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("FILE_PURPOSE_MISMATCH");
        item.Status.Should().Be(original.Status, "nothing is recorded when a file is rejected");
        checklist.Status.Should().Be(originalStatus);
        checklist.Version.Should().Be((uint)original.CheckVersion);
        ReadinessItemDto.From(item, checklist.Version).Should().BeEquivalentTo(original);
        _store.SaveChangesCount.Should().Be(saves);
        _publisher.Events.Should().BeEmpty();
        var call = _files.Calls.Should().ContainSingle().Subject;
        call.Ids.Should().Equal(file);
        (call.Purpose, call.Uploader).Should().Be(("READINESS_EVIDENCE", _parishUserId));
    }
}

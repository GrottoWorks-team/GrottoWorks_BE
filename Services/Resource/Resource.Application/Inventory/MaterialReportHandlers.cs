using BuildingBlocks.Security;
using Resource.Application.Abstractions;
using Resource.Application.Catalog;
using Resource.Application.Scope;
using Resource.Application.Shortages;
using Resource.Contracts.Events;
using Resource.Domain;
using Resource.Domain.Inventory;
using Resource.Domain.Scope;

namespace Resource.Application.Inventory;

public sealed record TaskMaterialReportItemDto(
    Guid Id,
    Guid MaterialAllocationItemId,
    Guid MaterialId,
    string MaterialCode,
    string MaterialName,
    string Unit,
    decimal AllocatedQuantity,
    decimal ReportedRemainingQuantity,
    decimal ReportedDamagedQuantity,
    decimal ReportedLostQuantity,
    decimal? VerifiedRemainingQuantity,
    decimal? VerifiedDamagedQuantity,
    decimal? VerifiedLostQuantity,
    decimal? UsedQuantity,
    string? Note);

/// <summary><c>TaskMaterialReport</c> (API Contract v1.3.2).</summary>
public sealed record TaskMaterialReportDto(
    Guid Id,
    Guid TaskId,
    string TaskName,
    string TaskType,
    Guid WorkAreaId,
    Guid ReportedBy,
    Guid? VerifiedBy,
    MaterialReportStatus Status,
    string? Note,
    string? RevisionReason,
    DateTimeOffset ReportedAt,
    DateTimeOffset? VerifiedAt,
    IReadOnlyList<TaskMaterialReportItemDto> Items,
    long Version);

public sealed record SubmitMaterialReportCommand(Guid TaskId, IReadOnlyList<ReportedLineInput> Items, string? Note);

public sealed record VerifyMaterialReportCommand(Guid ReportId, long? Version, IReadOnlyList<VerifiedLineInput> Items);

public sealed record RequestReportRevisionCommand(Guid ReportId, long? Version, string? Reason);

public interface ITaskMaterialReportStore
{
    /// <summary>Tracked, with items.</summary>
    Task<TaskMaterialReport?> GetAsync(Guid reportId, CancellationToken cancellationToken = default);

    /// <summary>Tracked, with items — at most one per task.</summary>
    Task<TaskMaterialReport?> GetByTaskAsync(Guid taskId, CancellationToken cancellationToken = default);

    void Add(TaskMaterialReport report);

    /// <summary>Saves the unit of work, including ledger rows appended to the same context.</summary>
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}

/// <summary>Loads the task of a report with its allocation items and the caller's view of the work area.</summary>
public sealed class MaterialReportContext(
    ITaskProjectionStore tasks,
    IAllocationStore allocations,
    IMaterialCatalogStore catalog,
    WorkAreaAccess access)
{
    public async Task<(TaskProjection Task, WorkAreaScope Scope)> TaskAsync(Guid taskId, CancellationToken cancellationToken)
    {
        var task = await tasks.GetAsync(taskId, cancellationToken)
            ?? throw DomainRuleException.NotFound("TASK_NOT_FOUND", "The task does not exist.");
        try
        {
            return (task, await access.ForReadAsync(task.WorkAreaId, cancellationToken));
        }
        catch (DomainRuleException exception) when (exception.Kind == DomainErrorKind.NotFound)
        {
            throw DomainRuleException.NotFound("TASK_NOT_FOUND", "The task does not exist.");
        }
    }

    public async Task<IReadOnlyDictionary<Guid, MaterialAllocationItem>> AllocationItemsAsync(Guid taskId, CancellationToken cancellationToken) =>
        (await allocations.ListItemsOfTaskAsync(taskId, cancellationToken)).ToDictionary(item => item.MaterialAllocationItemId);

    public async Task<TaskMaterialReportDto> ToDtoAsync(
        TaskMaterialReport report,
        TaskProjection task,
        IReadOnlyDictionary<Guid, MaterialAllocationItem> allocationItems,
        CancellationToken cancellationToken)
    {
        var materials = (await catalog.GetMaterialsAsync(allocationItems.Values.Select(item => item.MaterialId).Distinct().ToList(), cancellationToken))
            .ToDictionary(material => material.MaterialId);
        return new TaskMaterialReportDto(
            report.TaskMaterialReportId, report.TaskId, task.Name, task.Type.ToString().ToUpperInvariant(), task.WorkAreaId, report.ReportedBy, report.VerifiedBy, report.Status,
            report.Note, report.RevisionReason, report.ReportedAt, report.VerifiedAt,
            report.Items
                .Select(item =>
                {
                    var allocation = allocationItems[item.MaterialAllocationItemId];
                    var material = materials[allocation.MaterialId];
                    decimal? used = item.VerifiedRemaining is { } remaining
                        ? allocation.AllocatedQuantity - remaining - item.VerifiedDamaged!.Value - item.VerifiedLost!.Value
                        : null;
                    return new TaskMaterialReportItemDto(item.TaskMaterialReportItemId, item.MaterialAllocationItemId, allocation.MaterialId,
                        material.Code, material.Name, material.Unit, allocation.AllocatedQuantity, item.ReportedRemaining, item.ReportedDamaged,
                        item.ReportedLost, item.VerifiedRemaining, item.VerifiedDamaged, item.VerifiedLost, used, item.Note);
                })
                .OrderBy(item => item.MaterialName, StringComparer.CurrentCulture)
                .ToList(),
            report.Version);
    }

    public static IReadOnlyList<MaterialReportLine> Lines(
        TaskMaterialReport report,
        IReadOnlyDictionary<Guid, MaterialAllocationItem> allocationItems,
        bool verified) =>
        report.Items
            .Select(item => new MaterialReportLine(
                item.TaskMaterialReportItemId, item.MaterialAllocationItemId, allocationItems[item.MaterialAllocationItemId].MaterialId,
                allocationItems[item.MaterialAllocationItemId].AllocatedQuantity,
                verified ? item.VerifiedRemaining!.Value : item.ReportedRemaining,
                verified ? item.VerifiedDamaged!.Value : item.ReportedDamaged,
                verified ? item.VerifiedLost!.Value : item.ReportedLost))
            .ToList();
}

/// <summary>
/// F-RES-17 <c>submitTaskMaterialReport</c>: one line per allocation item of the task (BR-45). A report sent back for
/// revision is resubmitted in place; otherwise one report per task.
/// <list type="bullet">
/// <item>COMPLETED task (BR-44): a VOLUNTEER with an ACCEPTED assignment on the task, or the LEADER who owns the task
/// (<c>created_by_user_id</c> — in a parish the leader of the task holds the leftover tools once the work is done,
/// 02/12/2026).</item>
/// <item>CANCELLED task holding allocated materials (V-04): an assignee, or the MATERIAL OFFICER of the work area —
/// a task cancelled before anyone accepted it has no assignee to report.</item>
/// </list>
/// Either way the officer verifies, and only the verified remainder goes back to the work area's stock (BR-49).
/// </summary>
public sealed class SubmitMaterialReportCommandHandler(
    MaterialReportContext context,
    ITaskMaterialReportStore store,
    IIntegrationEventPublisher publisher,
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork)
{
    public Task<TaskMaterialReportDto> HandleAsync(SubmitMaterialReportCommand command, CancellationToken cancellationToken = default) =>
        unitOfWork.ExecuteAsync(() => HandleInTransactionAsync(command, cancellationToken), cancellationToken);

    private async Task<TaskMaterialReportDto> HandleInTransactionAsync(SubmitMaterialReportCommand command, CancellationToken cancellationToken)
    {
        var (task, scope) = await context.TaskAsync(command.TaskId, cancellationToken);
        var isAssignee = currentUser.Role == GrottoWorksRoles.Volunteer && task.AssigneeUserIds.Contains(currentUser.UserId);
        var isOfficer = currentUser.Role == GrottoWorksRoles.MaterialOfficer && scope.MaterialOfficerUserId == currentUser.UserId;
        // 02/12/2026: leader CỦA VIỆC (người lập/phụ trách task) báo cáo vật tư dư — không phải trưởng khu.
        var isTaskLeader = currentUser.Role == GrottoWorksRoles.Leader && task.CreatedByUserId == currentUser.UserId;
        var cancelled = task.Status == ProjectedTaskStatus.Cancelled;
        if (!isAssignee && !isTaskLeader && !(cancelled && isOfficer))
        {
            throw DomainRuleException.Forbidden("MATERIAL_REPORT_NOT_ASSIGNEE",
                "Only a volunteer assigned to the task, the leader who owns the task, or the material officer of a cancelled task can report its materials.");
        }

        // 03/12/2026: a DISMANTLE task in review must file its material report *before* the completion approval
        // (TaskExecution blocks approving it otherwise), so Submitted is allowed for that task type.
        var dismantleInReview = task.Type == ProjectedTaskType.Dismantle && task.Status == ProjectedTaskStatus.Submitted;
        if (task.Status != ProjectedTaskStatus.Completed && !cancelled && !dismantleInReview)
        {
            throw new DomainRuleException("TASK_NOT_COMPLETED", "The leader must complete or cancel the task before its material report (BR-44).");
        }

        WorkAreaAccess.EnsureWritable(scope);
        var allocationItems = await context.AllocationItemsAsync(task.TaskId, cancellationToken);
        var allocated = allocationItems.ToDictionary(pair => pair.Key, pair => pair.Value.AllocatedQuantity);
        // Nothing allocated to a dismantle task is still a valid “no recovered materials” report.
        var allowEmpty = task.Type == ProjectedTaskType.Dismantle && allocated.Count == 0;

        var now = DateTimeOffset.UtcNow;
        var report = await store.GetByTaskAsync(task.TaskId, cancellationToken);
        if (report is null)
        {
            report = TaskMaterialReport.Submit(task.TaskId, currentUser.UserId, allocated, command.Items, command.Note, now, allowEmpty);
            store.Add(report);
        }
        else
        {
            report.Resubmit(currentUser.UserId, allocated, command.Items, command.Note, now, allowEmpty);
        }

        await store.SaveChangesAsync(cancellationToken);
        await publisher.PublishAsync(
            MaterialReportSubmitted.EventType,
            MaterialReportSubmitted.Version,
            new MaterialReportSubmitted(report.TaskMaterialReportId, task.TaskId, task.WorkAreaId, scope.ParishId, report.ReportedBy,
                scope.MaterialOfficerUserId, MaterialReportContext.Lines(report, allocationItems, verified: false), report.ReportedAt),
            "task_material_report",
            report.TaskMaterialReportId,
            cancellationToken);
        return await context.ToDtoAsync(report, task, allocationItems, cancellationToken);
    }
}

/// <summary>F-RES-17 <c>listTaskMaterialReports</c> (LEADER, MO of the parish; VOLUNTEER assigned to the task).</summary>
public sealed class ListTaskMaterialReportsQueryHandler(MaterialReportContext context, ITaskMaterialReportStore store, ICurrentUser currentUser)
{
    public async Task<IReadOnlyList<TaskMaterialReportDto>> HandleAsync(Guid taskId, CancellationToken cancellationToken = default)
    {
        var (task, _) = await context.TaskAsync(taskId, cancellationToken);
        if (currentUser.Role == GrottoWorksRoles.Volunteer && !task.AssigneeUserIds.Contains(currentUser.UserId))
        {
            throw DomainRuleException.NotFound("TASK_NOT_FOUND", "The task does not exist.");
        }

        var report = await store.GetByTaskAsync(taskId, cancellationToken);
        if (report is null)
        {
            return [];
        }

        return [await context.ToDtoAsync(report, task, await context.AllocationItemsAsync(taskId, cancellationToken), cancellationToken)];
    }
}

/// <summary>
/// F-RES-17 <c>verifyTaskMaterialReport</c> (MO of the task's work area, BR-47): verified values for every item; verified
/// remaining goes back to the same work area's stock as <c>TASK_RETURN</c> (reference <c>TASK_MATERIAL_REPORT_ITEM</c>,
/// posted once — BR-49); damaged and lost never do (BR-50); allocations stay untouched (BR-51). One transaction.
/// </summary>
public sealed class VerifyMaterialReportCommandHandler(
    MaterialReportContext context,
    ITaskMaterialReportStore store,
    IInventoryStore inventory,
    ShortageTracker shortages,
    WorkAreaAccess access,
    IIntegrationEventPublisher publisher,
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork)
{
    public Task<TaskMaterialReportDto> HandleAsync(VerifyMaterialReportCommand command, CancellationToken cancellationToken = default) =>
        unitOfWork.ExecuteAsync(() => HandleInTransactionAsync(command, cancellationToken), cancellationToken);

    private async Task<TaskMaterialReportDto> HandleInTransactionAsync(VerifyMaterialReportCommand command, CancellationToken cancellationToken)
    {
        var report = await store.GetAsync(command.ReportId, cancellationToken) ?? throw NotFound();
        var (task, _) = await context.TaskAsync(report.TaskId, cancellationToken);
        var scope = await access.ForMaterialOfficerWriteAsync(task.WorkAreaId, cancellationToken);
        report.EnsureVersion(command.Version);

        var allocationItems = await context.AllocationItemsAsync(task.TaskId, cancellationToken);
        foreach (var item in report.Items)
        {
            item.AttachAllocated(allocationItems[item.MaterialAllocationItemId].AllocatedQuantity);
        }

        var now = DateTimeOffset.UtcNow;
        report.Verify(currentUser.UserId, command.Items, now);

        var before = new List<ShortageTracker.Snapshot>();
        foreach (var item in report.Items.Where(item => item.VerifiedRemaining > 0))
        {
            var materialId = allocationItems[item.MaterialAllocationItemId].MaterialId;
            before.Add(await shortages.CaptureAsync(scope, materialId, cancellationToken));
            inventory.Append(MaterialTransaction.Post(
                scope.WorkAreaId, materialId, TransactionType.TaskReturn, item.VerifiedRemaining!.Value, now, currentUser.UserId,
                null, TransactionReferenceType.TaskMaterialReportItem, item.TaskMaterialReportItemId));
        }

        await store.SaveChangesAsync(cancellationToken);
        foreach (var snapshot in before)
        {
            await shortages.PublishIfChangedAsync(snapshot, cancellationToken);
        }

        await publisher.PublishAsync(
            MaterialReportVerified.EventType,
            MaterialReportVerified.Version,
            new MaterialReportVerified(report.TaskMaterialReportId, task.TaskId, task.WorkAreaId, scope.ParishId, report.ReportedBy,
                currentUser.UserId, MaterialReportContext.Lines(report, allocationItems, verified: true), now),
            "task_material_report",
            report.TaskMaterialReportId,
            cancellationToken);
        return await context.ToDtoAsync(report, task, allocationItems, cancellationToken);
    }

    internal static DomainRuleException NotFound() => DomainRuleException.NotFound("MATERIAL_REPORT_NOT_FOUND", "The material report does not exist.");
}

/// <summary>F-RES-17 <c>requestMaterialReportRevision</c> (MO of the task's work area): send it back with a reason.</summary>
public sealed class RequestReportRevisionCommandHandler(
    MaterialReportContext context,
    ITaskMaterialReportStore store,
    WorkAreaAccess access,
    IIntegrationEventPublisher publisher,
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork)
{
    public Task<TaskMaterialReportDto> HandleAsync(RequestReportRevisionCommand command, CancellationToken cancellationToken = default) =>
        unitOfWork.ExecuteAsync(() => HandleInTransactionAsync(command, cancellationToken), cancellationToken);

    private async Task<TaskMaterialReportDto> HandleInTransactionAsync(RequestReportRevisionCommand command, CancellationToken cancellationToken)
    {
        var report = await store.GetAsync(command.ReportId, cancellationToken) ?? throw VerifyMaterialReportCommandHandler.NotFound();
        var (task, _) = await context.TaskAsync(report.TaskId, cancellationToken);
        var scope = await access.ForMaterialOfficerWriteAsync(task.WorkAreaId, cancellationToken);
        report.EnsureVersion(command.Version);
        report.RequestRevision(command.Reason);
        await store.SaveChangesAsync(cancellationToken);

        // 03/12/2026: báo cáo bị trả lại không còn được coi là “đã có báo cáo” → việc thu dọn phải nộp lại mới duyệt được.
        await publisher.PublishAsync(
            MaterialReportRevisionRequested.EventType,
            MaterialReportRevisionRequested.Version,
            new MaterialReportRevisionRequested(report.TaskMaterialReportId, task.TaskId, task.WorkAreaId, scope.ParishId,
                currentUser.UserId, command.Reason, DateTimeOffset.UtcNow),
            "task_material_report",
            report.TaskMaterialReportId,
            cancellationToken);
        return await context.ToDtoAsync(report, task, await context.AllocationItemsAsync(task.TaskId, cancellationToken), cancellationToken);
    }
}

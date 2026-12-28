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
    Guid? MaterialAllocationItemId,
    Guid? SelfPurchaseItemId,
    Guid MaterialId,
    string MaterialCode,
    string MaterialName,
    string Unit,
    decimal AllocatedQuantity,
    // 09/12/2026: số vật tư thực sự còn ở hiện trường để đối chiếu — trần của remaining + damaged + lost. Việc thường
    // bằng AllocatedQuantity; việc THU DỌN nhỏ hơn vì đã trừ phần báo cáo khác nghiệm thu (đã trả về kho trước đó).
    decimal ReportableQuantity,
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

/// <summary>One allocated or task-purchased line that must be reconciled at task closeout.</summary>
public sealed record TaskAllocationLineDto(
    Guid? MaterialAllocationItemId,
    Guid? SelfPurchaseItemId,
    Guid MaterialId,
    string MaterialCode,
    string MaterialName,
    string Unit,
    decimal AllocatedQuantity,
    // 09/12/2026: số còn ở hiện trường (trần báo cáo). Việc thu dọn nhỏ hơn AllocatedQuantity vì phần dư đã được
    // nhiệm vụ xây dựng trả về kho ở lần nghiệm thu trước.
    decimal ReportableQuantity);

public sealed record TaskReportSourceLine(
    MaterialReportSourceId SourceId,
    Guid MaterialId,
    // Đã cấp (allocation item) hoặc đã mua trực tiếp cho nhiệm vụ.
    decimal Quantity,
    // 09/12/2026: còn thực sự ở hiện trường = Quantity trừ phần báo cáo khác đã nghiệm thu.
    decimal Reportable);

public sealed record SubmitMaterialReportCommand(Guid TaskId, IReadOnlyList<ReportedLineInput> Items, string? Note);

public sealed record VerifyMaterialReportCommand(Guid ReportId, long? Version, IReadOnlyList<VerifiedLineInput> Items);

public sealed record RequestReportRevisionCommand(Guid ReportId, long? Version, string? Reason);

public interface ITaskMaterialReportStore
{
    /// <summary>Tracked, with items.</summary>
    Task<TaskMaterialReport?> GetAsync(Guid reportId, CancellationToken cancellationToken = default);

    /// <summary>Tracked, with items — at most one per task.</summary>
    Task<TaskMaterialReport?> GetByTaskAsync(Guid taskId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 06/12/2026: những dòng cấp phát đã nằm trong một báo cáo khác (bỏ qua báo cáo <paramref name="excludeReportId"/>).
    /// Báo cáo <b>thu dọn cuối mùa</b> phải phủ toàn bộ vật tư của công trình, nhưng dòng nào đã được báo cáo ở nhiệm vụ
    /// khác thì không đưa vào nữa — tránh MO nghiệm thu hai lần và nhập kho gấp đôi.
    /// </summary>
    Task<IReadOnlyCollection<Guid>> ListReportedAllocationItemIdsAsync(IReadOnlyCollection<Guid> allocationItemIds,
        Guid? excludeReportId, CancellationToken cancellationToken = default);

    Task<IReadOnlyCollection<Guid>> ListReportedSelfPurchaseItemIdsAsync(IReadOnlyCollection<Guid> itemIds,
        Guid? excludeReportId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 09/12/2026: tổng (còn dư + hỏng + mất) mà <b>báo cáo khác đã nghiệm thu</b> cho từng dòng cấp phát. Phần đó đã
    /// rời hiện trường (dư thì về kho, hỏng/mất thì bỏ) nên phải trừ khỏi trần báo cáo — nếu không, nhiệm vụ thu dọn
    /// báo cáo lại đủ số đã cấp và kho khu bị cộng hai lần.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, decimal>> SumVerifiedConsumedAllocationItemsAsync(
        IReadOnlyCollection<Guid> allocationItemIds, Guid? excludeReportId, CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<Guid, decimal>> SumVerifiedConsumedSelfPurchaseItemsAsync(
        IReadOnlyCollection<Guid> itemIds, Guid? excludeReportId, CancellationToken cancellationToken = default);

    void Add(TaskMaterialReport report);

    /// <summary>Saves the unit of work, including ledger rows appended to the same context.</summary>
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}

/// <summary>Loads the task's stock allocations, direct-purchase lines, and the caller's work-area scope.</summary>
public sealed class MaterialReportContext(
    ITaskProjectionStore tasks,
    IAllocationStore allocations,
    ISelfPurchaseStore selfPurchases,
    ITaskMaterialReportStore reports,
    IMaterialCatalogStore catalog,
    WorkAreaAccess access)
{
    public async Task<(TaskProjection Task, WorkAreaScope Scope)> TaskAsync(Guid taskId, CancellationToken cancellationToken, bool managementRead = false)
    {
        var task = await tasks.GetAsync(taskId, cancellationToken)
            ?? throw DomainRuleException.NotFound("TASK_NOT_FOUND", "The task does not exist.");
        try
        {
            return (task, managementRead
                ? await access.ForManagementReadAsync(task.WorkAreaId, cancellationToken)
                : await access.ForReadAsync(task.WorkAreaId, cancellationToken));
        }
        catch (DomainRuleException exception) when (exception.Kind == DomainErrorKind.NotFound)
        {
            throw DomainRuleException.NotFound("TASK_NOT_FOUND", "The task does not exist.");
        }
    }

    /// <summary>
    /// Scope of materials that <paramref name="task"/> must reconcile.
    /// - Regular task: its allocated and task-purchased lines, excluding lines already reported elsewhere.
    /// - Việc <b>thu dọn cuối mùa</b> (DISMANTLE) do trưởng nhóm nhiệm vụ báo cáo: <b>đủ mọi</b> dòng MO đã cấp cho
    ///   các <b>nhiệm vụ</b> của công trình đó, nhưng chỉ tính <b>phần còn thực sự ở hiện trường</b> — xem
    ///   <see cref="ReportableCapsAsync"/>: việc xây dựng đã trả dư về kho thì phần đó không còn để tháo dỡ.
    ///   Phiếu cấp cho khu (không gắn nhiệm vụ) KHÔNG thuộc báo cáo — phần đó MO lập phiếu trả kho tổng.
    /// </summary>
    public async Task<(IReadOnlyDictionary<MaterialReportSourceId, TaskReportSourceLine> Reportable, int AlreadyReported)> ReportScopeAsync(
        TaskProjection task, Guid? excludeReportId, CancellationToken cancellationToken)
    {
        var dismantle = task.Type == ProjectedTaskType.Dismantle;
        var allocationItems = dismantle
            ? await allocations.ListItemsOfWorkAreaTasksAsync(task.WorkAreaId, cancellationToken)
            : await allocations.ListItemsOfTaskAsync(task.TaskId, cancellationToken);
        var receipts = await selfPurchases.ListTaskReceiptsAsync(
            task.WorkAreaId, dismantle ? null : task.TaskId, cancellationToken);
        var candidates = allocationItems
            .Select(item => new TaskReportSourceLine(
                new MaterialReportSourceId(item.MaterialAllocationItemId, null), item.MaterialId, item.AllocatedQuantity, item.AllocatedQuantity))
            .Concat(receipts.SelectMany(receipt => receipt.Items.Select(item => new TaskReportSourceLine(
                new MaterialReportSourceId(null, item.SelfPurchaseItemId), item.MaterialId, item.Quantity, item.Quantity))))
            .ToList();
        candidates = (await WithReportableCapsAsync(candidates, excludeReportId, cancellationToken)).ToList();

        // Việc thu dọn: giữ đủ danh sách cho trưởng nhóm đối chiếu, bỏ dòng đã hết vật tư trên công trình.
        if (dismantle)
        {
            return (candidates.Where(item => item.Reportable > 0).ToDictionary(item => item.SourceId), 0);
        }

        var reportedAllocations = await reports.ListReportedAllocationItemIdsAsync(
            allocationItems.Select(item => item.MaterialAllocationItemId).ToList(), excludeReportId, cancellationToken);
        var purchaseItemIds = receipts.SelectMany(receipt => receipt.Items.Select(item => item.SelfPurchaseItemId)).ToList();
        var reportedPurchases = await reports.ListReportedSelfPurchaseItemIdsAsync(
            purchaseItemIds, excludeReportId, cancellationToken);
        var allocationSet = reportedAllocations.ToHashSet();
        var purchaseSet = reportedPurchases.ToHashSet();
        return (candidates.Where(item =>
                item.SourceId.MaterialAllocationItemId is not { } allocationId || !allocationSet.Contains(allocationId))
            .Where(item => item.SourceId.SelfPurchaseItemId is not { } purchaseId || !purchaseSet.Contains(purchaseId))
            .ToDictionary(item => item.SourceId), allocationSet.Count + purchaseSet.Count);
    }

    /// <summary>
    /// 09/12/2026: trần báo cáo của mỗi dòng = lượng vật tư <b>thực sự còn ở hiện trường</b> = số đã cấp/mua trừ tổng
    /// (còn dư + hỏng + mất) mà <b>báo cáo khác đã nghiệm thu</b>. Nhờ vậy báo cáo thu dọn chỉ đối chiếu phần đã dùng
    /// thật, và tổng các lần trả về kho của một dòng không bao giờ vượt số đã cấp.
    /// </summary>
    public async Task<IReadOnlyList<TaskReportSourceLine>> WithReportableCapsAsync(
        IReadOnlyCollection<TaskReportSourceLine> lines, Guid? excludeReportId, CancellationToken cancellationToken)
    {
        var allocationIds = lines.Where(line => line.SourceId.MaterialAllocationItemId.HasValue)
            .Select(line => line.SourceId.MaterialAllocationItemId!.Value).Distinct().ToList();
        var purchaseIds = lines.Where(line => line.SourceId.SelfPurchaseItemId.HasValue)
            .Select(line => line.SourceId.SelfPurchaseItemId!.Value).Distinct().ToList();
        var consumedAllocations = await reports.SumVerifiedConsumedAllocationItemsAsync(allocationIds, excludeReportId, cancellationToken);
        var consumedPurchases = await reports.SumVerifiedConsumedSelfPurchaseItemsAsync(purchaseIds, excludeReportId, cancellationToken);
        return lines
            .Select(line =>
            {
                var consumed = line.SourceId.MaterialAllocationItemId is { } allocationId
                    ? consumedAllocations.GetValueOrDefault(allocationId)
                    : line.SourceId.SelfPurchaseItemId is { } purchaseId
                        ? consumedPurchases.GetValueOrDefault(purchaseId)
                        : 0m;
                return line with { Reportable = Math.Max(0, line.Quantity - consumed) };
            })
            .ToList();
    }

    public async Task<IReadOnlyDictionary<MaterialReportSourceId, TaskReportSourceLine>> SourcesByIdsAsync(
        IReadOnlyCollection<TaskMaterialReportItem> reportItems,
        Guid? excludeReportId,
        CancellationToken cancellationToken)
    {
        var allocationIds = reportItems.Where(item => item.MaterialAllocationItemId.HasValue)
            .Select(item => item.MaterialAllocationItemId!.Value).Distinct().ToList();
        var purchaseIds = reportItems.Where(item => item.SelfPurchaseItemId.HasValue)
            .Select(item => item.SelfPurchaseItemId!.Value).Distinct().ToList();
        var sources = (await allocations.ListItemsByIdsAsync(allocationIds, cancellationToken))
            .Select(item => new TaskReportSourceLine(
                new MaterialReportSourceId(item.MaterialAllocationItemId, null), item.MaterialId, item.AllocatedQuantity, item.AllocatedQuantity))
            .Concat((await selfPurchases.ListItemsByIdsAsync(purchaseIds, cancellationToken))
                .Select(item => new TaskReportSourceLine(
                    new MaterialReportSourceId(null, item.SelfPurchaseItemId), item.MaterialId, item.Quantity, item.Quantity)))
            .ToList();
        return (await WithReportableCapsAsync(sources, excludeReportId, cancellationToken))
            .ToDictionary(item => item.SourceId);
    }

    /// <summary>
    /// The allocated and task-purchased lines, with catalog names, for the material-report form.
    /// A task's team leader is a VOLUNTEER and cannot read the whole work area's allocations, so the UI gets only the
    /// lines of the task they are assigned to — và với việc thu dọn là toàn bộ dòng của công trình (06/12/2026).
    /// </summary>
    public async Task<IReadOnlyList<TaskAllocationLineDto>> AllocationLinesAsync(TaskProjection task, CancellationToken cancellationToken)
    {
        // 06/12/2026: loại trừ theo báo cáo CỦA CHÍNH VIỆC này — báo cáo bị MO trả lại vẫn phải thấy đủ dòng để nộp lại.
        var own = await reports.GetByTaskAsync(task.TaskId, cancellationToken);
        var items = (await ReportScopeAsync(task, own?.TaskMaterialReportId, cancellationToken)).Reportable.Values.ToList();
        if (items.Count == 0)
        {
            return [];
        }

        var materials = (await catalog.GetMaterialsAsync(items.Select(item => item.MaterialId).Distinct().ToList(), cancellationToken))
            .ToDictionary(material => material.MaterialId);
        return items
            .Select(item =>
            {
                var material = materials[item.MaterialId];
                return new TaskAllocationLineDto(item.SourceId.MaterialAllocationItemId, item.SourceId.SelfPurchaseItemId,
                    item.MaterialId, material.Code, material.Name, material.Unit, item.Quantity, item.Reportable);
            })
            .OrderBy(line => line.MaterialName, StringComparer.CurrentCulture)
            .ToList();
    }

    public async Task<TaskMaterialReportDto> ToDtoAsync(
        TaskMaterialReport report,
        TaskProjection task,
        IReadOnlyDictionary<MaterialReportSourceId, TaskReportSourceLine> sources,
        CancellationToken cancellationToken)
    {
        var materials = (await catalog.GetMaterialsAsync(sources.Values.Select(item => item.MaterialId).Distinct().ToList(), cancellationToken))
            .ToDictionary(material => material.MaterialId);
        return new TaskMaterialReportDto(
            report.TaskMaterialReportId, report.TaskId, task.Name, task.Type.ToString().ToUpperInvariant(), task.WorkAreaId, report.ReportedBy, report.VerifiedBy, report.Status,
            report.Note, report.RevisionReason, report.ReportedAt, report.VerifiedAt,
            report.Items
                .Select(item =>
                {
                    var source = sources[item.SourceId];
                    var material = materials[source.MaterialId];
                    // 09/12/2026: "đã dùng" tính trên phần còn ở hiện trường (việc thu dọn không tính phần dư mà nhiệm
                    // vụ xây dựng đã trả về kho trước đó).
                    decimal? used = item.VerifiedRemaining is { } remaining
                        ? source.Reportable - remaining - item.VerifiedDamaged!.Value - item.VerifiedLost!.Value
                        : null;
                    return new TaskMaterialReportItemDto(item.TaskMaterialReportItemId, item.MaterialAllocationItemId, item.SelfPurchaseItemId,
                        source.MaterialId, material.Code, material.Name, material.Unit, source.Quantity, source.Reportable, item.ReportedRemaining,
                        item.ReportedDamaged, item.ReportedLost, item.VerifiedRemaining, item.VerifiedDamaged, item.VerifiedLost, used, item.Note);
                })
                .OrderBy(item => item.MaterialName, StringComparer.CurrentCulture)
                .ToList(),
            report.Version);
    }

    public static IReadOnlyList<MaterialReportLine> Lines(
        TaskMaterialReport report,
        IReadOnlyDictionary<MaterialReportSourceId, TaskReportSourceLine> sources,
        bool verified) =>
        report.Items
            .Select(item => new MaterialReportLine(
                item.TaskMaterialReportItemId, item.MaterialAllocationItemId, sources[item.SourceId].MaterialId,
                sources[item.SourceId].Quantity,
                verified ? item.VerifiedRemaining!.Value : item.ReportedRemaining,
                verified ? item.VerifiedDamaged!.Value : item.ReportedDamaged,
                verified ? item.VerifiedLost!.Value : item.ReportedLost,
                item.SelfPurchaseItemId))
            .ToList();
}

/// <summary>
/// F-RES-17 <c>submitTaskMaterialReport</c>: one line per allocated or directly purchased item. A report sent back for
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
        var now = DateTimeOffset.UtcNow;
        var report = await store.GetByTaskAsync(task.TaskId, cancellationToken);
        // 06/12/2026: việc THU DỌN báo cáo toàn bộ vật tư đã phân cho công trình (mọi nhiệm vụ của khu),
        // trừ dòng đã có trong báo cáo khác — nếu không sẽ nhập kho hai lần.
        var scopeItems = await context.ReportScopeAsync(task, report?.TaskMaterialReportId, cancellationToken);
        var reportableSources = scopeItems.Reportable;
        // 09/12/2026: validate theo số còn thực sự ở hiện trường (việc thu dọn đã trừ phần nhiệm vụ xây dựng trả dư).
        var allocated = reportableSources.ToDictionary(pair => pair.Key, pair => pair.Value.Reportable);
        if (report is null && task.Type != ProjectedTaskType.Dismantle && scopeItems.AlreadyReported > 0)
        {
            throw new DomainRuleException("MATERIAL_REPORT_ALREADY_REPORTED",
                "Vật tư của việc này đã được nhập lại kho qua báo cáo khác nên không báo cáo lại được.");
        }

        // Nothing left to report on a dismantle task is still a valid “no recovered materials” report.
        var allowEmpty = task.Type == ProjectedTaskType.Dismantle && allocated.Count == 0;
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
                scope.MaterialOfficerUserId, MaterialReportContext.Lines(report, reportableSources, verified: false), report.ReportedAt),
            "task_material_report",
            report.TaskMaterialReportId,
            cancellationToken);
        return await context.ToDtoAsync(report, task, reportableSources, cancellationToken);
    }
}

/// <summary>F-RES-17 <c>listTaskMaterialReports</c> (LEADER, MO of the parish; VOLUNTEER assigned to the task).</summary>
public sealed class ListTaskMaterialReportsQueryHandler(MaterialReportContext context, ITaskMaterialReportStore store, ICurrentUser currentUser)
{
    public async Task<IReadOnlyList<TaskMaterialReportDto>> HandleAsync(Guid taskId, CancellationToken cancellationToken = default)
    {
        var (task, _) = await context.TaskAsync(taskId, cancellationToken, managementRead: true);
        if (currentUser.Role == GrottoWorksRoles.Volunteer && !task.AssigneeUserIds.Contains(currentUser.UserId))
        {
            throw DomainRuleException.NotFound("TASK_NOT_FOUND", "The task does not exist.");
        }

        var report = await store.GetByTaskAsync(taskId, cancellationToken);
        if (report is null)
        {
            return [];
        }

        return [await context.ToDtoAsync(report, task, await context.SourcesByIdsAsync(report.Items, report.TaskMaterialReportId, cancellationToken), cancellationToken)];
    }
}

/// <summary>
/// <c>listTaskAllocationLines</c>: task material lines for the material-report form. Readable by a
/// volunteer assigned to the task (the team leader reports materials), the task/area leader, the material officer and the
/// parish board — never by an unrelated volunteer, so an area's stock is not exposed.
/// </summary>
public sealed class ListTaskAllocationLinesQueryHandler(MaterialReportContext context, ICurrentUser currentUser)
{
    public async Task<IReadOnlyList<TaskAllocationLineDto>> HandleAsync(Guid taskId, CancellationToken cancellationToken = default)
    {
        var (task, scope) = await context.TaskAsync(taskId, cancellationToken);
        var isAssignee = currentUser.Role == GrottoWorksRoles.Volunteer && task.AssigneeUserIds.Contains(currentUser.UserId);
        var isOfficer = currentUser.Role == GrottoWorksRoles.MaterialOfficer && scope.MaterialOfficerUserId == currentUser.UserId;
        var isAreaLeader = currentUser.Role == GrottoWorksRoles.Leader && scope.LeaderUserId == currentUser.UserId;
        var isTaskLeader = currentUser.Role == GrottoWorksRoles.Leader && task.CreatedByUserId == currentUser.UserId;
        var isParish = currentUser.Role is GrottoWorksRoles.Parish or GrottoWorksRoles.Admin;
        if (!isAssignee && !isOfficer && !isAreaLeader && !isTaskLeader && !isParish)
        {
            throw DomainRuleException.NotFound("TASK_NOT_FOUND", "The task does not exist.");
        }

        return await context.AllocationLinesAsync(task, cancellationToken);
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
        var scope = await access.ForMaterialOfficerCloseoutAsync(task.WorkAreaId, cancellationToken);
        report.EnsureVersion(command.Version);

        // 06/12/2026: báo cáo việc THU DỌN chứa dòng cấp phát của các nhiệm vụ khác trong công trình → tra theo id.
        // 09/12/2026: trần của mỗi dòng là phần còn thực sự ở hiện trường (đã trừ phần báo cáo khác nghiệm thu), nên
        // nghiệm thu chỉ cần cộng tồn cho phần dư mà việc này trả về — không bỏ qua cả dòng như trước (bỏ qua khiến
        // vật tư thu hồi cuối mùa không bao giờ vào kho khu).
        var sources = await context.SourcesByIdsAsync(report.Items, report.TaskMaterialReportId, cancellationToken);
        foreach (var item in report.Items)
        {
            item.AttachAllocated(sources[item.SourceId].Reportable);
        }

        var now = DateTimeOffset.UtcNow;
        report.Verify(currentUser.UserId, command.Items, now);

        var before = new List<ShortageTracker.Snapshot>();
        foreach (var item in report.Items.Where(item => item.VerifiedRemaining > 0))
        {
            var materialId = sources[item.SourceId].MaterialId;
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
                currentUser.UserId, MaterialReportContext.Lines(report, sources, verified: true), now),
            "task_material_report",
            report.TaskMaterialReportId,
            cancellationToken);
        return await context.ToDtoAsync(report, task, sources, cancellationToken);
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
        var scope = await access.ForMaterialOfficerCloseoutAsync(task.WorkAreaId, cancellationToken);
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
        return await context.ToDtoAsync(report, task, await context.SourcesByIdsAsync(report.Items, report.TaskMaterialReportId, cancellationToken), cancellationToken);
    }
}

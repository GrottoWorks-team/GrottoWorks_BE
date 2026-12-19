using BuildingBlocks.Security;
using TaskExecution.Application.Users;
using TaskExecution.Contracts.Events;
using TaskExecution.Domain;
using TaskExecution.Domain.Assignments;
using TaskExecution.Domain.Scopes;
using TaskExecution.Domain.Tasks;

namespace TaskExecution.Application.Assignments;

public sealed record TaskApplicationDto(Guid Id, Guid TaskId, Guid VolunteerId, string Status,
    string? Note, int Version, DateTimeOffset? RequestedAt, DateTimeOffset? ReviewedAt, string? Reason)
{
    public static TaskApplicationDto From(TaskAssignment row) => new(row.Id, row.TaskId, row.VolunteerId,
        row.Status switch
        {
            AssignmentStatus.Pending => "PENDING", AssignmentStatus.Declined => "REJECTED",
            AssignmentStatus.Cancelled => "CANCELLED", _ => "APPROVED"
        }, row.Note, row.Version, row.RequestedAt, row.ApprovedAt ?? row.RejectedAt, row.ResponseReason);
}

public sealed partial class AssignmentService
{
    public async Task<AssignmentDto> ApproveApplicationAsync(Guid id, int? version, CancellationToken cancellationToken = default) =>
        AssignmentDto.From(await ReviewApplicationAsync(id, true, null, version, cancellationToken));

    public async Task<TaskApplicationDto> RejectApplicationAsync(Guid id, string reason, int? version, CancellationToken cancellationToken = default) =>
        TaskApplicationDto.From(await ReviewApplicationAsync(id, false, reason, version, cancellationToken));

    private async Task<TaskAssignment> ReviewApplicationAsync(Guid id, bool approve, string? reason, int? version, CancellationToken cancellationToken)
    {
        var applicationInfo = await assignments.GetAsync(id, cancellationToken);
        if (applicationInfo is null || applicationInfo.Type != AssignmentType.Application)
            throw DomainRuleException.NotFound("TASK_APPLICATION_NOT_FOUND", "The application does not exist.");
        return await assignments.InTaskTransactionAsync(applicationInfo.TaskId, async () =>
        {
            var row=await assignments.GetForUpdateAsync(id,cancellationToken)
                ?? throw DomainRuleException.NotFound("TASK_APPLICATION_NOT_FOUND","The application does not exist.");
            var task = await tasks.GetByIdForUpdateAsync(row.TaskId, cancellationToken)
                ?? throw DomainRuleException.NotFound("TASK_NOT_FOUND", "The task does not exist.");
            var (area, _) = await scopeAccess.GetWorkAreaForLeaderWriteAsync(task.WorkAreaId, cancellationToken);
            await users.EnsureCallerAsync(area.ParishId, cancellationToken);
            EnsureVolunteerApplicationAllowed(task);
            task.EnsureRecruitmentAllowed();
            row.EnsureVersion(version);
            if (approve)
            {
                var volunteer = await users.EnsureActiveAsync(row.VolunteerId, area.ParishId, GrottoWorksRoles.Volunteer, cancellationToken);
                var existing = await assignments.ListAsync(task.Id, cancellationToken);
                EnsureCapacity(existing, task.RequiredVolunteerCount, false);
                EnsureSkills(task, volunteer, false);
            }
            row.ReviewApplication(approve, user.UserId, reason, version, DateTimeOffset.UtcNow);
            task.RegisterAssignmentChange(DateTimeOffset.UtcNow);
            events.Record(TaskEventTypes.AssignmentResponded, task, area, new
            {
                assignmentId = row.Id, taskId = task.Id, workAreaId = area.WorkAreaId,
                volunteerUserId = row.VolunteerId, leaderUserId = area.LeaderUserId, assignmentType = "APPLICATION",
                decision = approve ? "ACCEPTED" : "REJECTED", reason = row.ResponseReason
            });
            await assignments.SaveAsync(cancellationToken);
            // 03/12/2026: duyệt đơn của TNV ngoài khu cũng ghi vào yêu cầu hỗ trợ nhân lực đang mở.
            if (approve && directSupportLink is not null)
                await directSupportLink.LinkAsync(task.Id, row.VolunteerId, row.Id, user.UserId, cancellationToken);
            return row;
        }, cancellationToken);
    }

    /// <summary>
    /// P2-7 (01/12/2026): a volunteer withdraws their own pending application (something came up). Until now an
    /// application could only be rejected by the leader, so the slot stayed "registered" while nobody was coming.
    /// </summary>
    public async Task<TaskApplicationDto> CancelApplicationAsync(Guid id, int? version, CancellationToken cancellationToken = default)
    {
        var applicationInfo = await assignments.GetAsync(id, cancellationToken);
        if (applicationInfo is null || applicationInfo.Type != AssignmentType.Application)
            throw DomainRuleException.NotFound("TASK_APPLICATION_NOT_FOUND", "The application does not exist.");
        if (applicationInfo.VolunteerId != user.UserId)
            throw DomainRuleException.Forbidden("TASK_APPLICATION_ACCESS_DENIED", "Only the applicant can withdraw their application.");

        return await assignments.InTaskTransactionAsync(applicationInfo.TaskId, async () =>
        {
            var row = await assignments.GetForUpdateAsync(id, cancellationToken)
                ?? throw DomainRuleException.NotFound("TASK_APPLICATION_NOT_FOUND", "The application does not exist.");
            var task = await tasks.GetByIdForUpdateAsync(row.TaskId, cancellationToken)
                ?? throw DomainRuleException.NotFound("TASK_NOT_FOUND", "The task does not exist.");
            var (area, _) = await scopeAccess.GetWorkAreaForVolunteerWriteAsync(task.WorkAreaId, cancellationToken);
            await users.EnsureCallerAsync(area.ParishId, cancellationToken);
            row.EnsureVersion(version);
            if (row.Status != AssignmentStatus.Pending)
                throw new DomainRuleException("TASK_APPLICATION_INVALID_STATE", "Only a pending application can be withdrawn.");

            row.CancelForTask("Người đăng ký tự huỷ");
            task.RegisterAssignmentChange(DateTimeOffset.UtcNow);
            events.Record(TaskEventTypes.AssignmentResponded, task, area, new
            {
                assignmentId = row.Id, taskId = task.Id, workAreaId = area.WorkAreaId,
                volunteerUserId = row.VolunteerId, leaderUserId = area.LeaderUserId, assignmentType = "APPLICATION",
                decision = "CANCELLED", reason = row.ResponseReason
            });
            await assignments.SaveAsync(cancellationToken);
            return TaskApplicationDto.From(row);
        }, cancellationToken);
    }

    public async Task<TaskApplicationDto> ApplyAsync(Guid taskId, string? note, CancellationToken cancellationToken = default)    {
        return await assignments.InTaskTransactionAsync(taskId, async () =>
        {
            var task = await tasks.GetByIdForUpdateAsync(taskId, cancellationToken)
                ?? throw DomainRuleException.NotFound("TASK_NOT_FOUND", "The task does not exist.");
            var (area, _) = await scopeAccess.GetWorkAreaForVolunteerWriteAsync(task.WorkAreaId, cancellationToken);
            var volunteer = await users.EnsureCallerAsync(area.ParishId, cancellationToken);
            EnsureVolunteerApplicationAllowed(task);
            await EnsureSameCommunityOrSupportAsync(task, area, volunteer, cancellationToken);
            task.EnsureRecruitmentAllowed();
            var existing = await assignments.ListAsync(taskId, cancellationToken);
            EnsureNoDuplicate(existing, user.UserId);
            EnsureCapacity(existing, task.RequiredVolunteerCount, false);
            EnsureSkills(task, volunteer, false);
            var application = TaskAssignment.Apply(taskId, user.UserId, note, DateTimeOffset.UtcNow);
            assignments.Add(application);
            task.RegisterAssignmentChange(DateTimeOffset.UtcNow);
            events.Record(TaskEventTypes.AssignmentCreated, task, area, new
            {
                assignmentId = application.Id, taskId, workAreaId = area.WorkAreaId,
                volunteerUserId = user.UserId, leaderUserId = area.LeaderUserId,
                status = "PENDING", assignmentType = "APPLICATION"
            });
            await assignments.SaveAsync(cancellationToken);
            return TaskApplicationDto.From(application);
        }, cancellationToken);
    }

    public async Task<(IReadOnlyList<TaskApplicationDto> Items, long Total)> ApplicationsAsync(Guid taskId,
        int page, int size, bool descending, CancellationToken cancellationToken = default)
    {
        var task = await tasks.GetByIdAsync(taskId, cancellationToken)
            ?? throw DomainRuleException.NotFound("TASK_NOT_FOUND", "The task does not exist.");
        await scopeAccess.GetWorkAreaForLeaderReadAsync(task.WorkAreaId, cancellationToken);
        var result = await assignments.ApplicationsPageAsync(taskId, page, size, descending, cancellationToken);
        return (result.Items.Select(TaskApplicationDto.From).ToList(), result.Total);
    }

    /// <summary>
    /// 02/12/2026: nhiệm vụ PURCHASE do ban vật tư xử lý (người mua là user PARISH), không nhận đơn tình nguyện.
    /// </summary>
    private static void EnsureVolunteerApplicationAllowed(WorkTask task)
    {
        if (task.Type == TaskType.Purchase)
            throw new DomainRuleException("TASK_APPLICATION_TYPE_UNSUPPORTED",
                "Purchase tasks are handled by the material officer, not by volunteer applications.");
    }

    /// <summary>
    /// 02/12/2026: TNV chỉ đăng ký nhiệm vụ của **khu (cộng đoàn) mình**. Khu khác chỉ mở khi chính nhiệm vụ đó
    /// nằm trong yêu cầu hỗ trợ nhân lực đã phát hành. TNV chưa khai cộng đoàn giữ hành vi cũ (trong giáo xứ).
    /// 03/12/2026: dùng chung cho cả phân công trực tiếp — mỗi luồng trả mã lỗi riêng để app/leader đọc đúng.
    /// </summary>
    private async Task EnsureSameCommunityOrSupportAsync(WorkTask task, WorkAreaScope area, IdentityUser volunteer,
        CancellationToken cancellationToken, string code = "TASK_APPLICATION_OUTSIDE_AREA")
    {
        if (!volunteer.CommunityId.HasValue || !area.CommunityId.HasValue ||
            volunteer.CommunityId.Value == area.CommunityId.Value)
            return;

        if (await supportLink.HasOpenStaffingPositionAsync(task.Id, cancellationToken)) return;

        throw new DomainRuleException(code,
            "Volunteers can only take tasks of their own community unless the work area published a manpower " +
            "support request for this task.");
    }
}

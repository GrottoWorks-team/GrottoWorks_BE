using TaskExecution.Contracts.Events;
using TaskExecution.Domain;
using TaskExecution.Domain.Attendance;

namespace TaskExecution.Application.Attendance;

/// <summary>
/// 02/12/2026 — trưởng khu (hoặc ban hành giáo) đóng phiên chấm công hộ khi TNV quên check-out.
/// Không có cột lưu lý do trên <c>attendance</c>: lý do + người đóng đi kèm event
/// <c>attendance.hours.approved</c> (payload <c>closedByUserId</c>/<c>reason</c>/<c>closedOnBehalf</c>)
/// để NotificationAudit ghi activity log và Reporting cộng lại giờ.
/// </summary>
public sealed partial class AttendanceService
{
    public async Task<AttendanceDto> CloseSessionAsync(Guid attendanceId, int? version, string reason,
        CancellationToken cancellationToken = default)
    {
        var trimmed = (reason ?? string.Empty).Trim();
        if (trimmed.Length is < 5 or > 500)
        {
            throw DomainRuleException.Validation("ATTENDANCE_CLOSE_REASON_REQUIRED",
                "A reason of 5–500 characters is required when closing a session on behalf of the volunteer.");
        }

        var found = await store.SessionAsync(attendanceId, cancellationToken)
            ?? throw DomainRuleException.NotFound("ATTENDANCE_NOT_FOUND", "The session does not exist.");
        var assignment = await assignments.GetAsync(found.AssignmentId, cancellationToken)
            ?? throw DomainRuleException.NotFound("TASK_ASSIGNMENT_NOT_FOUND", "The assignment does not exist.");

        // Serialize với chính TNV tự check-out: dùng cùng advisory lock theo volunteer.
        return await store.ForVolunteerAsync(assignment.VolunteerId, async () =>
        {
            var session = await store.SessionAsync(attendanceId, cancellationToken)
                ?? throw DomainRuleException.NotFound("ATTENDANCE_NOT_FOUND", "The session does not exist.");
            var task = await tasks.GetByIdForUpdateAsync(assignment.TaskId, cancellationToken)
                ?? throw DomainRuleException.NotFound("TASK_NOT_FOUND", "The task does not exist.");
            var (area, _) = await scopes.GetWorkAreaForLeaderOrParishWriteAsync(task.WorkAreaId, cancellationToken);

            var now = DateTimeOffset.UtcNow;
            session.Close(now, version);
            task.RegisterAssignmentChange(now);
            events.Record(TaskEventTypes.HoursApproved, task, area, new
            {
                attendanceId = session.Id,
                assignmentId = session.AssignmentId,
                volunteerUserId = assignment.VolunteerId,
                session.CheckInAt,
                session.CheckOutAt,
                session.ApprovedMinutes,
                previousApprovedMinutes = 0,
                closedByUserId = user.UserId,
                closedOnBehalf = true,
                reason = trimmed
            });
            await store.SaveAsync(cancellationToken);
            return AttendanceDto.From(session);
        }, cancellationToken);
    }
}

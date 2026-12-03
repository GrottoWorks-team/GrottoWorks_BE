using BuildingBlocks.Security;
using TaskExecution.Application.Assignments;
using TaskExecution.Application.Scopes;
using TaskExecution.Application.Support;
using TaskExecution.Application.Users;
using TaskExecution.Domain;
using TaskExecution.Domain.Scopes;

namespace TaskExecution.Application.Tasks;

/// <summary>
/// 03/12/2026: TNV chỉ đọc danh sách nhiệm vụ của khu thuộc **cộng đoàn mình**; khu khác chỉ mở khi khu đó đang có
/// yêu cầu hỗ trợ NHÂN LỰC đã phát hành (đúng luật `TASK_APPLICATION_OUTSIDE_AREA` ở bước nộp đơn). Các vai trò
/// còn lại (LEADER/MO/PARISH/ADMIN) không bị ảnh hưởng.
/// </summary>
public sealed class VolunteerTaskAreaGuard(
    IScopeProjectionStore scopes,
    IIdentityUserLookup users,
    ISupportTaskLink supportLink,
    IAssignmentStore assignments,
    ICurrentUser currentUser)
{
    /// <summary>Đọc chi tiết nhiệm vụ: nhiệm vụ của chính mình (đã phân công/đăng ký) luôn đọc được.</summary>
    public async Task EnsureCanReadTaskAsync(Guid taskId, Guid workAreaId, CancellationToken cancellationToken = default)
    {
        if (currentUser.Role != GrottoWorksRoles.Volunteer)
        {
            return;
        }

        var mine = await assignments.ListForVolunteerAsync(currentUser.UserId, cancellationToken);
        if (mine.Any(row => row.TaskId == taskId))
        {
            return;
        }

        await EnsureCanReadTasksAsync(workAreaId, cancellationToken);
    }

    public async Task EnsureCanReadTasksAsync(Guid workAreaId, CancellationToken cancellationToken = default)
    {
        if (currentUser.Role != GrottoWorksRoles.Volunteer)
        {
            return;
        }

        var area = await scopes.GetWorkAreaAsync(workAreaId, cancellationToken)
            ?? throw DomainRuleException.NotFound("WORK_AREA_NOT_FOUND", "The work area does not exist.");

        // Chưa khai cộng đoàn (hoặc khu không thuộc cộng đoàn nào) → giữ hành vi cũ: xem trong giáo xứ.
        if (!area.CommunityId.HasValue)
        {
            return;
        }

        var volunteer = await users.FindAsync(currentUser.UserId, cancellationToken);
        if (volunteer?.CommunityId is null || volunteer.CommunityId == area.CommunityId)
        {
            return;
        }

        if (await supportLink.HasOpenStaffingForAreaAsync(area.WorkAreaId, cancellationToken))
        {
            return;
        }

        throw DomainRuleException.Forbidden(
            "TASK_AREA_OUTSIDE_COMMUNITY",
            "Volunteers can only read tasks of their own community unless the work area published a manpower support request.");
    }
}

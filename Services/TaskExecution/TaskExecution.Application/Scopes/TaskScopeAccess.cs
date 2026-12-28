using BuildingBlocks.Security;
using TaskExecution.Domain;
using TaskExecution.Domain.Scopes;

namespace TaskExecution.Application.Scopes;

public sealed class TaskScopeAccess(IScopeProjectionStore scopes, ICurrentUser currentUser)
{
    public async Task<WorkAreaScope> GetWorkAreaForManagementReadAsync(Guid workAreaId, CancellationToken cancellationToken = default)
    {
        var area = await GetWorkAreaForReadAsync(workAreaId, cancellationToken);
        if (currentUser.Role == GrottoWorksRoles.MaterialOfficer && area.MaterialOfficerUserId != currentUser.UserId)
            throw DomainRuleException.NotFound("WORK_AREA_NOT_FOUND", "The work area does not exist or is outside your management scope.");
        return area;
    }

    /// <summary>
    /// 05/12/2026: a COMPLETED season is closed for planning (no new/edited task or support request). Administrative
    /// closeout actions (reviews, attendance corrections, fulfilling/closing a support request) stay available.
    /// </summary>
    public static void EnsureSeasonOpen(SeasonScope season)
    {
        if (season.Status == SeasonScopeStatus.Completed)
        {
            throw new DomainRuleException("SEASON_CLOSED", "The season is completed; its planning data is read-only.",
                DomainErrorKind.Conflict);
        }
    }

    public async Task<WorkAreaScope> GetWorkAreaForReadAsync(
        Guid workAreaId,
        CancellationToken cancellationToken = default)
    {
        var workArea = await scopes.GetWorkAreaAsync(workAreaId, cancellationToken);
        if (workArea is null)
        {
            throw DomainRuleException.NotFound("WORK_AREA_NOT_FOUND", "The work area does not exist.");
        }

        if (currentUser.Role != GrottoWorksRoles.Admin && currentUser.ParishId != workArea.ParishId)
        {
            throw DomainRuleException.Forbidden("PARISH_ACCESS_DENIED", "The work area belongs to another parish.");
        }

        return workArea;
    }

    public async Task<(WorkAreaScope WorkArea, SeasonScope Season)> GetWorkAreaForLeaderWriteAsync(
        Guid workAreaId,
        CancellationToken cancellationToken = default)
    {
        var workArea = await GetWorkAreaForReadAsync(workAreaId, cancellationToken);
        if (currentUser.Role != GrottoWorksRoles.Leader || workArea.LeaderUserId != currentUser.UserId)
        {
            throw DomainRuleException.Forbidden(
                "WORK_AREA_ACCESS_DENIED",
                "Only the leader assigned to this work area can manage its tasks.");
        }

        var season = await scopes.GetSeasonAsync(workArea.SeasonId, cancellationToken);
        if (season is null)
        {
            throw DomainRuleException.NotFound("SEASON_NOT_FOUND", "The owning season does not exist in TaskExecution.");
        }

        if (season.IsReadOnly)
        {
            throw new DomainRuleException("SEASON_READ_ONLY", "The archived season is read-only.");
        }

        return (workArea, season);
    }

    /// <summary>
    /// 02/12/2026: yêu cầu hỗ trợ VẬT TƯ do trưởng ban vật tư (MO) của khu tạo/quản lý.
    /// </summary>
    public async Task<(WorkAreaScope WorkArea, SeasonScope Season)> GetWorkAreaForMaterialOfficerWriteAsync(
        Guid workAreaId,
        CancellationToken cancellationToken = default)
    {
        var workArea = await GetWorkAreaForReadAsync(workAreaId, cancellationToken);
        if (currentUser.Role != GrottoWorksRoles.MaterialOfficer || workArea.MaterialOfficerUserId != currentUser.UserId)
        {
            throw DomainRuleException.Forbidden(
                "WORK_AREA_ACCESS_DENIED",
                "Only the material officer assigned to this work area can manage its material support requests.");
        }

        var season = await scopes.GetSeasonAsync(workArea.SeasonId, cancellationToken)
            ?? throw DomainRuleException.NotFound("SEASON_NOT_FOUND", "The owning season does not exist in TaskExecution.");
        if (season.IsReadOnly)
        {
            throw new DomainRuleException("SEASON_READ_ONLY", "The archived season is read-only.");
        }

        return (workArea, season);
    }

    public async Task<WorkAreaScope> GetWorkAreaForLeaderReadAsync(Guid workAreaId, CancellationToken cancellationToken = default)    {
        var area = await GetWorkAreaForReadAsync(workAreaId, cancellationToken);
        if (currentUser.Role != GrottoWorksRoles.Leader || area.LeaderUserId != currentUser.UserId)
            throw DomainRuleException.Forbidden("WORK_AREA_ACCESS_DENIED", "Only the assigned leader can read this information.");
        return area;
    }

    /// <summary>
    /// 08/12/2026: the material officer needs the task's members to choose the reimbursement payee (MO records the
    /// expense for a volunteer who paid). Read-only; write actions stay leader-only.
    /// </summary>
    public async Task<WorkAreaScope> GetWorkAreaForLeaderOrMaterialOfficerReadAsync(
        Guid workAreaId,
        CancellationToken cancellationToken = default)
    {
        var area = await GetWorkAreaForReadAsync(workAreaId, cancellationToken);
        var isLeader = currentUser.Role == GrottoWorksRoles.Leader && area.LeaderUserId == currentUser.UserId;
        var isOfficer = currentUser.Role == GrottoWorksRoles.MaterialOfficer && area.MaterialOfficerUserId == currentUser.UserId;
        if (!isLeader && !isOfficer)
        {
            throw DomainRuleException.Forbidden(
                "WORK_AREA_ACCESS_DENIED",
                "Only the area leader or its material officer can read this information.");
        }

        return area;
    }

    /// <summary>
    /// 02/12/2026: thao tác HỘ dân sự (ví dụ trưởng khu đóng phiên chấm công TNV quên check-out) — cho phép
    /// trưởng khu phụ trách khu đó, hoặc PARISH/ADMIN cùng giáo xứ; vẫn chặn mùa đã lưu trữ.
    /// </summary>
    public async Task<(WorkAreaScope WorkArea, SeasonScope Season)> GetWorkAreaForLeaderOrParishWriteAsync(
        Guid workAreaId,
        CancellationToken cancellationToken = default)
    {
        var workArea = await GetWorkAreaForReadAsync(workAreaId, cancellationToken);
        var isAreaLeader = currentUser.Role == GrottoWorksRoles.Leader && workArea.LeaderUserId == currentUser.UserId;
        var isParishAdmin = currentUser.Role is GrottoWorksRoles.Parish or GrottoWorksRoles.Admin;
        if (!isAreaLeader && !isParishAdmin)
        {
            throw DomainRuleException.Forbidden(
                "WORK_AREA_ACCESS_DENIED",
                "Only the leader of this work area or the parish administrator can act on its behalf.");
        }

        var season = await scopes.GetSeasonAsync(workArea.SeasonId, cancellationToken);
        if (season is null)
        {
            throw DomainRuleException.NotFound("SEASON_NOT_FOUND", "The owning season does not exist in TaskExecution.");
        }

        if (season.IsReadOnly)
        {
            throw new DomainRuleException("SEASON_READ_ONLY", "The archived season is read-only.");
        }

        return (workArea, season);
    }

    public async Task<(WorkAreaScope WorkArea, SeasonScope Season)> GetWorkAreaForVolunteerWriteAsync(
        Guid workAreaId, CancellationToken cancellationToken = default)
    {
        var area = await GetWorkAreaForReadAsync(workAreaId, cancellationToken);
        if (currentUser.Role != GrottoWorksRoles.Volunteer)
            throw DomainRuleException.Forbidden("WORK_AREA_ACCESS_DENIED", "Volunteer access is required.");
        var season = await scopes.GetSeasonAsync(area.SeasonId, cancellationToken)
            ?? throw DomainRuleException.NotFound("SEASON_NOT_FOUND", "The owning season is missing.");
        if (season.IsReadOnly) throw new DomainRuleException("SEASON_READ_ONLY", "The archived season is read-only.");
        return (area, season);
    }

    /// <summary>
    /// 26/11/2026: a PURCHASE task is assigned to a parish user (the buyer), so accepting / declining it needs the same
    /// parish + writable-season checks as a volunteer assignment, without the VOLUNTEER role requirement.
    /// </summary>
    public async Task<(WorkAreaScope WorkArea, SeasonScope Season)> GetWorkAreaForAssigneeWriteAsync(
        Guid workAreaId, CancellationToken cancellationToken = default)
    {
        var area = await GetWorkAreaForReadAsync(workAreaId, cancellationToken);
        if (currentUser.Role is not (GrottoWorksRoles.Volunteer or GrottoWorksRoles.Parish))
            throw DomainRuleException.Forbidden("WORK_AREA_ACCESS_DENIED", "Assignee access is required.");
        var season = await scopes.GetSeasonAsync(area.SeasonId, cancellationToken)
            ?? throw DomainRuleException.NotFound("SEASON_NOT_FOUND", "The owning season is missing.");
        if (season.IsReadOnly) throw new DomainRuleException("SEASON_READ_ONLY", "The archived season is read-only.");
        return (area, season);
    }
}

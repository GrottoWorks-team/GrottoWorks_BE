using BuildingBlocks.Security;
using BuildingBlocks.Web.Exceptions;
using Microsoft.AspNetCore.Http;
using ParishCoordination.Application.Communities;
using ParishCoordination.Application.Seasons;
using ParishCoordination.Domain.Enums;

namespace ParishCoordination.Application.WorkAreas.Commands.AssignWorkAreaCommunity;

public sealed class AssignWorkAreaCommunityCommandHandler(
    IWorkAreaRepository workAreaRepository,
    ISeasonRepository seasonRepository,
    ICommunityRepository communityRepository,
    ICurrentUser currentUser)
{
    public async Task<AssignWorkAreaCommunityResult> HandleAsync(
        AssignWorkAreaCommunityCommand command,
        CancellationToken cancellationToken = default)
    {
        var workArea = await workAreaRepository.GetByIdForUpdateAsync(
            command.WorkAreaId,
            cancellationToken);

        if (workArea is null)
        {
            return AssignWorkAreaCommunityResult.WorkAreaNotFound();
        }

        var season = await seasonRepository.GetByIdAsync(
            workArea.SeasonId,
            cancellationToken);

        if (season is null)
        {
            return AssignWorkAreaCommunityResult.SeasonNotFound();
        }

        ParishAccess.EnsureSameParish(currentUser, season.ParishId);
        EnsureCanAssignCommunity();

        // 08/12/2026: chỉ đổi cộng đoàn phụ trách khi mùa CHƯA KÍCH HOẠT (PLANNING). Sau khi kích hoạt, phân công
        // khu vực đã được đẩy sang Resource/Readiness/TaskExecution nên đổi cộng đoàn sẽ làm lệch dữ liệu giữa các
        // service (và báo cáo của giáo xứ đã chốt theo cộng đoàn cũ).
        if (season.Status != SeasonStatus.Planning)
        {
            return AssignWorkAreaCommunityResult.SeasonInvalidState();
        }

        if (command.ExpectedVersion.HasValue &&
            command.ExpectedVersion.Value != workArea.Version)
        {
            return AssignWorkAreaCommunityResult.VersionMismatch();
        }

        if (command.CommunityId.HasValue)
        {
            var community = await communityRepository.GetByIdAsync(
                command.CommunityId.Value,
                cancellationToken);

            if (community is null)
            {
                return AssignWorkAreaCommunityResult.CommunityNotFound();
            }

            if (community.ParishId != season.ParishId)
            {
                throw new DomainException(
                    "PARISH_ACCESS_DENIED",
                    "The community and work area must belong to the same parish.",
                    StatusCodes.Status403Forbidden);
            }

            if (community.Status is not CommunityStatus.Active)
            {
                return AssignWorkAreaCommunityResult.CommunityInactive();
            }
        }

        if (command.CommunityId != workArea.CommunityId)
        {
            throw new DomainException("WORK_AREA_TRANSFER_SAFETY_UNAVAILABLE",
                "Ownership transfer requires TaskExecution and material dependency safety checks. These checks are unavailable; ownership and assignments were preserved.",
                StatusCodes.Status503ServiceUnavailable);
        }

        var assignmentChanged = workArea.AssignCommunity(
            command.CommunityId,
            DateTimeOffset.UtcNow);

        if (!assignmentChanged)
        {
            return AssignWorkAreaCommunityResult.Success(WorkAreaDto.From(workArea));
        }

        try
        {
            await workAreaRepository.SaveChangesAsync(cancellationToken);
        }
        catch (WorkAreaConcurrencyException)
        {
            return AssignWorkAreaCommunityResult.VersionMismatch();
        }

        return AssignWorkAreaCommunityResult.Success(WorkAreaDto.From(workArea));
    }

    private void EnsureCanAssignCommunity()
    {
        var isAdmin = string.Equals(
            currentUser.Role,
            GrottoWorksRoles.Admin,
            StringComparison.Ordinal);

        if (isAdmin)
        {
            return;
        }

        throw new DomainException(
            "WORK_AREA_ACCESS_DENIED",
            "Only ADMIN can change work area ownership.",
            StatusCodes.Status403Forbidden);
    }
}

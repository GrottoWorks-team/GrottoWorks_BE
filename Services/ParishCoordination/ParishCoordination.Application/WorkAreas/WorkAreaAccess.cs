using BuildingBlocks.Security;
using BuildingBlocks.Web.Exceptions;
using Microsoft.AspNetCore.Http;
using ParishCoordination.Domain.Entities;

namespace ParishCoordination.Application.WorkAreas;

public static class WorkAreaAccess
{
    public static void EnsureCanRead(ICurrentUser user, WorkArea area)
    {
        if (user.Role == GrottoWorksRoles.MaterialOfficer && user.UserId != area.MaterialOfficerUserId)
            Deny();
        if (user.Role == GrottoWorksRoles.Community &&
            (!user.CommunityId.HasValue || user.CommunityId != area.CommunityId))
            Deny();
    }

    public static void EnsureCanManage(ICurrentUser user, WorkArea area, bool allowAssignedLeader = false)
    {
        if (user.Role == GrottoWorksRoles.Admin) return;
        if (user.Role == GrottoWorksRoles.Parish && area.CommunityId is null) return;
        if (user.Role == GrottoWorksRoles.Community && user.CommunityId.HasValue && user.CommunityId == area.CommunityId) return;
        if (allowAssignedLeader && user.Role == GrottoWorksRoles.Leader && user.UserId == area.LeaderUserId) return;
        Deny();
    }

    public static Guid? ResolveCreateCommunity(ICurrentUser user, Guid? requestedCommunityId)
    {
        if (user.Role == GrottoWorksRoles.Admin) return requestedCommunityId;
        if (user.Role == GrottoWorksRoles.Parish && requestedCommunityId is null) return null;
        if (user.Role == GrottoWorksRoles.Community && user.CommunityId.HasValue &&
            (!requestedCommunityId.HasValue || requestedCommunityId == user.CommunityId)) return user.CommunityId;
        Deny();
        return null;
    }

    public static void EnsureSeasonManagement(ICurrentUser user)
    {
        if (user.Role != GrottoWorksRoles.Admin && user.Role != GrottoWorksRoles.Parish)
            throw new DomainException("SEASON_ACCESS_DENIED", "Only parish coordinators can manage a season.", StatusCodes.Status403Forbidden);
    }

    public static void EnsureSameUnit(Guid? userCommunityId, Guid? areaCommunityId)
    {
        if (userCommunityId != areaCommunityId)
            throw new DomainException("WORK_AREA_UNIT_MISMATCH", "The assignee and work area must belong to the same unit.", StatusCodes.Status403Forbidden);
    }

    private static void Deny() => throw new DomainException("WORK_AREA_ACCESS_DENIED", "The caller cannot manage or access this work area's ownership scope.", StatusCodes.Status403Forbidden);
}

using Identity.Application.Abstractions;
using Identity.Domain;
using Identity.Domain.Entities;

namespace Identity.Application.Admin;

public static class MembershipRules
{
    public static async Task ValidateAsync(IParishDirectory directory, Guid? parishId, Guid? communityId,
        string role, CancellationToken cancellationToken)
    {
        if (role is RoleCodes.Admin or RoleCodes.Parish && communityId is not null)
            throw new DomainException("USER_COMMUNITY_FORBIDDEN", "ADMIN and PARISH accounts cannot belong to a community.");
        if (communityId == Guid.Empty || (role == RoleCodes.Community && communityId is null))
            throw new DomainException("USER_COMMUNITY_REQUIRED", "A valid community is required.");
        if (communityId is { } community && (parishId is not { } parish ||
            !await directory.CommunityBelongsToParishAsync(community, parish, cancellationToken)))
            throw new DomainException("USER_COMMUNITY_OUTSIDE_PARISH", "Community does not belong to the parish.");
    }

    public static async Task CheckTransferAsync(IParishDirectory directory, AppUser user,
        Guid? parishId, Guid? communityId, CancellationToken cancellationToken)
    {
        if (parishId == user.ParishId && communityId == user.CommunityId) return;
        if (await directory.HasWorkAreaResponsibilitiesAsync(user.UserId, cancellationToken))
            throw new DomainException("USER_WORK_AREA_RESPONSIBILITIES", "Transfer work area responsibilities before changing membership.");
    }
}

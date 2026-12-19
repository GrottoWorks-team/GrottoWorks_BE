using Identity.Application.Abstractions;
using Identity.Application.Accounts;
using Identity.Contracts.Events;

namespace Identity.Application.Admin.AssignUserRole;

/// <summary>
/// <c>RoleAssignmentRequest</c>: the single role of the account and, when it needs one, the parish
/// (BR-67 — e.g. promoting a parish-less ADMIN to LEADER must name the parish in the same call).
/// </summary>
public sealed record AssignUserRoleCommand(Guid UserId, long? Version, string Role, Guid? ParishId, Guid? CommunityId = null, bool CommunityIdSpecified = false);

/// <summary>
/// F-IDN-08 <c>assignUserRole</c> (ADMIN): one role per account, replaced atomically together with the
/// parish. An administrator cannot change their own role, which also guarantees at least one ADMIN
/// remains. The new role reaches the JWT on the next login/refresh (access tokens live ≤ 15 min).
/// </summary>
public sealed class AssignUserRoleCommandHandler(
    ICurrentUser currentUser,
    IUserAccountStore userAccountStore,
    IParishDirectory parishDirectory,
    IIntegrationEventPublisher eventPublisher,
    Identity.Application.Auth.IRefreshTokenStore? refreshTokenStore = null)
{
    public async Task<AdminUserDto> HandleAsync(
        AssignUserRoleCommand command,
        CancellationToken cancellationToken = default)
    {
        AdminGuards.EnsureNotSelf(
            currentUser,
            command.UserId,
            "USER_CANNOT_CHANGE_OWN_ROLE",
            "You cannot change the role of your own account.");

        var user = await AdminGuards.LoadUserAsync(userAccountStore, command.UserId, cancellationToken);
        user.EnsureVersion(command.Version);

        var role = await AdminGuards.LoadRoleAsync(userAccountStore, command.Role, cancellationToken);

        if (role.RoleId != user.RoleId && (user.Role?.Code is Domain.RoleCodes.Leader or Domain.RoleCodes.MaterialOfficer) &&
            await parishDirectory.HasWorkAreaResponsibilitiesAsync(user.UserId, cancellationToken))
            throw new Domain.DomainException("USER_WORK_AREA_RESPONSIBILITIES", "Transfer work area responsibilities before removing the assigned role.");

        var resultingParish = command.ParishId ?? user.ParishId;
        var resultingCommunity = command.CommunityIdSpecified ? command.CommunityId : user.CommunityId;
        if (resultingParish != user.ParishId)
            await AdminGuards.EnsureParishExistsAsync(parishDirectory, resultingParish, cancellationToken);
        if (resultingParish != user.ParishId || resultingCommunity != user.CommunityId || role.Code != user.Role!.Code)
            await MembershipRules.ValidateAsync(parishDirectory, resultingParish, resultingCommunity, role.Code, cancellationToken);
        await MembershipRules.CheckTransferAsync(parishDirectory, user, resultingParish, resultingCommunity, cancellationToken);

        var previousRole = user.RoleId;
        var previousParish = user.ParishId;
        var previousCommunity = user.CommunityId;
        user.AssignRole(role, command.ParishId, DateTimeOffset.UtcNow);
        user.ChangeCommunity(resultingCommunity, DateTimeOffset.UtcNow);
        if (previousRole != user.RoleId || previousParish != user.ParishId || previousCommunity != user.CommunityId)
        {
            if (refreshTokenStore is not null)
                await refreshTokenStore.RevokeAllForUserAsync(user.UserId, "MEMBERSHIP_CHANGED", DateTimeOffset.UtcNow, cancellationToken);
            await eventPublisher.PublishAsync(IdentityUserEligibilityChanged.EventType,
                IdentityUserEligibilityChanged.Version, new IdentityUserEligibilityChanged(user.UserId),
                "user", user.UserId, cancellationToken);
        }

        await userAccountStore.SaveChangesAsync(cancellationToken);

        return AdminUserDto.From(user);
    }
}

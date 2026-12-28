using Identity.Application.Abstractions;
using Identity.Application.Accounts;
using Identity.Application.Auth;
using Identity.Application.Auth.PasswordReset;
using Identity.Contracts.Events;
using Identity.Domain;
using Identity.Domain.Entities;
using Identity.Domain.Enums;

namespace Identity.Application.Admin.UpdateUser;

/// <summary>
/// PATCH semantics: <c>null</c> means unchanged. <see cref="Status"/> accepts ACTIVE/INACTIVE only —
/// LOCKED goes through <c>lockUser</c>/<c>unlockUser</c> so the reason and event are never skipped.
/// The role is changed through <c>assignUserRole</c>.
/// </summary>
public sealed record UpdateUserCommand(
    Guid UserId,
    long? Version,
    string? Email,
    string? DisplayName,
    string? Phone,
    Guid? ParishId,
    UserStatus? Status,
    Guid? CommunityId = null,
    bool CommunityIdSpecified = false,
    string? Password = null);

/// <summary>F-IDN-08 <c>updateUser</c> (ADMIN).</summary>
public sealed class UpdateUserCommandHandler(
    ICurrentUser currentUser,
    IUserAccountStore userAccountStore,
    IRefreshTokenStore refreshTokenStore,
    IParishDirectory parishDirectory,
    IIntegrationEventPublisher eventPublisher,
    IPasswordHasher passwordHasher,
    IPasswordResetTokenStore passwordResetTokenStore)
{
    public async Task<AdminUserDto> HandleAsync(
        UpdateUserCommand command,
        CancellationToken cancellationToken = default)
    {
        var user = await AdminGuards.LoadUserAsync(userAccountStore, command.UserId, cancellationToken);
        user.EnsureVersion(command.Version);
        if (command.Password is not null)
        {
            if (currentUser.Role != RoleCodes.Admin)
                throw new DomainException("PERSONNEL_CREDENTIALS_FORBIDDEN", "Password changes require an administrator.");
            if (user.Role?.Code is not (RoleCodes.Parish or RoleCodes.Community or RoleCodes.Leader or RoleCodes.MaterialOfficer or RoleCodes.Volunteer))
                throw new DomainException("USER_PASSWORD_ROLE_FORBIDDEN", "Administrators can change passwords only for parish, community, leader, material officer and volunteer accounts.");
            PasswordPolicy.Validate(command.Password);
        }

        var previousParish = user.ParishId;
        var previousStatus = user.Status;
        var previousCommunity = user.CommunityId;
        var resultingParish = command.ParishId ?? user.ParishId;
        var resultingCommunity = command.CommunityIdSpecified ? command.CommunityId : user.CommunityId;
        if (resultingParish != user.ParishId || resultingCommunity != user.CommunityId)
        {
            AdminGuards.EnsureNotSelf(currentUser, user.UserId, "USER_MEMBERSHIP_ADMIN_REQUIRED", "You cannot change your own membership.");
            await MembershipRules.ValidateAsync(parishDirectory, resultingParish, resultingCommunity, user.Role!.Code, cancellationToken);
        }
        await MembershipRules.CheckTransferAsync(parishDirectory, user, resultingParish, resultingCommunity, cancellationToken);

        var now = DateTimeOffset.UtcNow;

        if (command.Email is not null)
        {
            var email = AppUser.NormalizeEmail(command.Email);
            if (!string.Equals(email, user.Email, StringComparison.Ordinal))
            {
                if (await userAccountStore.EmailExistsAsync(email, cancellationToken))
                {
                    throw new DomainException(
                        "AUTH_EMAIL_ALREADY_EXISTS",
                        "An account with this email already exists.");
                }

                user.ChangeEmail(email, now);
            }
        }

        if (command.DisplayName is not null || command.Phone is not null)
        {
            user.UpdateProfile(command.DisplayName, command.Phone, now);
        }

        if (command.ParishId is { } parishId && parishId != user.ParishId)
        {
            await AdminGuards.EnsureParishExistsAsync(parishDirectory, parishId, cancellationToken);
            user.ChangeParish(parishId, now);
        }

        user.ChangeCommunity(resultingCommunity, now);
        var revokeSessions = previousParish != user.ParishId || previousCommunity != user.CommunityId;
        switch (command.Status)
        {
            case null:
                break;
            case UserStatus.Locked:
                throw new DomainException(
                    "USER_STATUS_USE_LOCK",
                    "Use the lock endpoint to lock an account.");
            case UserStatus.Inactive when user.Status != UserStatus.Inactive:
                AdminGuards.EnsureNotSelf(
                    currentUser,
                    user.UserId,
                    "USER_CANNOT_DEACTIVATE_SELF",
                    "You cannot deactivate your own account.");
                user.Deactivate(now);
                revokeSessions = true;
                break;
            case UserStatus.Active when user.Status != UserStatus.Active:
                user.Activate(now);
                break;
        }

        if (command.Password is not null)
        {
            user.SetPasswordHash(passwordHasher.Hash(user, command.Password), now);
            await passwordResetTokenStore.InvalidateActiveForUserAsync(user.UserId, now, cancellationToken);
            revokeSessions = true;
        }

        if (revokeSessions)
        {
            await refreshTokenStore.RevokeAllForUserAsync(
                user.UserId,
                command.Password is not null ? RefreshToken.ReasonPasswordReset : RefreshToken.ReasonUserBlocked,
                now,
                cancellationToken);
        }

        if (previousParish != user.ParishId || previousCommunity != user.CommunityId || previousStatus != user.Status)
        {
            await eventPublisher.PublishAsync(IdentityUserEligibilityChanged.EventType,
                IdentityUserEligibilityChanged.Version, new IdentityUserEligibilityChanged(user.UserId),
                "user", user.UserId, cancellationToken);
        }

        await userAccountStore.SaveChangesAsync(cancellationToken);

        return AdminUserDto.From(user);
    }

}

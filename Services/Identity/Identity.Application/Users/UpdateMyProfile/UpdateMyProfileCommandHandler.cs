using Identity.Application.Abstractions;
using Identity.Application.Accounts;
using Identity.Domain;
using Identity.Domain.Entities;

namespace Identity.Application.Users.UpdateMyProfile;

/// <summary>PATCH semantics: <c>null</c> means "leave unchanged"; there is no field clearing in F-IDN-05.</summary>
public sealed record UpdateMyProfileCommand(
    string? DisplayName,
    string? Phone,
    string? Introduction,
    Guid? CommunityId);

/// <summary>F-IDN-05: update own account data and volunteer details.</summary>
public sealed class UpdateMyProfileCommandHandler(
    ICurrentUser currentUser,
    IUserAccountStore userAccountStore,
    IParishDirectory parishDirectory)
{
    public async Task<UserProfileDto> HandleAsync(
        UpdateMyProfileCommand command,
        CancellationToken cancellationToken = default)
    {
        _ = parishDirectory; // Constructor retained for existing callers; self edits require no directory lookup.
        var user = await userAccountStore.GetDetailsByIdAsync(currentUser.UserId, cancellationToken)
            ?? throw new DomainException("USER_NOT_FOUND", "The user no longer exists.");

        if (command.CommunityId is not null && command.CommunityId != user.CommunityId)
            throw new DomainException("USER_MEMBERSHIP_ADMIN_REQUIRED", "Membership is managed by administrators.");
        user.UpdateProfile(command.DisplayName, command.Phone, DateTimeOffset.UtcNow);
        if (user.VolunteerProfile is null && command.Introduction is not null)
            user.CreateProfile(user.CommunityId, command.Introduction);
        else
            user.VolunteerProfile?.Update(null, command.Introduction, null);

        await userAccountStore.SaveChangesAsync(cancellationToken);

        return UserProfileDto.From(user);
    }

}

using Identity.Application.Abstractions;
using Identity.Application.Accounts;
using Identity.Application.Admin;
using Identity.Application.Admin.CreateUser;
using Identity.Application.Admin.UpdateUser;
using Identity.Application.Admin.AssignUserRole;
using Identity.Domain;
using Identity.Domain.Entities;

namespace Identity.Application.Personnel;

public sealed class PersonnelHandler(ICurrentUser caller, IUserAccountStore store,
    CreateUserCommandHandler create, UpdateUserCommandHandler update, AssignUserRoleCommandHandler assign)
{
    private async Task<AppUser> LoadManagerAsync(CancellationToken ct)
    {
        var manager = await store.GetByIdAsync(caller.UserId, ct);
        if (!caller.IsAuthenticated || manager is null || manager.Status != Domain.Enums.UserStatus.Active ||
            manager.Role?.Code != caller.Role || manager.ParishId != caller.ParishId ||
            manager.CommunityId != caller.CommunityId || manager.ParishId is null ||
            caller.Role is not (RoleCodes.Parish or RoleCodes.Community) ||
            (caller.Role == RoleCodes.Community && manager.CommunityId is null))
            throw new DomainException("PERSONNEL_SCOPE_FORBIDDEN", "Current personnel scope is required.");
        return manager;
    }

    private static void EnsurePersonnelRole(string role)
    {
        if (role is not (RoleCodes.Leader or RoleCodes.MaterialOfficer or RoleCodes.Volunteer))
            throw new DomainException("PERSONNEL_ROLE_FORBIDDEN", "Only LEADER, MO and VOLUNTEER can be managed.");
    }

    private async Task<AppUser> LoadWritableUserAsync(AppUser manager, Guid id, CancellationToken ct)
    {
        var user = await store.GetDetailsByIdAsync(id, ct);
        if (user is null || user.ParishId != manager.ParishId ||
            user.CommunityId != (manager.Role!.Code == RoleCodes.Parish ? null : manager.CommunityId))
            throw new DomainException("USER_NOT_FOUND", "The user does not exist in the writable scope.");
        EnsurePersonnelRole(user.Role!.Code);
        if (user.UserId == manager.UserId)
            throw new DomainException("PERSONNEL_SCOPE_FORBIDDEN", "You cannot manage your own membership.");
        return user;
    }

    public async Task<PagedResult<AdminUserDto>> ListAsync(UserSearchCriteria criteria, CancellationToken ct = default)
    {
        var manager = await LoadManagerAsync(ct);
        var scoped = criteria with { ParishId = manager.ParishId,
            CommunityId = manager.Role!.Code == RoleCodes.Community ? manager.CommunityId : criteria.CommunityId };
        var result = await store.SearchAsync(scoped, ct);
        return new(result.Items.Select(AdminUserDto.From).ToList(), result.TotalItems);
    }

    public async Task<AdminUserDto> CreateAsync(CreateUserCommand command, CancellationToken ct = default)
    {
        var manager = await LoadManagerAsync(ct);
        if (command.Password is not null)
            throw new DomainException("PERSONNEL_CREDENTIALS_FORBIDDEN", "Scoped personnel cannot set login passwords.");
        var role = command.Role.Trim().ToUpperInvariant();
        EnsurePersonnelRole(role);
        var community = manager.Role!.Code == RoleCodes.Parish ? null : manager.CommunityId;
        if ((command.ParishId is not null && command.ParishId != manager.ParishId) ||
            (command.CommunityId is not null && command.CommunityId != community))
            throw new DomainException("PERSONNEL_SCOPE_FORBIDDEN", "Requested membership is outside your scope.");
        return await create.HandleAsync(command with { Role = role, ParishId = manager.ParishId, CommunityId = community }, ct);
    }

    public async Task<AdminUserDto> UpdateAsync(UpdateUserCommand command, CancellationToken ct = default)
    {
        var manager = await LoadManagerAsync(ct);
        var user = await LoadWritableUserAsync(manager, command.UserId, ct);
        if (command.Email is not null || command.Password is not null)
            throw new DomainException("PERSONNEL_CREDENTIALS_FORBIDDEN", "Login email and password changes require an administrator.");
        if ((command.ParishId is not null && command.ParishId != user.ParishId) ||
            (command.CommunityIdSpecified && command.CommunityId != user.CommunityId))
            throw new DomainException("PERSONNEL_SCOPE_FORBIDDEN", "Membership changes require an administrator.");
        return await update.HandleAsync(command, ct);
    }

    public async Task<AdminUserDto> AssignRoleAsync(AssignUserRoleCommand command, CancellationToken ct = default)
    {
        var manager = await LoadManagerAsync(ct);
        var user = await LoadWritableUserAsync(manager, command.UserId, ct);
        var role = command.Role.Trim().ToUpperInvariant();
        EnsurePersonnelRole(role);
        if ((command.ParishId is not null && command.ParishId != user.ParishId) ||
            (command.CommunityIdSpecified && command.CommunityId != user.CommunityId))
            throw new DomainException("PERSONNEL_SCOPE_FORBIDDEN", "Membership changes require an administrator.");
        return await assign.HandleAsync(command with { Role = role }, ct);
    }
}

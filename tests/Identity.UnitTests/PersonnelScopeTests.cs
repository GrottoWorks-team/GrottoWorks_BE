using Identity.Application.Personnel;
using Identity.Application.Admin.CreateUser;
using Identity.Application.Admin.UpdateUser;
using Identity.Application.Admin.AssignUserRole;
using Identity.Domain;
using Xunit;

namespace Identity.UnitTests;

public sealed class PersonnelScopeTests
{
    [Theory]
    [InlineData(RoleCodes.Parish)]
    [InlineData(RoleCodes.Community)]
    public async Task Personnel_cannot_write_outside_its_unit(string managerRole)
    {
        var stores = TestFactory.CreateEmptyStores();
        var roles = TestUsers.SeedRoles(stores.Users);
        var parish = Guid.NewGuid();
        var manager = TestUsers.Add(stores.Users, roles[managerRole], "manager@example.com", parish);
        if (managerRole == RoleCodes.Community) manager.ChangeCommunity(Guid.NewGuid(), TestUsers.Now);
        var target = TestUsers.Add(stores.Users, roles[RoleCodes.Volunteer], "target@example.com", parish);
        target.ChangeCommunity(Guid.NewGuid(), TestUsers.Now);
        var caller = new FakeCurrentUser(manager.UserId, managerRole, parish, manager.CommunityId);
        var directory = new FakeParishDirectory();
        var handler = new PersonnelHandler(caller, stores.Users,
            new CreateUserCommandHandler(stores.Users, directory, new FakePasswordHasher(), stores.Events),
            new UpdateUserCommandHandler(caller, stores.Users, stores.RefreshTokens, directory, stores.Events, new FakePasswordHasher(), new FakePasswordResetTokenStore()),
            new AssignUserRoleCommandHandler(caller, stores.Users, directory, stores.Events, stores.RefreshTokens));
        var error = await Assert.ThrowsAsync<DomainException>(() => handler.UpdateAsync(new(target.UserId, null, null, "Changed", null, null, null)));
        Assert.Equal("USER_NOT_FOUND", error.Code);
        Assert.Equal(0, stores.Users.SaveChangesCount);
    }

    [Fact]
    public async Task Scoped_personnel_cannot_reactivate_locked_accounts()
    {
        var stores = TestFactory.CreateEmptyStores();
        var roles = TestUsers.SeedRoles(stores.Users);
        var parish = Guid.NewGuid();
        var manager = TestUsers.Add(stores.Users, roles[RoleCodes.Parish], "parish@example.com", parish);
        var target = TestUsers.Add(stores.Users, roles[RoleCodes.Volunteer], "locked@example.com", parish);
        target.Lock(TestUsers.Now);
        var caller = new FakeCurrentUser(manager.UserId, RoleCodes.Parish, parish);
        var directory = new FakeParishDirectory();
        var handler = new PersonnelHandler(caller, stores.Users,
            new CreateUserCommandHandler(stores.Users, directory, new FakePasswordHasher(), stores.Events),
            new UpdateUserCommandHandler(caller, stores.Users, stores.RefreshTokens, directory, stores.Events, new FakePasswordHasher(), new FakePasswordResetTokenStore()),
            new AssignUserRoleCommandHandler(caller, stores.Users, directory, stores.Events, stores.RefreshTokens));
        var error = await Assert.ThrowsAsync<DomainException>(() => handler.UpdateAsync(
            new(target.UserId, null, null, null, null, null, Identity.Domain.Enums.UserStatus.Active)));
        Assert.Equal("USER_LOCKED_USE_UNLOCK", error.Code);
        Assert.Equal(Identity.Domain.Enums.UserStatus.Locked, target.Status);
        Assert.Equal(0, stores.Users.SaveChangesCount);
    }

    [Fact]
    public async Task Scoped_personnel_cannot_change_login_email_or_set_password()
    {
        var stores = TestFactory.CreateEmptyStores();
        var roles = TestUsers.SeedRoles(stores.Users);
        var parish = Guid.NewGuid();
        var manager = TestUsers.Add(stores.Users, roles[RoleCodes.Parish], "manager@example.com", parish);
        var target = TestUsers.Add(stores.Users, roles[RoleCodes.Volunteer], "target@example.com", parish);
        var caller = new FakeCurrentUser(manager.UserId, RoleCodes.Parish, parish);
        var directory = new FakeParishDirectory();
        var handler = new PersonnelHandler(caller, stores.Users,
            new CreateUserCommandHandler(stores.Users, directory, new FakePasswordHasher(), stores.Events),
            new UpdateUserCommandHandler(caller, stores.Users, stores.RefreshTokens, directory, stores.Events, new FakePasswordHasher(), new FakePasswordResetTokenStore()),
            new AssignUserRoleCommandHandler(caller, stores.Users, directory, stores.Events, stores.RefreshTokens));
        var emailError = await Assert.ThrowsAsync<DomainException>(() => handler.UpdateAsync(new(target.UserId, null, "takeover@example.com", null, null, null, null)));
        Assert.Equal("PERSONNEL_CREDENTIALS_FORBIDDEN", emailError.Code);
        var passwordError = await Assert.ThrowsAsync<DomainException>(() => handler.CreateAsync(new("new@example.com", "New", null, RoleCodes.Volunteer, parish, "Password123")));
        Assert.Equal("PERSONNEL_CREDENTIALS_FORBIDDEN", passwordError.Code);
        var updatePasswordError = await Assert.ThrowsAsync<DomainException>(() => handler.UpdateAsync(
            new(target.UserId, null, null, null, null, null, null, Password: "Password123")));
        Assert.Equal("PERSONNEL_CREDENTIALS_FORBIDDEN", updatePasswordError.Code);
        Assert.Equal("target@example.com", target.Email);
        Assert.Equal(0, stores.Users.SaveChangesCount);
    }

}

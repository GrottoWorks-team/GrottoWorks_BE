using System.Text.Json;
using Identity.Api.Requests;
using Identity.Application.Admin;
using Identity.Domain.Entities;
using Identity.Application.Admin.CreateUser;
using Identity.Application.Admin.UpdateUser;
using Identity.Application.Admin.AssignUserRole;
using Identity.Domain;
using Xunit;

namespace Identity.UnitTests;

public sealed class CommunityScopeTests
{
    [Fact]
    public void Explicit_null_membership_is_distinguished_from_omitted_membership()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        Assert.False(JsonSerializer.Deserialize<UpdateUserRequest>("{}", options)!.CommunityIdSpecified);
        var clear = JsonSerializer.Deserialize<UpdateUserRequest>("{\"communityId\":null}", options)!;
        Assert.True(clear.CommunityIdSpecified);
        Assert.Null(clear.CommunityId);
    }

    [Fact]
    public void Canonical_membership_synchronizes_existing_profile_and_allows_clear()
    {
        var user = AppUser.Create("User", "user@example.com", null, Guid.NewGuid(), Role.Create(RoleCodes.Volunteer, "Volunteer"), DateTimeOffset.UtcNow);
        user.CreateProfile(Guid.NewGuid());
        var community = Guid.NewGuid();
        user.ChangeCommunity(community, DateTimeOffset.UtcNow);
        Assert.Equal(community, user.VolunteerProfile!.CommunityId);
        user.ChangeCommunity(null, DateTimeOffset.UtcNow);
        Assert.Null(user.CommunityId);
        Assert.Null(user.VolunteerProfile.CommunityId);
    }

    [Fact]
    public async Task Transfers_are_blocked_while_work_area_responsibilities_exist()
    {
        var user = AppUser.Create("User", "user@example.com", null, Guid.NewGuid(), Role.Create(RoleCodes.Volunteer, "Volunteer"), DateTimeOffset.UtcNow);
        var directory = new FakeParishDirectory { HasResponsibilities = true };
        var error = await Assert.ThrowsAsync<DomainException>(() => MembershipRules.CheckTransferAsync(directory, user, user.ParishId, Guid.NewGuid(), default));
        Assert.Equal("USER_WORK_AREA_RESPONSIBILITIES", error.Code);
        Assert.Null(user.CommunityId);
    }

    [Theory]
    [InlineData(RoleCodes.Admin)]
    [InlineData(RoleCodes.Parish)]
    public async Task Administrative_roles_cannot_have_community_membership(string role)
    {
        var error = await Assert.ThrowsAsync<DomainException>(() => MembershipRules.ValidateAsync(
            new FakeParishDirectory(), Guid.NewGuid(), Guid.NewGuid(), role, default));
        Assert.Equal("USER_COMMUNITY_FORBIDDEN", error.Code);
    }

    [Fact]
    public async Task Admin_explicit_clear_revokes_sessions_and_emits_eligibility_event()
    {
        var stores = TestFactory.CreateEmptyStores();
        var roles = TestUsers.SeedRoles(stores.Users);
        var user = TestUsers.Add(stores.Users, roles[RoleCodes.Volunteer], "clear@example.com", Guid.NewGuid());
        user.CreateProfile(Guid.NewGuid());
        var caller = new FakeCurrentUser(Guid.NewGuid(), RoleCodes.Admin);
        var handler = new UpdateUserCommandHandler(caller, stores.Users, stores.RefreshTokens,
            new FakeParishDirectory(), stores.Events, new FakePasswordHasher(), new FakePasswordResetTokenStore());
        await handler.HandleAsync(new(user.UserId, null, null, null, null, null, null, null, true));
        Assert.Null(user.CommunityId);
        Assert.Null(user.VolunteerProfile!.CommunityId);
        Assert.Single(stores.RefreshTokens.RevokedUsers);
        Assert.Single(stores.Events.Events);
        Assert.Equal(1, stores.Users.SaveChangesCount);
    }

    [Fact]
    public async Task Assigned_leader_role_cannot_be_removed()
    {
        var stores = TestFactory.CreateEmptyStores();
        var roles = TestUsers.SeedRoles(stores.Users);
        var leader = TestUsers.Add(stores.Users, roles[RoleCodes.Leader], "leader@example.com", Guid.NewGuid());
        var handler = new AssignUserRoleCommandHandler(new FakeCurrentUser(Guid.NewGuid(), RoleCodes.Admin),
            stores.Users, new FakeParishDirectory { HasResponsibilities = true }, stores.Events, stores.RefreshTokens);
        var error = await Assert.ThrowsAsync<DomainException>(() => handler.HandleAsync(new(leader.UserId, null, RoleCodes.Volunteer, null)));
        Assert.Equal("USER_WORK_AREA_RESPONSIBILITIES", error.Code);
        Assert.Equal(RoleCodes.Leader, leader.Role!.Code);
        Assert.Empty(stores.Events.Events);
        Assert.Equal(0, stores.Users.SaveChangesCount);
    }

    [Fact]
    public void Export_includes_canonical_membership()
        => Assert.Contains("community_id", Identity.Infrastructure.SystemExport.SystemExportSource.Columns["app_user"]);
}

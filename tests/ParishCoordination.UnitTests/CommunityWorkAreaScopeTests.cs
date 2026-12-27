using BuildingBlocks.Security;
using BuildingBlocks.Web.Exceptions;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using ParishCoordination.Application.WorkAreas;
using ParishCoordination.Application.WorkAreas.Commands.AssignWorkAreaCommunity;
using ParishCoordination.Domain.Entities;
using ParishCoordination.Domain.Enums;
using ParishCoordination.Infrastructure.Data;
using ParishCoordination.Infrastructure.Repositories;

namespace ParishCoordination.UnitTests;

public sealed class CommunityWorkAreaScopeTests
{
    private static readonly Guid ParishId = Guid.NewGuid();
    private static readonly Guid CommunityId = Guid.NewGuid();
    private static readonly Guid SeasonId = Guid.NewGuid();

    [Theory]
    [InlineData(GrottoWorksRoles.Community)]
    [InlineData(GrottoWorksRoles.Leader)]
    [InlineData(GrottoWorksRoles.MaterialOfficer)]
    [InlineData(GrottoWorksRoles.Volunteer)]
    public void Season_management_preserves_the_existing_access_denied_code(string role)
    {
        Action manageSeason = () => WorkAreaAccess.EnsureSeasonManagement(User(role, CommunityId));
        var error = manageSeason.Should().Throw<DomainException>().Which;
        error.Code.Should().Be("SEASON_ACCESS_DENIED");
        error.StatusCode.Should().Be(403);
    }

    [Fact]
    public void Community_creation_uses_token_unit_and_rejects_override_or_missing_claim()
    {
        var user = User(GrottoWorksRoles.Community, CommunityId);
        WorkAreaAccess.ResolveCreateCommunity(user, null).Should().Be(CommunityId);
        WorkAreaAccess.ResolveCreateCommunity(user, CommunityId).Should().Be(CommunityId);
        Action changeUnit = () => WorkAreaAccess.ResolveCreateCommunity(user, Guid.NewGuid());
        Action missingClaim = () => WorkAreaAccess.ResolveCreateCommunity(User(GrottoWorksRoles.Community), null);
        changeUnit.Should().Throw<DomainException>();
        missingClaim.Should().Throw<DomainException>();
    }

    [Fact]
    public void Parish_reads_community_area_but_only_manages_parish_area()
    {
        var user = User(GrottoWorksRoles.Parish);
        WorkAreaAccess.EnsureCanRead(user, Area(CommunityId));
        WorkAreaAccess.EnsureCanManage(user, Area(null));
        Action manageCommunity = () => WorkAreaAccess.EnsureCanManage(user, Area(CommunityId));
        manageCommunity.Should().Throw<DomainException>();
    }

    [Fact]
    public void Community_management_and_scene_reads_stay_in_own_unit()
    {
        var user = User(GrottoWorksRoles.Community, CommunityId);
        WorkAreaAccess.EnsureCanManage(user, Area(CommunityId));
        Action foreignRead = () => WorkAreaAccess.EnsureCanRead(user, Area(Guid.NewGuid()));
        Action parishEdit = () => WorkAreaAccess.EnsureCanManage(user, Area(null));
        foreignRead.Should().Throw<DomainException>();
        parishEdit.Should().Throw<DomainException>();
        Action lifecycle = () => WorkAreaAccess.EnsureSeasonManagement(user);
        lifecycle.Should().Throw<DomainException>();
    }

    [Fact]
    public void Admin_and_assigned_leader_keep_management_rights()
    {
        var leader = User(GrottoWorksRoles.Leader);
        var area = Area(CommunityId, leader.UserId);
        WorkAreaAccess.EnsureCanManage(User(GrottoWorksRoles.Admin), area);
        WorkAreaAccess.EnsureCanManage(leader, area, allowAssignedLeader: true);
        Action assignment = () => WorkAreaAccess.EnsureCanManage(leader, area);
        assignment.Should().Throw<DomainException>();
    }

    [Fact]
    public void Assignees_require_exact_unit_including_null_parish_unit()
    {
        WorkAreaAccess.EnsureSameUnit(null, null);
        WorkAreaAccess.EnsureSameUnit(CommunityId, CommunityId);
        Action parishToCommunity = () => WorkAreaAccess.EnsureSameUnit(null, CommunityId);
        Action communityToParish = () => WorkAreaAccess.EnsureSameUnit(CommunityId, null);
        Action otherCommunity = () => WorkAreaAccess.EnsureSameUnit(Guid.NewGuid(), CommunityId);
        parishToCommunity.Should().Throw<DomainException>();
        communityToParish.Should().Throw<DomainException>();
        otherCommunity.Should().Throw<DomainException>();
    }

    [Fact]
    public async Task Admin_transfer_fails_closed_and_preserves_assignments_and_version()
    {
        var area = Area(CommunityId, Guid.NewGuid());
        var areas = new FakeWorkAreaRepository(); areas.Items.Add(area);
        var seasons = new FakeSeasonRepository();
        seasons.Items.Add(Season.Create(SeasonId, ParishId, Guid.NewGuid(), "Season", 2026,
            new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), SeasonStatus.Planning,
            null, null, DateTimeOffset.UtcNow));
        var leader = area.LeaderUserId; var officer = area.MaterialOfficerUserId; var version = area.Version;
        var handler = new AssignWorkAreaCommunityCommandHandler(areas, seasons,
            new FakeCommunityRepository(), User(GrottoWorksRoles.Admin));
        var action = () => handler.HandleAsync(new AssignWorkAreaCommunityCommand(area.Id, null, version));
        (await action.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("WORK_AREA_TRANSFER_SAFETY_UNAVAILABLE");
        area.CommunityId.Should().Be(CommunityId);
        area.LeaderUserId.Should().Be(leader); area.MaterialOfficerUserId.Should().Be(officer);
        area.Version.Should().Be(version); areas.SaveChangesCount.Should().Be(0);
    }

    [Fact]
    public async Task Community_paging_filters_before_count_and_responsibilities_cover_both_assignments()
    {
        await using var db = new ParishCoordinationDbContext(new DbContextOptionsBuilder<ParishCoordinationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var leader = Guid.NewGuid(); var officer = Guid.NewGuid();
        db.Seasons.Add(Season.Create(SeasonId, ParishId, Guid.NewGuid(), "Season", 2026,
            new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), SeasonStatus.Planning,
            null, null, DateTimeOffset.UtcNow));
        db.WorkAreas.AddRange(Area(CommunityId, leader, officer), Area(Guid.NewGuid()), Area(null));
        await db.SaveChangesAsync();
        var repository = new WorkAreaRepository(db);
        var (items, total) = await repository.GetPagedByCommunityAsync(SeasonId, CommunityId, 1, 1, null);
        total.Should().Be(1); items.Should().ContainSingle().Which.CommunityId.Should().Be(CommunityId);
        (await repository.HasUserResponsibilitiesAsync(leader)).Should().BeTrue();
        (await repository.HasUserResponsibilitiesAsync(officer)).Should().BeTrue();
        (await repository.HasUserResponsibilitiesAsync(Guid.NewGuid())).Should().BeFalse();
    }

    [Fact]
    public async Task Material_officer_paging_and_direct_reads_exclude_other_and_unassigned_areas()
    {
        await using var db = new ParishCoordinationDbContext(new DbContextOptionsBuilder<ParishCoordinationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var user = User(GrottoWorksRoles.MaterialOfficer);
        var own = Area(null, officer: user.UserId);
        var ownCommunity = Area(CommunityId, officer: user.UserId);
        var other = Area(null, officer: Guid.NewGuid());
        var unassigned = Area(null);
        db.Seasons.Add(Season.Create(SeasonId, ParishId, Guid.NewGuid(), "Season", 2026,
            new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), SeasonStatus.Planning,
            null, null, DateTimeOffset.UtcNow));
        db.WorkAreas.AddRange(own, ownCommunity, other, unassigned);
        await db.SaveChangesAsync();
        var repository = new WorkAreaRepository(db);
        var (page1, total) = await repository.GetPagedByMaterialOfficerAsync(SeasonId, user.UserId, 1, 1, "id,asc");
        var (page2, _) = await repository.GetPagedByMaterialOfficerAsync(SeasonId, user.UserId, 2, 1, "id,asc");
        total.Should().Be(2);
        page1.Concat(page2).Select(a => a.Id).Should().BeEquivalentTo(new[] { own.Id, ownCommunity.Id });
        WorkAreaAccess.EnsureCanRead(user, own);
        foreach (var hidden in new[] { other, unassigned })
        {
            Action read = () => WorkAreaAccess.EnsureCanRead(user, hidden);
            read.Should().Throw<DomainException>();
        }
    }

    private static FakeCurrentUser User(string role, Guid? communityId = null) => new()
    { IsAuthenticated = true, Role = role, ParishId = ParishId, CommunityId = communityId };

    private static WorkArea Area(Guid? communityId, Guid? leader = null, Guid? officer = null) =>
        WorkArea.Create(Guid.NewGuid(), SeasonId, communityId, null, leader, officer, "Area", null,
            null, null, WorkAreaStatus.Planned, DateTimeOffset.UtcNow);
}

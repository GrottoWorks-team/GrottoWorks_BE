using FluentAssertions;
using TaskExecution.Application.Assignments;
using TaskExecution.Application.Tasks;
using TaskExecution.Domain;
using TaskExecution.Domain.Assignments;

namespace TaskExecution.UnitTests.Application;

/// <summary>
/// 03/12/2026: TNV đọc đơn đăng ký của chính mình từ BE (`GET /users/me/applications`) và BE chỉ cho TNV đọc nhiệm vụ
/// của khu thuộc cộng đoàn mình (hoặc khu đang xin hỗ trợ nhân lực).
/// </summary>
public sealed class VolunteerApplicationTests
{
    [Fact]
    public async Task My_applications_lists_only_the_callers_application_rows()
    {
        var areaCommunity = Guid.NewGuid();
        var f = new AssignmentTestFixture(areaCommunityId: areaCommunity, volunteerCommunityId: areaCommunity);
        f.Store.Add(TaskAssignment.Apply(f.Task.Id, f.User.UserId, "xin tham gia", DateTimeOffset.UtcNow));
        f.Store.Add(TaskAssignment.Apply(f.Task.Id, f.VolunteerId, null, DateTimeOffset.UtcNow));

        var rows = await f.Service.MyApplicationsAsync();

        rows.Should().ContainSingle();
        rows[0].VolunteerId.Should().Be(f.User.UserId);
        rows[0].Status.Should().Be("PENDING");
    }

    [Fact]
    public async Task Guard_blocks_a_volunteer_of_another_community()
    {
        var f = new AssignmentTestFixture(areaCommunityId: Guid.NewGuid(), volunteerCommunityId: Guid.NewGuid());
        f.User.Role = "VOLUNTEER";
        f.Identity.Items[f.User.UserId] = f.Identity.Items[f.User.UserId] with
        {
            Role = "VOLUNTEER", CommunityId = Guid.NewGuid()
        };
        var guard = new VolunteerTaskAreaGuard(new AssignmentTestFixture.TestScopes(f.Season, f.Area), f.Identity,
            f.SupportLink, f.Store, f.User);

        var act = () => guard.EnsureCanReadTasksAsync(f.Area.WorkAreaId);

        (await act.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("TASK_AREA_OUTSIDE_COMMUNITY");
    }

    [Fact]
    public async Task Guard_allows_the_other_community_when_the_area_publishes_staffing_support()
    {
        var f = new AssignmentTestFixture(areaCommunityId: Guid.NewGuid(), volunteerCommunityId: Guid.NewGuid());
        f.User.Role = "VOLUNTEER";
        f.Identity.Items[f.User.UserId] = f.Identity.Items[f.User.UserId] with
        {
            Role = "VOLUNTEER", CommunityId = Guid.NewGuid()
        };
        f.SupportLink.HasOpenForArea = true;
        var guard = new VolunteerTaskAreaGuard(new AssignmentTestFixture.TestScopes(f.Season, f.Area), f.Identity,
            f.SupportLink, f.Store, f.User);

        await guard.EnsureCanReadTasksAsync(f.Area.WorkAreaId);
    }

    [Fact]
    public async Task Guard_allows_reading_a_task_the_volunteer_already_applied_to()
    {
        var f = new AssignmentTestFixture(areaCommunityId: Guid.NewGuid(), volunteerCommunityId: Guid.NewGuid());
        f.User.Role = "VOLUNTEER";
        f.Identity.Items[f.User.UserId] = f.Identity.Items[f.User.UserId] with
        {
            Role = "VOLUNTEER", CommunityId = Guid.NewGuid()
        };
        var application = TaskAssignment.Apply(f.Task.Id, f.User.UserId, null, DateTimeOffset.UtcNow);
        f.Store.Add(application);
        var guard = new VolunteerTaskAreaGuard(new AssignmentTestFixture.TestScopes(f.Season, f.Area), f.Identity,
            f.SupportLink, f.Store, f.User);

        await guard.EnsureCanReadTaskAsync(f.Task.Id, f.Area.WorkAreaId);
    }

    [Fact]
    public async Task Guard_does_not_restrict_staff_roles()
    {
        var f = new AssignmentTestFixture(areaCommunityId: Guid.NewGuid(), volunteerCommunityId: Guid.NewGuid());
        var guard = new VolunteerTaskAreaGuard(new AssignmentTestFixture.TestScopes(f.Season, f.Area), f.Identity,
            f.SupportLink, f.Store, f.User);

        await guard.EnsureCanReadTasksAsync(f.Area.WorkAreaId);
    }
}

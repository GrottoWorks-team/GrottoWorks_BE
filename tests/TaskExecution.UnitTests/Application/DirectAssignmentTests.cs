using FluentAssertions;
using TaskExecution.Application.Assignments;
using TaskExecution.Contracts.Events;
using TaskExecution.Domain;
using TaskExecution.Domain.Assignments;
using TaskExecution.Domain.Tasks;

namespace TaskExecution.UnitTests.Application;

public sealed class DirectAssignmentTests
{
    /// <summary>
    /// 03/12/2026: trưởng khu không được lách luật "chỉ làm việc của cộng đoàn mình" bằng nút phân công tay —
    /// TNV khác cộng đoàn bị chặn khi nhiệm vụ KHÔNG có yêu cầu hỗ trợ nhân lực đang mở.
    /// </summary>
    [Fact]
    public async Task Direct_assignment_blocks_a_volunteer_of_another_community()
    {
        var f = new AssignmentTestFixture(areaCommunityId: Guid.NewGuid(), volunteerCommunityId: Guid.NewGuid());

        var act = () => f.Service.AssignAsync(f.Command());

        (await act.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("TASK_ASSIGNEE_OUTSIDE_AREA");
        f.Store.Items.Should().BeEmpty();
    }

    /// <summary>Yêu cầu hỗ trợ nhân lực đang mở cho chính nhiệm vụ đó thì vẫn phân công được TNV khu khác.</summary>
    [Fact]
    public async Task Direct_assignment_allows_other_community_when_staffing_support_is_open()
    {
        var f = new AssignmentTestFixture(areaCommunityId: Guid.NewGuid(), volunteerCommunityId: Guid.NewGuid());
        f.SupportLink.HasOpen = true;

        var result = await f.Service.AssignAsync(f.Command());

        result.Status.Should().Be(AssignmentStatus.Pending);
        f.Store.Items.Should().HaveCount(1);
    }

    [Fact]
    public async Task Two_volunteers_competing_for_last_slot_only_reserve_one()
    {
        var f = new AssignmentTestFixture();
        var second = Guid.NewGuid();
        f.Identity.Items[second] = f.Identity.Items[f.VolunteerId] with { UserId=second };
        var outcomes = await System.Threading.Tasks.Task.WhenAll(new[] {f.VolunteerId,second}.Select(async id =>
        {
            try { await f.Service.AssignAsync(f.Command() with {VolunteerId=id}); return "CREATED"; }
            catch (DomainRuleException error) { return error.Code; }
        }));
        outcomes.Should().BeEquivalentTo(new[] {"CREATED","TASK_CAPACITY_EXCEEDED"});
        f.Store.Items.Should().HaveCount(1);
    }

    [Fact]
    public async Task Material_officer_reads_task_assignments_to_choose_the_reimbursement_payee()
    {
        // 08/12/2026: MO nhập phiếu hoàn ứng cần danh sách TNV của việc để chọn đúng người nhận tiền.
        var f = new AssignmentTestFixture();
        await f.Service.AssignAsync(f.Command());
        f.ServeAsMaterialOfficer();

        var rows = await f.Service.ListAsync(f.Task.Id);

        rows.Should().ContainSingle().Which.VolunteerId.Should().Be(f.VolunteerId);
    }

    [Theory]
    [InlineData("VOLUNTEER")]
    [InlineData("COMMUNITY")]
    public async Task Non_manager_cannot_read_the_assignment_list(string role)
    {
        var f = new AssignmentTestFixture();
        f.User.Role = role;

        var act = () => f.Service.ListAsync(f.Task.Id);

        (await act.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("WORK_AREA_ACCESS_DENIED");
    }

    [Fact]
    public async Task Assigned_leader_creates_pending_assignment_with_capacity_and_event()
    {
        var f = new AssignmentTestFixture();
        f.Store.ScheduleConflict = true;
        var result = await f.Service.AssignAsync(f.Command());
        result.Status.Should().Be(AssignmentStatus.Pending);
        result.Warnings.Should().Contain("SCHEDULE_CONFLICT");
        f.Store.Items.Single().ReservesCapacity.Should().BeTrue();
        f.Task.Version.Should().Be(2);
        f.Events.Items.Single().EventType.Should().Be(TaskEventTypes.AssignmentCreated);
        f.Events.Items.Single().ActorId.Should().Be(f.User.UserId);
        f.Store.Saves.Should().Be(1);
    }

    [Fact]
    public async Task Duplicate_request_does_not_create_second_assignment()
    {
        var f = new AssignmentTestFixture();
        await f.Service.AssignAsync(f.Command());
        var act = () => f.Service.AssignAsync(f.Command());
        (await act.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("TASK_ASSIGNMENT_DUPLICATE");
        f.Store.Items.Should().HaveCount(1);
    }

    [Fact]
    public void Full_capacity_requires_explicit_override()
    {
        var row = TaskAssignment.Assign(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),null,false,false,null,DateTimeOffset.UtcNow);
        var act = () => AssignmentService.EnsureCapacity([row],1,false);
        act.Should().Throw<DomainRuleException>().Which.Code.Should().Be("TASK_CAPACITY_EXCEEDED");
        AssignmentService.EnsureCapacity([row],1,true);
    }

    [Fact]
    public async Task Inactive_user_and_different_tenant_are_rejected()
    {
        var f = new AssignmentTestFixture();
        f.Identity.Items[f.VolunteerId] = f.Identity.Items[f.VolunteerId] with { Status="LOCKED" };
        var act = () => f.Service.AssignAsync(f.Command());
        (await act.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("USER_NOT_ACTIVE");
        f.Identity.Items[f.VolunteerId] = f.Identity.Items[f.VolunteerId] with { Status="ACTIVE",ParishId=Guid.NewGuid() };
        (await act.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("PARISH_ACCESS_DENIED");
    }

    [Fact]
    public async Task Unknown_skill_level_requires_an_explicit_audited_override()
    {
        var f = new AssignmentTestFixture();
        f.Task.ReplaceSkills([new TaskSkillRequirement(Guid.NewGuid(),"ADVANCED",null)],null,DateTimeOffset.UtcNow);
        var act = () => f.Service.AssignAsync(f.Command());
        (await act.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("TASK_SKILL_MISMATCH");
        var assigned = await f.Service.AssignAsync(f.Command() with { OverrideSkillMismatch=true,OverrideReason="Approved exception" });
        f.Store.Items.Single().OverrideSkillMismatch.Should().BeTrue();
        f.Store.Items.Single().OverrideReason.Should().Be("Approved exception");
        assigned.VolunteerId.Should().Be(f.VolunteerId);
    }

    [Fact]
    public void Override_requires_reason_and_preserves_actor_audit()
    {
        var leader = Guid.NewGuid();
        var act = () => TaskAssignment.Assign(Guid.NewGuid(),Guid.NewGuid(),leader,null,true,false,null,DateTimeOffset.UtcNow);
        act.Should().Throw<DomainRuleException>();
        var row = TaskAssignment.Assign(Guid.NewGuid(),Guid.NewGuid(),leader,null,true,false,"  Required extra volunteer  ",DateTimeOffset.UtcNow);
        row.OverrideReason.Should().Be("Required extra volunteer");
        row.AssignedBy.Should().Be(leader);
    }

    [Fact]
    public void A_no_show_stops_reserving_the_slot()
    {
        var now = DateTimeOffset.UtcNow;
        var row = TaskAssignment.Assign(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null, false, false, null, now);
        row.Accept(null, now);
        row.ReservesCapacity.Should().BeTrue();

        row.MarkNoShow("  Không đến, không liên lạc được  ", row.Version, now);

        row.Status.Should().Be(AssignmentStatus.NoShow);
        row.ReservesCapacity.Should().BeFalse();
        row.ResponseReason.Should().Be("Không đến, không liên lạc được");
        AssignmentService.EnsureCapacity([row], 1, false);
    }

    [Fact]
    public void A_pending_application_or_missing_reason_cannot_be_marked_no_show()
    {
        var now = DateTimeOffset.UtcNow;
        var pending = TaskAssignment.Assign(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null, false, false, null, now);
        var missingReason = () => pending.MarkNoShow(" ", null, now);
        missingReason.Should().Throw<DomainRuleException>().Which.Code.Should().Be("TASK_ASSIGNMENT_INVALID_STATE");

        pending.Accept(null, now);
        var blank = () => pending.MarkNoShow("  ", null, now);
        blank.Should().Throw<DomainRuleException>().Which.Code.Should().Be("ASSIGNMENT_REASON_REQUIRED");
    }

    [Fact]
    public async Task The_leader_marks_a_no_show_and_the_slot_is_free_again()
    {
        var f = new AssignmentTestFixture();
        var created = await f.Service.AssignAsync(f.Command());
        var row = f.Store.Items.Single();
        row.Accept(created.Version, DateTimeOffset.UtcNow);

        var result = await f.Service.MarkNoShowAsync(row.Id, "Không đến đúng giờ", row.Version);

        result.Status.Should().Be(AssignmentStatus.NoShow);
        row.ReservesCapacity.Should().BeFalse();
        f.Events.Items.Select(item => item.EventType).Should().Contain(TaskEventTypes.AssignmentNoShow);
        AssignmentService.EnsureCapacity([row], 1, false);
    }
}

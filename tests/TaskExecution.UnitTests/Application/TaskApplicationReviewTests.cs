using FluentAssertions;
using TaskExecution.Domain;
using TaskExecution.Domain.Assignments;

namespace TaskExecution.UnitTests.Application;

public sealed class TaskApplicationReviewTests
{
    [Fact]
    public async Task Approval_uses_the_same_row_and_reserves_capacity_without_another_acceptance()
    {
        var f = new AssignmentTestFixture();
        var row = TaskAssignment.Apply(f.Task.Id, f.VolunteerId, null, DateTimeOffset.UtcNow);
        f.Store.Add(row);
        var dto = await f.Service.ApproveApplicationAsync(row.Id, 1);
        dto.Status.Should().Be(AssignmentStatus.Accepted);
        row.ReservesCapacity.Should().BeTrue();
        f.Store.Items.Should().ContainSingle();
        f.Events.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task Approval_cannot_claim_a_slot_already_reserved_by_a_direct_assignment()    {
        var f = new AssignmentTestFixture();
        await f.Service.AssignAsync(f.Command());
        var row = TaskAssignment.Apply(f.Task.Id, Guid.NewGuid(), null, DateTimeOffset.UtcNow);
        f.Identity.Items[row.VolunteerId] = new(row.VolunteerId,"Other","ACTIVE","VOLUNTEER",f.User.ParishId,null,[]);
        f.Store.Add(row);
        var act = () => f.Service.ApproveApplicationAsync(row.Id,1);
        await act.Should().ThrowAsync<DomainRuleException>().Where(e=>e.Code=="TASK_CAPACITY_EXCEEDED");
        row.Status.Should().Be(AssignmentStatus.Pending);
    }

    [Fact]
    public async Task Rejection_keeps_history_and_does_not_reserve_a_slot()
    {
        var f = new AssignmentTestFixture();
        var row = TaskAssignment.Apply(f.Task.Id, f.VolunteerId,"original",DateTimeOffset.UtcNow);
        f.Store.Add(row);
        var dto = await f.Service.RejectApplicationAsync(row.Id," not suitable ",1);
        dto.Status.Should().Be("REJECTED");
        dto.Reason.Should().Be("not suitable");
        row.Note.Should().Be("original");
        row.ReservesCapacity.Should().BeFalse();
        var act = () => f.Service.ApproveApplicationAsync(row.Id,1);
        await act.Should().ThrowAsync<DomainRuleException>().Where(e=>e.Code=="TASK_ASSIGNMENT_VERSION_MISMATCH");
    }

    [Fact]
    public async Task The_applicant_withdraws_their_own_pending_application()
    {
        // P2-7: TNV bận đột xuất tự huỷ đơn — suất không còn bị coi là “đã đăng ký”.
        var f = new AssignmentTestFixture();
        f.User.Role = "VOLUNTEER";
        f.Identity.Items[f.User.UserId] = new(f.User.UserId, "Volunteer caller", "ACTIVE", "VOLUNTEER", f.User.ParishId, null, []);
        var row = TaskAssignment.Apply(f.Task.Id, f.User.UserId, null, DateTimeOffset.UtcNow);
        f.Store.Add(row);

        var dto = await f.Service.CancelApplicationAsync(row.Id, 1);

        dto.Status.Should().Be("CANCELLED");
        row.ReservesCapacity.Should().BeFalse();
        f.Events.Items.Should().Contain(item => item.EventType == TaskExecution.Contracts.Events.TaskEventTypes.AssignmentResponded);

        var again = () => f.Service.CancelApplicationAsync(row.Id, row.Version);
        await again.Should().ThrowAsync<DomainRuleException>().Where(e => e.Code == "TASK_APPLICATION_INVALID_STATE");
    }

    [Fact]
    public async Task Somebody_else_cannot_withdraw_the_application()
    {
        var f = new AssignmentTestFixture();
        var row = TaskAssignment.Apply(f.Task.Id, Guid.NewGuid(), null, DateTimeOffset.UtcNow);
        f.Identity.Items[row.VolunteerId] = new(row.VolunteerId, "Other", "ACTIVE", "VOLUNTEER", f.User.ParishId, null, []);
        f.Store.Add(row);

        var act = () => f.Service.CancelApplicationAsync(row.Id, 1);

        await act.Should().ThrowAsync<DomainRuleException>().Where(e => e.Code == "TASK_APPLICATION_ACCESS_DENIED");
        row.Status.Should().Be(AssignmentStatus.Pending);
    }
}

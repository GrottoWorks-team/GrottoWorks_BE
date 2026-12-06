using FluentAssertions;
using TaskExecution.Domain;
using TaskExecution.Domain.Attendance;

namespace TaskExecution.UnitTests.Application;

/// <summary>02/12/2026 — trưởng khu đóng phiên chấm công hộ (F-ATT closeAttendanceSession).</summary>
public sealed class AttendanceCloseTests
{
    private static async Task<(AssignmentTestFixture Fixture, AttendanceTestStore Store, AttendanceSession Session, Guid LeaderId)>
        OpenSessionAsync(DateTimeOffset? checkIn = null)
    {
        var (f, assignmentId) = await CheckInRequestTests.ReadyVolunteerAsync();
        var leaderId = f.Area.LeaderUserId!.Value;
        var store = new AttendanceTestStore(f);
        var session = AttendanceCheckOutTests.OpenSession(
            assignmentId, f.VolunteerId, checkIn ?? DateTimeOffset.UtcNow.AddMinutes(-45));
        store.Add(session);
        return (f, store, session, leaderId);
    }

    private static void AsLeader(AssignmentTestFixture fixture, Guid leaderId)
    {
        fixture.User.UserId = leaderId;
        fixture.User.Role = "LEADER";
    }

    [Fact]
    public async Task Leader_closes_the_open_session_and_records_who_and_why()
    {
        var (f, store, session, leaderId) = await OpenSessionAsync();
        AsLeader(f, leaderId);

        var result = await f.Attendance(store).CloseSessionAsync(session.Id, 1, "TNV quên check-out, đã xác nhận qua điện thoại");

        result.Status.Should().Be(AttendanceStatus.Closed);
        result.CheckOutAt.Should().NotBeNull();
        result.ApprovedMinutes.Should().BeInRange(44, 46);
        result.Version.Should().Be(2);
        store.Saves.Should().Be(1);

        var hours = f.Events.Items.Single(e => e.EventType == "attendance.hours.approved");
        var payload = hours.Payload;
        payload.GetProperty("closedOnBehalf").GetBoolean().Should().BeTrue();
        payload.GetProperty("closedByUserId").GetGuid().Should().Be(leaderId);
        payload.GetProperty("reason").GetString().Should().Contain("quên check-out");
        payload.GetProperty("volunteerUserId").GetGuid().Should().Be(f.VolunteerId);
    }

    [Fact]
    public async Task Volunteer_of_another_area_and_blank_reason_are_rejected()
    {
        var (f, store, session, leaderId) = await OpenSessionAsync();

        // TNV (không phải trưởng khu) → 403.
        var act = () => f.Attendance(store).CloseSessionAsync(session.Id, 1, "Đóng hộ cho xong việc");
        await act.Should().ThrowAsync<DomainRuleException>().Where(e => e.Code == "WORK_AREA_ACCESS_DENIED");

        // PARISH cùng giáo xứ được phép.
        f.User.Role = "PARISH";
        (await f.Attendance(store).CloseSessionAsync(session.Id, 1, "Ban hành giáo chốt sổ giờ công")).Status
            .Should().Be(AttendanceStatus.Closed);
    }

    [Fact]
    public async Task Stale_version_is_a_precondition_failure_and_a_second_close_is_a_conflict()
    {
        var (f, store, session, leaderId) = await OpenSessionAsync();
        AsLeader(f, leaderId);
        var service = f.Attendance(store);

        var stale = () => service.CloseSessionAsync(session.Id, 7, "Đóng hộ phiên bị bỏ quên");
        await stale.Should().ThrowAsync<DomainRuleException>().Where(e => e.Code == "ATTENDANCE_VERSION_MISMATCH");

        await service.CloseSessionAsync(session.Id, 1, "Đóng hộ phiên bị bỏ quên");
        var again = () => service.CloseSessionAsync(session.Id, 2, "Đóng hộ lần hai");
        await again.Should().ThrowAsync<DomainRuleException>().Where(e => e.Code == "ATTENDANCE_NOT_OPEN");
    }

    [Fact]
    public async Task Reason_shorter_than_five_characters_is_rejected_before_touching_the_session()
    {
        var (f, store, session, leaderId) = await OpenSessionAsync();
        AsLeader(f, leaderId);

        var act = () => f.Attendance(store).CloseSessionAsync(session.Id, 1, "ok");
        await act.Should().ThrowAsync<DomainRuleException>().Where(e => e.Code == "ATTENDANCE_CLOSE_REASON_REQUIRED");
        store.Saves.Should().Be(0);
        session.Status.Should().Be(AttendanceStatus.Open);
    }

    [Fact]
    public async Task Unknown_session_returns_not_found()
    {
        var (f, store, _, leaderId) = await OpenSessionAsync();
        AsLeader(f, leaderId);

        var act = () => f.Attendance(store).CloseSessionAsync(Guid.NewGuid(), 1, "Không tìm thấy phiên");
        await act.Should().ThrowAsync<DomainRuleException>().Where(e => e.Code == "ATTENDANCE_NOT_FOUND");
    }
}

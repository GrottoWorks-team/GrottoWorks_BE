using FluentAssertions;
using TaskExecution.Domain;
using TaskExecution.Domain.Support;

namespace TaskExecution.UnitTests.Application;

public sealed class SupportFulfillmentTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-03T10:00:00Z");

    private static SupportRequest DonationRequest() =>
        SupportRequest.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), SupportType.MaterialDonation,
            null, null, [], [new(null, Guid.NewGuid(), 5, null)], Now);

    [Fact]
    public void Donation_request_can_be_marked_fulfilled_by_hand_and_closed()
    {
        // 03/12/2026: MATERIAL_DONATION không có response nên không tự fulfilled — xác nhận tay rồi close.
        var request = DonationRequest();
        request.Publish(1, Now);
        var actor = Guid.NewGuid();

        request.FulfillManually(actor, request.Version, Now).Should().BeTrue();
        request.Status.Should().Be(SupportRequestStatus.Fulfilled);
        request.FulfillManually(actor, request.Version, Now).Should().BeFalse();

        request.Close(SupportRequestStatus.Closed, "Đã nhận đủ quà", actor, request.Version, Now).Should().BeTrue();
        request.Status.Should().Be(SupportRequestStatus.Closed);
    }

    [Fact]
    public void Staffing_request_can_also_be_confirmed_by_hand_when_people_were_assigned_directly()
    {
        // 03/12/2026: phân công trực tiếp ngoài luồng vẫn phải đóng được yêu cầu.
        var request = SupportRequest.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), SupportType.Staffing,
            null, null, [new(null, "Thợ điện", 1, null, [], Guid.NewGuid())], [], Now);
        request.Publish(1, Now);

        request.FulfillManually(Guid.NewGuid(), request.Version, Now).Should().BeTrue();
        request.Status.Should().Be(SupportRequestStatus.Fulfilled);
    }
}

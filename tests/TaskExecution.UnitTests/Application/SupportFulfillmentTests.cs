using FluentAssertions;
using TaskExecution.Domain;
using TaskExecution.Domain.Support;

namespace TaskExecution.UnitTests.Application;

public sealed class SupportFulfillmentTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-03T10:00:00Z");

    [Fact]
    public void Direct_donations_count_towards_the_material_demand_and_fulfil_the_request()
    {
        // 03/12/2026: quyên góp thực nhận tự cộng vào nhu cầu — không cần xác nhận tay nữa.
        var materialId = Guid.NewGuid();
        var request = DonationRequest(materialId, required: 5);
        request.Publish(1, Now);

        request.ReceiveExternalMaterial(materialId, 2, Guid.NewGuid(), Now).Should().BeTrue();
        request.Status.Should().Be(SupportRequestStatus.PartiallyFulfilled);

        request.ReceiveExternalMaterial(materialId, 3, Guid.NewGuid(), Now).Should().BeTrue();
        request.Status.Should().Be(SupportRequestStatus.Fulfilled);
    }

    [Fact]
    public void Unknown_material_is_ignored()
    {
        var request = DonationRequest(Guid.NewGuid(), required: 5);
        request.Publish(1, Now);

        request.ReceiveExternalMaterial(Guid.NewGuid(), 1, Guid.NewGuid(), Now).Should().BeFalse();
        request.Status.Should().Be(SupportRequestStatus.Published);
    }

    private static SupportRequest DonationRequest(Guid materialId, decimal required) =>
        SupportRequest.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), SupportType.MaterialDonation,
            null, null, [], [new(null, materialId, required, null)], Now);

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

    [Fact]
    public void Leader_direct_assignment_records_the_volunteer_on_their_behalf()
    {
        // 06/12/2026 (BUG): duyệt đơn đăng ký của TNV cho nhiệm vụ có yêu cầu hỗ trợ đang mở bị 403
        // SUPPORT_RESPONSE_ACCESS_DENIED "Individual volunteers may only offer themselves." — vì luật tự ứng cử
        // áp cả cho hành động phân công của trưởng khu. directAssignment bỏ qua luật đó, SubmittedBy là trưởng khu.
        var request = StaffingRequest(out var positionId);
        request.Publish(1, Now);
        var leader = Guid.NewGuid();
        var volunteer = Guid.NewGuid();

        var response = request.OfferResponse(leader, null, [new(positionId, volunteer)], [],
            "Phân công trực tiếp từ nhiệm vụ", Now, directAssignment: true);

        response.SubmittedBy.Should().Be(leader);
        response.VolunteerId.Should().BeNull();
        response.Members.Should().ContainSingle().Which.VolunteerId.Should().Be(volunteer);
    }

    [Fact]
    public void Offering_another_person_without_direct_assignment_is_still_forbidden()
    {
        var request = StaffingRequest(out var positionId);
        request.Publish(1, Now);

        Action offer = () => request.OfferResponse(Guid.NewGuid(), null, [new(positionId, Guid.NewGuid())], [], null, Now);

        offer.Should().Throw<DomainRuleException>().Where(error => error.Code == "SUPPORT_RESPONSE_ACCESS_DENIED");
    }

    private static SupportRequest StaffingRequest(out Guid positionId)
    {
        var request = SupportRequest.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), SupportType.Staffing,
            null, null, [new(null, "Thợ điện", 1, null, [], Guid.NewGuid())], [], Now);
        positionId = request.Positions.Single().Id;
        return request;
    }
}

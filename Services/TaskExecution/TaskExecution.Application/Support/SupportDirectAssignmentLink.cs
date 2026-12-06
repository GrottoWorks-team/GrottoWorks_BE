using TaskExecution.Domain.Support;

namespace TaskExecution.Application.Support;

/// <summary>
/// 03/12/2026: trưởng khu thường phân công TNV ngoài khu trực tiếp ở màn nhiệm vụ thay vì duyệt qua yêu cầu hỗ trợ.
/// Dịch vụ này ghi nhận phân công đó vào vị trí nhân lực đang mở của yêu cầu (taskId trùng), để yêu cầu
/// tự chuyển PARTIALLY_FULFILLED/FULFILLED thay vì đứng độc lập.
/// </summary>
public sealed class SupportDirectAssignmentLink(ISupportRequestRepository requests, TimeProvider clock)
{
    public async Task LinkAsync(Guid taskId, Guid volunteerId, Guid assignmentId, Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        var open = await requests.GetOpenStaffingRequestsForTaskAsync(taskId, cancellationToken);
        foreach (var candidate in open)
        {
            var linked = await requests.InRequestTransactionAsync(candidate.Id, async () =>
            {
                var request = await requests.GetAsync(candidate.Id, true, cancellationToken);
                if (request is null) return false;
                var position = request.Positions.FirstOrDefault(row => row.TaskId == taskId);
                if (position is null) return false;

                var members = request.Responses.SelectMany(response => response.Members).ToList();
                var accepted = members.Count(member => member.PositionId == position.Id &&
                    ((member.Status == SupportMemberStatus.Approved && member.ParticipationAccepted) ||
                     member.Status == SupportMemberStatus.Completed));
                if (accepted >= position.RequiredVolunteerCount) return false;
                if (members.Any(member => member.VolunteerId == volunteerId &&
                    member.Status is SupportMemberStatus.Pending or SupportMemberStatus.Approved or SupportMemberStatus.Completed))
                    return false;

                var now = clock.GetUtcNow();
                // 06/12/2026: duyệt đơn / gán việc là hành động của trưởng khu, không phải TNV tự ứng cử → directAssignment.
                var response = request.OfferResponse(actorUserId, null,
                    [new SupportMemberInput(position.Id, volunteerId)], [], "Phân công trực tiếp từ nhiệm vụ", now,
                    directAssignment: true);
                var member = response.Members.Single();
                request.ReviewMember(member.Id, approve: true, assignmentId, actorUserId,
                    "Phân công trực tiếp", expectedVersion: null, now, requiresConfirmation: false);
                await requests.SaveAsync(cancellationToken);
                return true;
            }, cancellationToken);
            if (linked) return;
        }
    }
}

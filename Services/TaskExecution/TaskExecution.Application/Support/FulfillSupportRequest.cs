using System.Text.Json;
using BuildingBlocks.Security;
using TaskExecution.Application.Events;
using TaskExecution.Application.Scopes;
using TaskExecution.Application.Users;
using TaskExecution.Contracts.Events;
using TaskExecution.Domain;
using TaskExecution.Domain.Support;

namespace TaskExecution.Application.Support;

/// <summary>
/// 03/12/2026: yêu cầu hỗ trợ vật tư quyên góp (MATERIAL_DONATION/MIXED) không có response để BE tự tính
/// "đủ", nên trưởng khu/thủ kho xác nhận tay khi đã nhận đủ quà. Sau đó mới close được (Close yêu cầu FULFILLED).
/// </summary>
public sealed class FulfillSupportRequestHandler(ISupportRequestRepository requests, TaskScopeAccess scopes,
    ActiveUserAccess users, ITaskEventOutbox outbox, ITaskCorrelationContext correlation, TimeProvider clock,
    ICurrentUser currentUser)
{
    public Task<SupportRequestDto> HandleAsync(Guid requestId, int? version, CancellationToken ct = default) =>
        requests.InRequestTransactionAsync(requestId, async () =>
        {
            var request = await requests.GetAsync(requestId, true, ct)
                ?? throw DomainRuleException.NotFound("SUPPORT_REQUEST_NOT_FOUND", "The support request does not exist.");

            var (area, _) = currentUser.Role == GrottoWorksRoles.MaterialOfficer
                ? await scopes.GetWorkAreaForMaterialOfficerWriteAsync(request.WorkAreaId, ct)
                : await scopes.GetWorkAreaForLeaderWriteAsync(request.WorkAreaId, ct);
            var actor = await users.EnsureCallerAsync(area.ParishId, ct);
            var now = clock.GetUtcNow();
            var previousStatus = JsonNamingPolicy.SnakeCaseUpper.ConvertName(request.Status.ToString());
            if (request.FulfillManually(actor.UserId, version, now))
            {
                outbox.Add(new TaskIntegrationEvent(Guid.NewGuid(), "support.request.fulfilled", 1, now,
                    correlation.CorrelationId, actor.UserId, area.ParishId, request.SeasonId, "support_request",
                    request.Id, request.Version, JsonSerializer.SerializeToElement(new
                    {
                        supportRequestId = request.Id,
                        workAreaId = request.WorkAreaId,
                        previousStatus,
                        status = request.Status.ToString().ToUpperInvariant(),
                        fulfilledBy = actor.UserId
                    })));
                await requests.SaveAsync(ct);
            }

            return SupportRequestDto.From(request);
        }, ct);
}

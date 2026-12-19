using System.Text.Json;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using ParishCoordination.Contracts.Events;
using Resource.Application.Scope;
using Resource.Domain.Inventory;
using Resource.Infrastructure.Data;

namespace Resource.Infrastructure.Messaging;

/// <summary>
/// <c>planning.season.cloned</c> (02/12/2026): copies the material estimate (<c>material_requirement</c>) of every source
/// work area onto the cloned one, so a season cloned from an old season starts with the same estimate. Idempotent: a
/// target that already holds estimate lines is skipped (the inbox receipt guards redelivery).
/// </summary>
public sealed class SeasonClonedConsumer(IScopeReplicationInbox inbox, ResourceDbContext db) : IConsumer<PlanningIntegrationEvent>
{
    private const string ConsumerName = "season-cloned-material-requirements";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task Consume(ConsumeContext<PlanningIntegrationEvent> context)
    {
        var message = context.Message;
        if (!string.Equals(message.EventType, SeasonClonedPayload.EventType, StringComparison.Ordinal))
        {
            return Task.CompletedTask;
        }

        var payload = message.Payload.Deserialize<SeasonClonedPayload>(Json)
            ?? throw new FormatException("Invalid planning.season.cloned payload.");
        if (payload.SeasonId == Guid.Empty || payload.Areas is null ||
            payload.Areas.Any(area => area.SourceWorkAreaId == Guid.Empty || area.TargetWorkAreaId == Guid.Empty))
        {
            throw new FormatException("Invalid planning.season.cloned payload.");
        }

        return inbox.ExecuteAsync(ConsumerName, message.EventId, payload.SeasonId,
            () => CopyAsync(payload, context.CancellationToken), context.CancellationToken);
    }

    private async Task CopyAsync(SeasonClonedPayload payload, CancellationToken cancellationToken)
    {
        var targets = payload.Areas.Select(area => area.TargetWorkAreaId).ToList();
        if (await db.MaterialRequirements.AnyAsync(requirement => targets.Contains(requirement.WorkAreaId), cancellationToken))
        {
            return;
        }

        var sources = payload.Areas.Select(area => area.SourceWorkAreaId).ToList();
        var rows = await db.MaterialRequirements.AsNoTracking()
            .Where(requirement => sources.Contains(requirement.WorkAreaId) && requirement.Status == RequirementStatus.Active)
            .ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        foreach (var pair in payload.Areas)
        {
            foreach (var row in rows.Where(row => row.WorkAreaId == pair.SourceWorkAreaId))
            {
                db.MaterialRequirements.Add(MaterialRequirement.Create(
                    pair.TargetWorkAreaId, row.MaterialId, row.RequiredQuantity, row.ExistingQuantity, row.Note, now));
            }
        }
    }
}

public sealed class SeasonClonedConsumerDefinition : ConsumerDefinition<SeasonClonedConsumer>
{
    public SeasonClonedConsumerDefinition() { EndpointName = "resource-season-clones"; ConcurrentMessageLimit = 2; }

    protected override void ConfigureConsumer(IReceiveEndpointConfigurator endpoint, IConsumerConfigurator<SeasonClonedConsumer> consumer, IRegistrationContext context) =>
        endpoint.UseMessageRetry(retry => { retry.Ignore<FormatException>(); retry.Intervals(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15)); });
}

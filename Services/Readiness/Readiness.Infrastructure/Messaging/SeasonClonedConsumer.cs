using System.Text.Json;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using ParishCoordination.Contracts.Events;
using Readiness.Application.Scope;
using Readiness.Domain.Checklists;
using Readiness.Infrastructure.Data;

namespace Readiness.Infrastructure.Messaging;

/// <summary>
/// <c>planning.season.cloned</c> (02/12/2026): copies the readiness checklist of every source work area onto the cloned
/// one — same name and items, but PLANNING with no results or evidence (the leader starts the inspection again).
/// Idempotent: a target that already has a checklist is skipped, and the inbox receipt guards redelivery.
/// </summary>
public sealed class SeasonClonedConsumer(IScopeReplicationInbox inbox, ReadinessDbContext db) : IConsumer<PlanningIntegrationEvent>
{
    private const string ConsumerName = "season-cloned-readiness-checklists";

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
        if (await db.Checklists.AnyAsync(checklist => targets.Contains(checklist.WorkAreaId), cancellationToken))
        {
            return;
        }

        var sources = payload.Areas.Select(area => area.SourceWorkAreaId).ToList();
        var checklists = await db.Checklists.AsNoTracking().Include(checklist => checklist.Items)
            .Where(checklist => sources.Contains(checklist.WorkAreaId))
            .ToListAsync(cancellationToken);
        if (checklists.Count == 0)
        {
            return;
        }

        foreach (var pair in payload.Areas)
        {
            foreach (var source in checklists.Where(checklist => checklist.WorkAreaId == pair.SourceWorkAreaId))
            {
                var items = source.Items
                    .OrderBy(item => item.Position)
                    .Select(item => new ItemDefinition(item.Name, item.Description, item.Mandatory))
                    .ToList();
                db.Checklists.Add(ReadinessChecklist.Create(pair.TargetWorkAreaId, source.Name, items));
            }
        }
    }
}

public sealed class SeasonClonedConsumerDefinition : ConsumerDefinition<SeasonClonedConsumer>
{
    public SeasonClonedConsumerDefinition() { EndpointName = "readiness-season-clones"; ConcurrentMessageLimit = 2; }

    protected override void ConfigureConsumer(IReceiveEndpointConfigurator endpoint, IConsumerConfigurator<SeasonClonedConsumer> consumer, IRegistrationContext context) =>
        endpoint.UseMessageRetry(retry => { retry.Ignore<FormatException>(); retry.Intervals(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15)); });
}

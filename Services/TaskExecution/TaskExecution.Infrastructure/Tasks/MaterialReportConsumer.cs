using System.Text.Json;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Resource.Contracts.Events;
using TaskExecution.Infrastructure.Data;

namespace TaskExecution.Infrastructure.Tasks;

/// <summary>
/// P2-10 (01/12/2026): remembers that Resource received a material report for a task. A dismantling task cannot be
/// approved as completed before that, so recovered tools/materials are never silently written off.
/// </summary>
public sealed class MaterialReportIngestion(TaskExecutionDbContext db)
{
    public async Task HandleAsync(ResourceIntegrationEvent message, CancellationToken cancellationToken)
    {
        if (message.EventType != MaterialReportSubmitted.EventType)
        {
            return;
        }

        MaterialReportSubmitted report;
        try
        {
            report = message.Payload.Deserialize<MaterialReportSubmitted>(JsonSerializerOptions.Web)
                ?? throw new FormatException("Missing material report payload.");
        }
        catch (JsonException exception)
        {
            // Poison message: retrying cannot help.
            throw new FormatException("Invalid material report payload.", exception);
        }

        if (message.EventId == Guid.Empty || report.TaskMaterialReportId == Guid.Empty || report.TaskId == Guid.Empty ||
            message.AggregateId != report.TaskMaterialReportId || message.Version != MaterialReportSubmitted.Version ||
            message.AggregateType is not ("task_material_report" or "material_report"))
        {
            throw new FormatException("Invalid material report identity.");
        }

        var task = await db.Tasks.FirstOrDefaultAsync(row => row.Id == report.TaskId, cancellationToken);
        if (task is null || task.MaterialReportReceived)
        {
            // Unknown task (not ours) or already recorded — both are no-ops.
            return;
        }

        task.MarkMaterialReportReceived();
        await db.SaveChangesAsync(cancellationToken);
    }
}

public sealed class MaterialReportConsumer(MaterialReportIngestion ingestion) : IConsumer<ResourceIntegrationEvent>
{
    public Task Consume(ConsumeContext<ResourceIntegrationEvent> context) =>
        ingestion.HandleAsync(context.Message, context.CancellationToken);
}

public sealed class MaterialReportConsumerDefinition : ConsumerDefinition<MaterialReportConsumer>
{
    public MaterialReportConsumerDefinition()
    {
        EndpointName = "task-material-report-events";
        ConcurrentMessageLimit = 4;
    }

    protected override void ConfigureConsumer(IReceiveEndpointConfigurator endpoint,
        IConsumerConfigurator<MaterialReportConsumer> consumer, IRegistrationContext context) =>
        endpoint.UseMessageRetry(retry =>
        {
            retry.Ignore<FormatException>();
            retry.Intervals(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15));
        });
}

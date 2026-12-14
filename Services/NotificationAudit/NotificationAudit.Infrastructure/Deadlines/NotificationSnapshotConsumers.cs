using MassTransit;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.EntityFrameworkCore;
using NotificationAudit.Infrastructure.Data;
using TaskExecution.Contracts.Events;

namespace NotificationAudit.Infrastructure.Deadlines;

public sealed class NotificationSnapshotIngestion(NotificationAuditDbContext db,TimeProvider clock)
{
    private static readonly JsonSerializerOptions LegacyJson = CreateLegacyJson();

    public async Task ApplyTaskAsync(TaskScopeSnapshot snapshot,CancellationToken ct)
    {
        if(snapshot.SchemaVersion!=1 || snapshot.EventId==Guid.Empty || snapshot.TaskId==Guid.Empty || snapshot.SourceVersion<=0 || snapshot.AssigneeUserIds is null ||
            snapshot.AssigneeUserIds.Any(id=>id==Guid.Empty) || snapshot.Season is null || snapshot.Season.ParishId==Guid.Empty || snapshot.WorkArea is null ||
            snapshot.WorkAreaId!=snapshot.WorkArea.WorkAreaId || snapshot.Season.SeasonId!=snapshot.WorkArea.SeasonId ||
            snapshot.Season.ParishId!=snapshot.WorkArea.ParishId)
            throw new FormatException("Invalid task reminder snapshot.");
        await ExecuteAsync(snapshot,$"task-deadline:{snapshot.TaskId}",async ()=>
        {
            var row=await db.Set<NotificationTaskDeadline>().SingleOrDefaultAsync(item=>item.TaskId==snapshot.TaskId,ct);
            if(row is not null && row.SourceVersion>snapshot.SourceVersion)return;
            if(row is null){row=new NotificationTaskDeadline {TaskId=snapshot.TaskId};db.Add(row);}
            else if(row.SourceVersion==snapshot.SourceVersion && (row.Deadline.HasValue || snapshot.Deadline is null))return;
            // Deadline is required in the source domain. Null in legacy wire schemas means unknown, not clear.
            var deadline=snapshot.Deadline ?? row.Deadline;
            if(row.SourceVersion>0 && row.Deadline!=deadline)row.DeadlineGeneration++;
            row.ParishId=snapshot.Season.ParishId;row.SeasonId=snapshot.Season.SeasonId;row.SourceVersion=snapshot.SourceVersion;
            row.Deadline=deadline;row.Status=snapshot.Status;row.Assignees=snapshot.AssigneeUserIds.Distinct().ToArray();
        },ct);
    }
    private static string Fingerprint<T>(T value)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
    private async Task ExecuteAsync(TaskScopeSnapshot snapshot,string key,Func<Task> apply,CancellationToken ct)
    {
        var eventId = snapshot.EventId;
        var fingerprint = Fingerprint(snapshot);
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if (db.Database.IsRelational())
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key},0))",ct);
        var existing=await db.Set<NotificationSnapshotReceipt>().SingleOrDefaultAsync(row=>row.EventId==eventId,ct);
        if(existing is not null)
        {
            if(existing.SourceKey!=key || !MatchesFingerprint(existing.Fingerprint, fingerprint, snapshot))
                throw new FormatException("Snapshot identity was reused with different source context.");
            await tx.CommitAsync(ct);return;
        }
        await apply();db.Add(new NotificationSnapshotReceipt {EventId=eventId,SourceKey=key,Fingerprint=fingerprint,ReceivedAt=clock.GetUtcNow()});
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
    }

    private static bool MatchesFingerprint(string stored, string current, TaskScopeSnapshot snapshot)
    {
        if (stored == current) return true;
        if (snapshot.CreatedByUserId.HasValue) return false;

        // Legacy receipts were hashed before this nullable field existed. Keep their original
        // fingerprint and still compare every other field, including timestamp and array order.
        var legacyHash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(snapshot, LegacyJson)));
        return stored == legacyHash;
    }

    private static JsonSerializerOptions CreateLegacyJson()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(type =>
        {
            if (type.Type != typeof(TaskScopeSnapshot)) return;
            var creator = type.Properties.Single(property => property.Name == nameof(TaskScopeSnapshot.CreatedByUserId));
            type.Properties.Remove(creator);
        });
        // Serialize the old typed contract directly. A JSON-node round trip changes escaping
        // of timestamp offsets, which would produce a different hash for an unchanged message.
        return new JsonSerializerOptions { TypeInfoResolver = resolver };
    }
}
public sealed class NotificationTaskSnapshotConsumer(NotificationSnapshotIngestion ingestion) : IConsumer<TaskScopeSnapshot>
{public Task Consume(ConsumeContext<TaskScopeSnapshot> context)=>ingestion.ApplyTaskAsync(context.Message,context.CancellationToken);}
public sealed class NotificationTaskSnapshotConsumerDefinition : ConsumerDefinition<NotificationTaskSnapshotConsumer>
{
    public NotificationTaskSnapshotConsumerDefinition(){EndpointName="notification-task-snapshots";ConcurrentMessageLimit=4;}
    protected override void ConfigureConsumer(IReceiveEndpointConfigurator endpoint,IConsumerConfigurator<NotificationTaskSnapshotConsumer> consumer,IRegistrationContext context)=>Retry(endpoint);
    internal static void Retry(IReceiveEndpointConfigurator endpoint)=>endpoint.UseMessageRetry(retry=>{retry.Ignore<FormatException>();retry.Intervals(TimeSpan.FromSeconds(1),TimeSpan.FromSeconds(5),TimeSpan.FromSeconds(15));});
}

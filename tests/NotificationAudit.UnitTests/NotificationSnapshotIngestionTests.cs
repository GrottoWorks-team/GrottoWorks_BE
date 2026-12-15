using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using NotificationAudit.Infrastructure.Data;
using NotificationAudit.Infrastructure.Deadlines;
using TaskExecution.Contracts.Events;
using Xunit;

namespace NotificationAudit.UnitTests;

public sealed class NotificationSnapshotIngestionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Replay_accepts_legacy_and_current_fingerprints_without_rewriting_the_receipt(bool legacy)
    {
        using var db = CreateDb();
        var snapshot = Snapshot();
        var receipt = Receipt(snapshot, legacy);
        db.Add(receipt);
        await db.SaveChangesAsync();
        var fingerprint = receipt.Fingerprint;
        var receivedAt = receipt.ReceivedAt;
        db.ChangeTracker.Clear();

        await new NotificationSnapshotIngestion(db, TimeProvider.System).ApplyTaskAsync(snapshot, default);

        var stored = await db.Set<NotificationSnapshotReceipt>().SingleAsync();
        Assert.Equal(fingerprint, stored.Fingerprint);
        Assert.Equal(receivedAt, stored.ReceivedAt);
        Assert.Empty(await db.Set<NotificationTaskDeadline>().ToListAsync());
    }

    [Theory]
    [InlineData("creator")]
    [InlineData("status")]
    [InlineData("timestamp")]
    [InlineData("sourceKey")]
    public async Task Legacy_receipt_still_rejects_real_changes_to_the_same_event(string changed)
    {
        using var db = CreateDb();
        var snapshot = Snapshot();
        var receipt = Receipt(snapshot, legacy: true);
        if (changed == "sourceKey") receipt.SourceKey = "task-deadline:another-task";
        db.Add(receipt);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var altered = changed switch
        {
            "creator" => snapshot with { CreatedByUserId = Guid.NewGuid() },
            "status" => snapshot with { Status = "COMPLETED" },
            "timestamp" => snapshot with { CapturedAt = snapshot.CapturedAt.AddSeconds(1) },
            _ => snapshot
        };

        await Assert.ThrowsAsync<FormatException>(() =>
            new NotificationSnapshotIngestion(db, TimeProvider.System).ApplyTaskAsync(altered, default));

        Assert.Single(await db.Set<NotificationSnapshotReceipt>().ToListAsync());
        Assert.Empty(await db.Set<NotificationTaskDeadline>().ToListAsync());
    }

    [Fact]
    public async Task New_snapshot_is_applied_once_and_stale_snapshot_cannot_regress_deadline_state()
    {
        using var db = CreateDb();
        var snapshot = Snapshot() with { SourceVersion = 5, CreatedByUserId = Guid.NewGuid() };
        var ingestion = new NotificationSnapshotIngestion(db, TimeProvider.System);
        await ingestion.ApplyTaskAsync(snapshot, default);
        db.ChangeTracker.Clear();
        await ingestion.ApplyTaskAsync(snapshot, default);
        await ingestion.ApplyTaskAsync(snapshot with
            { EventId = Guid.NewGuid(), SourceVersion = 4, Status = "OPEN" }, default);

        var deadline = await db.Set<NotificationTaskDeadline>().SingleAsync();
        Assert.Equal(5, deadline.SourceVersion);
        Assert.Equal("IN_PROGRESS", deadline.Status);
        Assert.Equal(snapshot.Deadline, deadline.Deadline);
        Assert.Equal(2, await db.Set<NotificationSnapshotReceipt>().CountAsync());
    }

    private static NotificationSnapshotReceipt Receipt(TaskScopeSnapshot snapshot, bool legacy)
    {
        // The historical contract had these typed fields and no CreatedByUserId property.
        var bytes = legacy
            ? JsonSerializer.SerializeToUtf8Bytes(new
            {
                snapshot.EventId, snapshot.SchemaVersion, snapshot.CapturedAt,
                snapshot.TaskId, snapshot.WorkAreaId, snapshot.Name, snapshot.TaskType, snapshot.Status,
                snapshot.PurchaseRequestId, snapshot.AssigneeUserIds, snapshot.SourceVersion,
                snapshot.Season, snapshot.WorkArea, snapshot.Materials, snapshot.Deadline
            })
            : JsonSerializer.SerializeToUtf8Bytes(snapshot);
        return new NotificationSnapshotReceipt
        {
            EventId = snapshot.EventId,
            SourceKey = $"task-deadline:{snapshot.TaskId}",
            Fingerprint = Convert.ToHexString(SHA256.HashData(bytes)),
            ReceivedAt = DateTimeOffset.UtcNow.AddDays(-10)
        };
    }

    private static NotificationAuditDbContext CreateDb() => new(
        new DbContextOptionsBuilder<NotificationAuditDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ReplaceService<IModelCustomizer, SnapshotModelCustomizer>()
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);

    private static TaskScopeSnapshot Snapshot()
    {
        var parishId = Guid.NewGuid();
        var seasonId = Guid.NewGuid();
        var areaId = Guid.NewGuid();
        return new(Guid.NewGuid(), 1, DateTimeOffset.UtcNow, Guid.NewGuid(), areaId, "Task", "WORK",
            "IN_PROGRESS", null, [Guid.NewGuid()], 1,
            new(seasonId, parishId, new(2026, 10, 1), new(2027, 1, 15), "ACTIVE", 1),
            new(areaId, seasonId, parishId, "Area", null, Guid.NewGuid(), null, null, null, "PLANNED", 1),
            [], DateTimeOffset.UtcNow.AddDays(1));
    }
    // These tests exercise snapshot ingestion, not the unrelated PostgreSQL audit/jsonb model.
    private sealed class SnapshotModelCustomizer(ModelCustomizerDependencies dependencies)
        : ModelCustomizer(dependencies)
    {
        public override void Customize(ModelBuilder modelBuilder, DbContext context)
        {
            base.Customize(modelBuilder, context);
            foreach (var entity in modelBuilder.Model.GetEntityTypes().ToArray())
            {
                if (entity.ClrType != typeof(NotificationTaskDeadline) &&
                    entity.ClrType != typeof(NotificationSnapshotReceipt))
                    modelBuilder.Ignore(entity.ClrType);
            }
        }
    }

}

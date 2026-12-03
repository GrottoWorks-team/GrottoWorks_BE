using Microsoft.EntityFrameworkCore;
using ParishCoordination.Domain.Entities;
using ParishCoordination.Infrastructure.Events;
using ParishCoordination.Infrastructure.Lifecycle;
using ParishCoordination.Contracts.Events;
using Microsoft.AspNetCore.Http;
using System.Text.Json;

namespace ParishCoordination.Infrastructure.Data;

public sealed class ParishCoordinationDbContext(DbContextOptions<ParishCoordinationDbContext> options,
    IHttpContextAccessor? httpContextAccessor = null)
    : DbContext(options)
{
    public DbSet<Parish> Parishes => Set<Parish>();

    public DbSet<Community> Communities => Set<Community>();

    public DbSet<Season> Seasons => Set<Season>();

    public DbSet<WorkArea> WorkAreas => Set<WorkArea>();

    public DbSet<WorkAreaCategory> WorkAreaCategories => Set<WorkAreaCategory>();

    /// <summary>02/12/2026 (3D phase B): bản thiết kế 3D đã lưu của khu vực + ảnh chụp từng lần lưu.</summary>
    public DbSet<WorkAreaScene> WorkAreaScenes => Set<WorkAreaScene>();

    public DbSet<SceneVersion> SceneVersions => Set<SceneVersion>();

    /// <summary>02/12/2026 (3D giai đoạn C): catalog mẫu model 3D dùng chung.</summary>
    public DbSet<DesignAsset> DesignAssets => Set<DesignAsset>();

    /// <summary>03/12/2026: template công trình dùng chung (scene nhiều lớp do trưởng khu chia sẻ).</summary>
    public DbSet<SceneTemplate> SceneTemplates => Set<SceneTemplate>();

    public DbSet<PlanningEventOutboxMessage> PlanningEventOutbox => Set<PlanningEventOutboxMessage>();

    public override int SaveChanges(bool acceptAllChangesOnSuccess) =>
        SaveChangesAsync(acceptAllChangesOnSuccess).GetAwaiter().GetResult();

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
        SaveChangesAsync(true, cancellationToken);

    public override async Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ChangeTracker.DetectChanges();
        var changesPlanning = ChangeTracker.Entries().Any(entry =>
            entry.Entity is Season or WorkArea && entry.State is EntityState.Added or EntityState.Modified);
        if (changesPlanning && Database.IsRelational() && Database.CurrentTransaction is null)
        {
            await using var transaction = await Database.BeginTransactionAsync(cancellationToken);
            await Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(71110305)", cancellationToken);
            var result = await SavePlanningChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        return await SavePlanningChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private async Task<int> SavePlanningChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken)
    {
        await ReconcileSeasonChangesAsync(cancellationToken);
        ChangeTracker.DetectChanges();
        var seasons = ChangeTracker.Entries<Season>()
            .Where(entry => entry.State is EntityState.Added or EntityState.Modified)
            .Select(entry => entry.Entity).ToList();
        var areas = ChangeTracker.Entries<WorkArea>()
            .Where(entry => entry.State is EntityState.Added or EntityState.Modified)
            .Select(entry => entry.Entity).ToList();

        foreach (var season in seasons)
        {
            var snapshot = PlanningSnapshotMapper.Scope(season);
            await StageAsync(PlanningEventOutboxMessage.Create(snapshot), cancellationToken);
            var entry = Entry(season);
            if (entry.State == EntityState.Modified && entry.Property(item => item.Status).IsModified)
            {
                var eventType = season.Status switch
                {
                    ParishCoordination.Domain.Enums.SeasonStatus.Active => "planning.season.activated",
                    ParishCoordination.Domain.Enums.SeasonStatus.Completed => "planning.season.completed",
                    ParishCoordination.Domain.Enums.SeasonStatus.Archived => "planning.season.archived",
                    _ => null
                };
                if (eventType is not null)
                {
                    var recipients = await WorkAreas.Where(area => area.SeasonId == season.Id).ToListAsync(cancellationToken);
                    var payload = PlanningSnapshotMapper.SeasonPayload(snapshot.Season,
                        recipients.Concat(WorkAreas.Local.Where(area => area.SeasonId == season.Id)).DistinctBy(area => area.Id));
                    await StageAsync(DomainEvent(snapshot, eventType, "season", payload), cancellationToken);
                }
            }
        }

        foreach (var area in areas)
        {
            var season = Seasons.Local.SingleOrDefault(item => item.Id == area.SeasonId)
                ?? await Seasons.AsNoTracking().SingleAsync(item => item.Id == area.SeasonId, cancellationToken);
            var snapshot = PlanningSnapshotMapper.Scope(season, area);
            await StageAsync(PlanningEventOutboxMessage.Create(snapshot), cancellationToken);
            var entry = Entry(area);
            var communityChanged = entry.Property(item => item.CommunityId).OriginalValue != area.CommunityId;
            var leaderChanged = entry.Property(item => item.LeaderUserId).OriginalValue != area.LeaderUserId;
            var officerChanged = entry.Property(item => item.MaterialOfficerUserId).OriginalValue != area.MaterialOfficerUserId;
            var eventType = entry.State == EntityState.Added ? "planning.work-area.created"
                : communityChanged || leaderChanged || officerChanged
                    ? "planning.work-area.assigned" : "planning.work-area.updated";
            var payload = eventType == "planning.work-area.assigned"
                ? PlanningSnapshotMapper.AssignmentPayload(snapshot.WorkArea!, communityChanged, leaderChanged, officerChanged)
                : JsonSerializer.SerializeToElement(snapshot.WorkArea!, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            await StageAsync(DomainEvent(snapshot, eventType, "work_area", payload), cancellationToken);
        }

        // EF commits the business changes and snapshots in the same SaveChanges transaction.
        return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private async Task ReconcileSeasonChangesAsync(CancellationToken cancellationToken)
    {
        ChangeTracker.DetectChanges();
        var changedSeasons = ChangeTracker.Entries<Season>()
            .Where(entry => entry.State is EntityState.Added or EntityState.Modified).ToList();
        var changedAreas = ChangeTracker.Entries<WorkArea>()
            .Where(entry => entry.State is EntityState.Added or EntityState.Modified).ToList();
        var seasonIds = changedSeasons.Select(entry => entry.Entity.Id)
            .Concat(changedAreas.Select(entry => entry.Entity.SeasonId)).Distinct().Order().ToArray();
        foreach (var seasonId in seasonIds)
        {
            var season = Seasons.Local.SingleOrDefault(x => x.Id == seasonId)
                ?? await Seasons.SingleOrDefaultAsync(x => x.Id == seasonId, cancellationToken);
            if (season is null) throw new InvalidOperationException("A Work Area must have an owning Season.");
            var stored = await Seasons.AsNoTracking().SingleOrDefaultAsync(x => x.Id == seasonId, cancellationToken);
            if (stored?.Status == ParishCoordination.Domain.Enums.SeasonStatus.Archived)
                throw new InvalidOperationException("An archived Season is immutable.");
            if (stored?.Status == ParishCoordination.Domain.Enums.SeasonStatus.Completed && changedAreas.Any(x => x.Entity.SeasonId == seasonId))
                throw new InvalidOperationException("Completed Season Work Areas are immutable.");
            var persistedAreas = await WorkAreas.Where(x => x.SeasonId == seasonId).ToListAsync(cancellationToken);
            var areas = persistedAreas.Concat(WorkAreas.Local.Where(x => x.SeasonId == seasonId)).DistinctBy(x => x.Id).ToList();
            var cleanupOpen = await HasOpenCleanupAsync(seasonId, cancellationToken);
            var entry = Entry(season);
            if (entry.State == EntityState.Modified && season.Status == ParishCoordination.Domain.Enums.SeasonStatus.Completed &&
                entry.Property(x => x.Status).OriginalValue == ParishCoordination.Domain.Enums.SeasonStatus.Ready)
            {
                // Same transaction/lock as inbound lifecycle events, including every area version and outbox.
                if (stored is null || stored.Version != entry.Property(x => x.Version).OriginalValue ||
                    areas.Count == 0 || areas.Any(x => x.Status != ParishCoordination.Domain.Enums.WorkAreaStatus.Ready))
                    throw new ParishCoordination.Application.Seasons.SeasonConcurrencyException(
                        new InvalidOperationException("Season readiness changed before completion."));
                season.CompleteWorkAreas(areas, season.UpdatedAt ?? DateTimeOffset.UtcNow);
            }
            else season.ReconcileReadiness(areas.Select(x => x.Status).ToArray(), DateTimeOffset.UtcNow, cleanupOpen);
        }
    }

    /// <summary>
    /// 03/12/2026: an end-of-season dismantling task keeps the season READY but switches it to the CLEANUP phase.
    /// Pending inbox rows are not projections yet, so only persisted rows and this unit of work count.
    /// </summary>
    private async Task<bool> HasOpenCleanupAsync(Guid seasonId, CancellationToken cancellationToken)
    {
        var tracked = ChangeTracker.Entries<LifecycleTaskProjection>().Select(entry => entry.Entity)
            .Where(x => x.SeasonId == seasonId).ToList();
        if (tracked.Any(IsOpenCleanup)) return true;
        var trackedIds = tracked.Select(x => x.TaskId).ToHashSet();
        return await Set<LifecycleTaskProjection>()
            .Where(x => x.SeasonId == seasonId && !trackedIds.Contains(x.TaskId))
            .AnyAsync(x => x.TaskType == "DISMANTLE" && x.Status != "COMPLETED" && x.Status != "CANCELLED", cancellationToken);
    }

    private static bool IsOpenCleanup(LifecycleTaskProjection row) =>
        string.Equals(row.TaskType, "DISMANTLE", StringComparison.OrdinalIgnoreCase) &&
        row.Status is not ("COMPLETED" or "CANCELLED");

    private PlanningEventOutboxMessage DomainEvent<T>(PlanningScopeSnapshot snapshot, string eventType,
        string aggregateType, T payload)
    {
        var http = httpContextAccessor?.HttpContext;
        Guid? actor = Guid.TryParse(http?.User.FindFirst("sub")?.Value, out var userId) ? userId : null;
        var correlationId = http?.Request.Headers["X-Correlation-Id"].FirstOrDefault() ?? Guid.NewGuid().ToString();
        return PlanningEventOutboxMessage.Create(new PlanningIntegrationEvent(Guid.NewGuid(), eventType, 1,
            snapshot.CapturedAt, correlationId, actor, snapshot.Season.ParishId, snapshot.Season.SeasonId,
            aggregateType, snapshot.AggregateId, snapshot.SourceVersion,
            JsonSerializer.SerializeToElement(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web))));
    }

    /// <summary>
    /// 02/12/2026: stages <c>planning.season.cloned</c> in the same transaction as the cloned season/work areas, so
    /// Resource (material estimate) and Readiness (checklist + items) copy their work-area data.
    /// </summary>
    public Task StageSeasonClonedAsync(
        Season season,
        Guid sourceSeasonId,
        IReadOnlyList<ParishCoordination.Contracts.Events.ClonedWorkArea> areas,
        CancellationToken cancellationToken = default)
    {
        var snapshot = PlanningSnapshotMapper.Scope(season);
        var payload = new ParishCoordination.Contracts.Events.SeasonClonedPayload(
            season.Id, sourceSeasonId, season.ParishId, areas);
        return StageAsync(
            DomainEvent(snapshot, ParishCoordination.Contracts.Events.SeasonClonedPayload.EventType, "season", payload),
            cancellationToken);
    }

    private async Task StageAsync(PlanningEventOutboxMessage message, CancellationToken cancellationToken)
    {
        if (PlanningEventOutbox.Local.Any(row => row.AggregateId == message.AggregateId &&
            row.SourceVersion == message.SourceVersion && row.EventType == message.EventType)) return;
        if (await PlanningEventOutbox.AnyAsync(row => row.AggregateId == message.AggregateId &&
            row.SourceVersion == message.SourceVersion && row.EventType == message.EventType, cancellationToken)) return;
        PlanningEventOutbox.Add(message);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ParishCoordinationDbContext).Assembly);
    }
}

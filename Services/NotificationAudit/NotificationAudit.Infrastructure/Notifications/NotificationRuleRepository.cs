using Microsoft.EntityFrameworkCore;
using NotificationAudit.Application.Notifications;
using NotificationAudit.Domain.Notifications;
using NotificationAudit.Infrastructure.Data;

namespace NotificationAudit.Infrastructure.Notifications;

internal sealed class NotificationRuleRepository(NotificationAuditDbContext dbContext) : INotificationRuleRepository
{
    public Task<NotificationRule?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.NotificationRules.SingleOrDefaultAsync(rule => rule.Id == id, cancellationToken);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new NotificationRuleConcurrencyException();
        }
    }
}

public interface INotificationRuleSeeder
{
    Task SeedAsync(CancellationToken cancellationToken = default);
}

public sealed class NotificationRuleSeeder(NotificationAuditDbContext dbContext, TimeProvider timeProvider)
    : INotificationRuleSeeder
{
    public static IReadOnlyDictionary<Guid, string> Catalog => NotificationRuleCatalog.All;

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(71110308)", cancellationToken);
        var existing = await dbContext.NotificationRules.AsNoTracking().ToListAsync(cancellationToken);
        dbContext.NotificationRules.AddRange(CreateMissingRules(existing, timeProvider.GetUtcNow()));

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public static IReadOnlyList<NotificationRule> CreateMissingRules(
        IReadOnlyCollection<NotificationRule> existing, DateTimeOffset now)
    {
        var existingIds = existing.Select(rule => rule.Id).ToHashSet();
        var existingEventTypes = existing.Select(rule => rule.EventType).ToHashSet(StringComparer.Ordinal);
        var missing = new List<NotificationRule>();

        foreach (var item in Catalog)
        {
            // Older databases may already store this event under a different rule ID.
            if (existingIds.Contains(item.Key) || existingEventTypes.Contains(item.Value))
                continue;

            missing.Add(NotificationRule.Create(item.Key, item.Value, now));
            existingIds.Add(item.Key);
            existingEventTypes.Add(item.Value);
        }

        return missing;
    }
}

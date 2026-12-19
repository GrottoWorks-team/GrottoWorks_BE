using Microsoft.EntityFrameworkCore;
using NotificationAudit.Application.Notifications;
using NotificationAudit.Domain.Notifications;
using NotificationAudit.Infrastructure.Data;

namespace NotificationAudit.Infrastructure.Notifications;

public sealed class DeviceTokenStore(NotificationAuditDbContext dbContext) : IDeviceTokenStore
{
    public Task<DeviceToken?> FindAsync(string token, CancellationToken cancellationToken = default) =>
        string.IsNullOrWhiteSpace(token)
            ? Task.FromResult<DeviceToken?>(null)
            : dbContext.DeviceTokens.SingleOrDefaultAsync(row => row.Token == token.Trim(), cancellationToken);

    public async Task<IReadOnlyList<DeviceToken>> ListActiveAsync(
        IReadOnlyCollection<Guid> userIds,
        CancellationToken cancellationToken = default) =>
        await dbContext.DeviceTokens.AsNoTracking()
            .Where(row => row.RevokedAt == null && userIds.Contains(row.UserId))
            .OrderBy(row => row.LastSeenAt)
            .ToListAsync(cancellationToken);

    public void Add(DeviceToken token) => dbContext.DeviceTokens.Add(token);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) =>
        dbContext.SaveChangesAsync(cancellationToken);
}

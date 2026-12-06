using NotificationAudit.Domain.Notifications;

namespace NotificationAudit.Application.Notifications;

/// <summary>
/// P2-6 (02/12/2026): turns freshly stored in-app notifications into pushes to the recipients' active devices.
/// Always best effort — the inbox row is the source of truth, a push is only a shortcut to it.
/// </summary>
public sealed class PushDispatcher(IDeviceTokenStore tokens, IPushSender sender)
{
    public async Task DispatchAsync(IReadOnlyCollection<Notification> notifications, CancellationToken cancellationToken = default)
    {
        if (!sender.Enabled || notifications.Count == 0)
        {
            return;
        }

        var recipientIds = notifications.Select(row => row.RecipientUserId).Distinct().ToList();
        var devices = await tokens.ListActiveAsync(recipientIds, cancellationToken);
        if (devices.Count == 0)
        {
            return;
        }

        var devicesByUser = devices.GroupBy(row => row.UserId).ToDictionary(group => group.Key, group => group.Select(row => row.Token).ToList());
        var messages = new List<PushMessage>();
        foreach (var notification in notifications)
        {
            if (!devicesByUser.TryGetValue(notification.RecipientUserId, out var destinations))
            {
                continue;
            }

            messages.AddRange(destinations.Select(token =>
                new PushMessage(token, notification.Title, notification.Body, notification.ReferenceType, notification.ReferenceId, notification.Id)));
        }

        if (messages.Count > 0)
        {
            await sender.SendAsync(messages, cancellationToken);
        }
    }
}

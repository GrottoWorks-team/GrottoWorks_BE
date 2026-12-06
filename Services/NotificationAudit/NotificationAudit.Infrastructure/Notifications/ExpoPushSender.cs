using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using NotificationAudit.Application.Notifications;

namespace NotificationAudit.Infrastructure.Notifications;

/// <summary>
/// P2-6 (02/12/2026): Expo push service sender — the mobile app is an Expo app, so its tokens are Expo push tokens and no
/// FCM/APNs credentials are needed on the server (Expo forwards to both stores). Disabled when <c>Push:Enabled</c> is off
/// or no endpoint is configured: the in-app inbox still works, the user just keeps polling.
/// </summary>
public sealed class ExpoPushSender(HttpClient client, ILogger<ExpoPushSender> logger) : IPushSender
{
    public bool Enabled => true;

    public async Task SendAsync(IReadOnlyCollection<PushMessage> messages, CancellationToken cancellationToken = default)
    {
        if (messages.Count == 0)
        {
            return;
        }

        var payload = messages.Select(message => new
        {
            to = message.Token,
            title = message.Title,
            body = message.Body,
            sound = "default",
            data = new
            {
                referenceType = message.ReferenceType,
                referenceId = message.ReferenceId,
                notificationId = message.NotificationId
            }
        }).ToArray();

        try
        {
            using var response = await client.PostAsJsonAsync(string.Empty, payload, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                // Best effort: a push failure must never fail the notification that is already stored.
                logger.LogWarning("Expo push rejected with {StatusCode}.", (int)response.StatusCode);
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(exception, "Expo push could not be delivered; the in-app inbox still has the notification.");
        }
    }
}

/// <summary>Used when push is not configured (local dev, tests): keeps the platform deterministic and silent.</summary>
public sealed class DisabledPushSender : IPushSender
{
    public bool Enabled => false;

    public Task SendAsync(IReadOnlyCollection<PushMessage> messages, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}

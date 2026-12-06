using BuildingBlocks.Security;
using BuildingBlocks.Web.Exceptions;
using NotificationAudit.Domain.Notifications;

namespace NotificationAudit.Application.Notifications;

public sealed record RegisterDeviceCommand(string Token, string Platform);

/// <summary>One push to send; <see cref="ReferenceType"/>/<see cref="ReferenceId"/> let the app deep-link,
/// <see cref="NotificationId"/> lets it mark the inbox row read on tap.</summary>
public sealed record PushMessage(
    string Token,
    string Title,
    string Body,
    string? ReferenceType,
    Guid? ReferenceId,
    Guid? NotificationId = null);

public interface IDeviceTokenStore
{
    Task<DeviceToken?> FindAsync(string token, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DeviceToken>> ListActiveAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default);

    void Add(DeviceToken token);

    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// P2-6: the transport that actually wakes the phone (Expo push service in this deployment). Implementations must never
/// throw for a single bad token: the in-app notification is already stored, the push is best effort.
/// </summary>
public interface IPushSender
{
    bool Enabled { get; }

    Task SendAsync(IReadOnlyCollection<PushMessage> messages, CancellationToken cancellationToken = default);
}

/// <summary>Registers the caller's phone so notifications can be pushed instead of polled every minute.</summary>
public sealed class RegisterDeviceCommandHandler(IDeviceTokenStore store, ICurrentUser currentUser)
{
    public async Task<Guid> HandleAsync(RegisterDeviceCommand command, CancellationToken cancellationToken = default)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId == Guid.Empty)
        {
            throw new DomainException("AUTH_REQUIRED", "Sign in before registering a device.", 401);
        }

        var now = DateTimeOffset.UtcNow;
        var existing = await store.FindAsync(command.Token ?? string.Empty, cancellationToken);
        if (existing is null)
        {
            DeviceToken token;
            try
            {
                token = DeviceToken.Register(currentUser.UserId, command.Token!, command.Platform, now);
            }
            catch (InvalidOperationException exception)
            {
                throw new DomainException("DEVICE_TOKEN_INVALID", exception.Message, 422);
            }

            store.Add(token);
            await store.SaveChangesAsync(cancellationToken);
            return token.DeviceTokenId;
        }

        // The same phone may log in with another account: the token moves to the caller.
        try
        {
            existing.Refresh(currentUser.UserId, command.Platform, now);
        }
        catch (InvalidOperationException exception)
        {
            throw new DomainException("DEVICE_TOKEN_INVALID", exception.Message, 422);
        }

        await store.SaveChangesAsync(cancellationToken);
        return existing.DeviceTokenId;
    }
}

/// <summary>Stops pushing to one device (logout, or the push service reported the token as dead).</summary>
public sealed class RevokeDeviceCommandHandler(IDeviceTokenStore store, ICurrentUser currentUser)
{
    public async Task HandleAsync(string token, CancellationToken cancellationToken = default)
    {
        var existing = await store.FindAsync(token, cancellationToken);
        // Unknown tokens are a no-op: logout must never fail because the row is already gone.
        if (existing is null || existing.UserId != currentUser.UserId)
        {
            return;
        }

        if (existing.Revoke(DateTimeOffset.UtcNow))
        {
            await store.SaveChangesAsync(cancellationToken);
        }
    }
}

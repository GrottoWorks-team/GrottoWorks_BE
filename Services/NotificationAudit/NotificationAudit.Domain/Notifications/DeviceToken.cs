namespace NotificationAudit.Domain.Notifications;

/// <summary>
/// <c>device_token</c> (P2-6, 02/12/2026): one push destination of a user's phone. A device re-registering refreshes the
/// same token instead of creating a duplicate; logging out (or the push service rejecting the token) revokes it so we
/// stop sending. The in-app inbox keeps working without any token — the token only saves the user from polling.
/// </summary>
public sealed class DeviceToken
{
    public const int MaxTokenLength = 400;
    public const int MaxPlatformLength = 20;

    public static readonly string[] Platforms = ["IOS", "ANDROID", "WEB"];

    private DeviceToken()
    {
    }

    public Guid DeviceTokenId { get; private set; }

    public Guid UserId { get; private set; }

    public string Token { get; private set; } = string.Empty;

    public string Platform { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset LastSeenAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public bool IsActive => RevokedAt is null;

    public static DeviceToken Register(Guid userId, string token, string platform, DateTimeOffset now)
    {
        if (userId == Guid.Empty)
        {
            throw new InvalidOperationException("A device token belongs to a user.");
        }

        var cleaned = token?.Trim();
        if (string.IsNullOrEmpty(cleaned) || cleaned.Length > MaxTokenLength)
        {
            throw new InvalidOperationException($"The push token must be 1–{MaxTokenLength} characters.");
        }

        var normalizedPlatform = NormalizePlatform(platform);
        return new DeviceToken
        {
            DeviceTokenId = Guid.NewGuid(),
            UserId = userId,
            Token = cleaned,
            Platform = normalizedPlatform,
            CreatedAt = now.ToUniversalTime(),
            LastSeenAt = now.ToUniversalTime()
        };
    }

    /// <summary>Re-registering the same token (app reopened) only refreshes it — and can undo a revoke.</summary>
    public void Refresh(Guid userId, string platform, DateTimeOffset now)
    {
        UserId = userId;
        Platform = NormalizePlatform(platform);
        LastSeenAt = now.ToUniversalTime();
        RevokedAt = null;
    }

    public bool Revoke(DateTimeOffset now)
    {
        if (RevokedAt is not null)
        {
            return false;
        }

        RevokedAt = now.ToUniversalTime();
        return true;
    }

    private static string NormalizePlatform(string? platform)
    {
        var normalized = platform?.Trim().ToUpperInvariant();
        return normalized is not null && Platforms.Contains(normalized)
            ? normalized
            : throw new InvalidOperationException("platform must be IOS, ANDROID or WEB.");
    }
}

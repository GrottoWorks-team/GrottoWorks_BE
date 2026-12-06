using BuildingBlocks.Security;
using BuildingBlocks.Web.Exceptions;
using FluentAssertions;
using NotificationAudit.Application.Notifications;
using NotificationAudit.Domain.Notifications;
using Xunit;

namespace NotificationAudit.UnitTests;

/// <summary>
/// P2-6 (02/12/2026): a phone registers its push token once, re-registering refreshes it, logout revokes it — and the
/// dispatcher only pushes to active tokens of the recipients that just got a notification.
/// </summary>
public sealed class DeviceTokenTests
{
    private static readonly Guid User = Guid.NewGuid();

    private sealed class FakeStore : IDeviceTokenStore
    {
        public List<DeviceToken> Rows { get; } = [];
        public int Saves { get; private set; }

        public Task<DeviceToken?> FindAsync(string token, CancellationToken cancellationToken = default) =>
            Task.FromResult(Rows.FirstOrDefault(row => row.Token == token));

        public Task<IReadOnlyList<DeviceToken>> ListActiveAsync(
            IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<DeviceToken>>(Rows.Where(row => row.IsActive && userIds.Contains(row.UserId)).ToList());

        public void Add(DeviceToken token) => Rows.Add(token);

        public Task SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            Saves++;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeSender : IPushSender
    {
        public bool Enabled { get; set; } = true;
        public List<PushMessage> Sent { get; } = [];

        public Task SendAsync(IReadOnlyCollection<PushMessage> messages, CancellationToken cancellationToken = default)
        {
            Sent.AddRange(messages);
            return Task.CompletedTask;
        }
    }

    private sealed class Caller(Guid? id = null) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public Guid UserId { get; } = id ?? DeviceTokenTests.User;
        public string Role => "VOLUNTEER";
        public Guid? ParishId => null;
        public Guid? CommunityId => null;
    }

    [Fact]
    public async Task Registering_twice_keeps_one_row_and_refreshes_it()
    {
        var store = new FakeStore();
        var handler = new RegisterDeviceCommandHandler(store, new Caller());

        await handler.HandleAsync(new RegisterDeviceCommand("ExponentPushToken[abc]", "ios"));
        await handler.HandleAsync(new RegisterDeviceCommand("ExponentPushToken[abc]", "ANDROID"));

        store.Rows.Should().ContainSingle();
        store.Rows[0].Platform.Should().Be("ANDROID");
        store.Rows[0].IsActive.Should().BeTrue();
        store.Saves.Should().Be(2);
    }

    [Fact]
    public async Task An_unknown_platform_or_anonymous_caller_is_rejected()
    {
        var store = new FakeStore();
        var handler = new RegisterDeviceCommandHandler(store, new Caller());

        (await FluentActions.Awaiting(() => handler.HandleAsync(new RegisterDeviceCommand("t", "WINDOWS")))
            .Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("DEVICE_TOKEN_INVALID");

        var anonymous = new RegisterDeviceCommandHandler(store, new AnonymousUser());
        (await FluentActions.Awaiting(() => anonymous.HandleAsync(new RegisterDeviceCommand("t", "IOS")))
            .Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("AUTH_REQUIRED");
    }

    [Fact]
    public async Task Logout_revokes_only_the_callers_token()
    {
        var store = new FakeStore();
        await new RegisterDeviceCommandHandler(store, new Caller()).HandleAsync(new RegisterDeviceCommand("mine", "IOS"));
        await new RegisterDeviceCommandHandler(store, new Caller(Guid.NewGuid())).HandleAsync(new RegisterDeviceCommand("other", "IOS"));

        var revoke = new RevokeDeviceCommandHandler(store, new Caller());
        await revoke.HandleAsync("other"); // not the caller's row → no-op
        store.Rows.Single(row => row.Token == "other").IsActive.Should().BeTrue();

        await revoke.HandleAsync("mine");
        store.Rows.Single(row => row.Token == "mine").IsActive.Should().BeFalse();
        await revoke.HandleAsync("missing"); // unknown token never throws
    }

    [Fact]
    public async Task The_dispatcher_pushes_only_to_active_devices_of_the_recipients()
    {
        var store = new FakeStore();
        var sender = new FakeSender();
        await new RegisterDeviceCommandHandler(store, new Caller()).HandleAsync(new RegisterDeviceCommand("phone-1", "IOS"));
        await new RegisterDeviceCommandHandler(store, new Caller(Guid.NewGuid())).HandleAsync(new RegisterDeviceCommand("phone-2", "IOS"));
        await new RevokeDeviceCommandHandler(store, new Caller(Guid.NewGuid())).HandleAsync("phone-2");

        var notification = Notification.Create(User, "task.assignment.created", "Việc mới", "Bạn được phân công.", "TASK", Guid.NewGuid(),
            DateTimeOffset.UtcNow);
        await new PushDispatcher(store, sender).DispatchAsync([notification]);

        sender.Sent.Should().ContainSingle().Which.Token.Should().Be("phone-1");
        sender.Sent[0].Title.Should().Be("Việc mới");
        // The app marks the inbox row read on tap, so the push must carry the notification id.
        sender.Sent[0].NotificationId.Should().Be(notification.Id);

        sender.Enabled = false;
        sender.Sent.Clear();
        await new PushDispatcher(store, sender).DispatchAsync([notification]);
        sender.Sent.Should().BeEmpty();
    }

    private sealed class AnonymousUser : ICurrentUser
    {
        public bool IsAuthenticated => false;
        public Guid UserId => Guid.Empty;
        public string Role => string.Empty;
        public Guid? ParishId => null;
        public Guid? CommunityId => null;
    }
}

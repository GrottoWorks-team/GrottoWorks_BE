using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using ParishCoordination.Application.Seasons.Commands.ArchiveSeason;
using ParishCoordination.Infrastructure.Closeout;

namespace ParishCoordination.UnitTests;

public sealed class SeasonArchiveLockClientTests
{
    private const string ApiKey = "archive-lock-test-key-at-least-32-characters";
    private static readonly SeasonArchiveLock Snapshot = new(Guid.NewGuid(), Guid.NewGuid(),
        new DateOnly(2026, 10, 1), new DateOnly(2027, 1, 15), 6);

    [Fact]
    public async Task All_four_services_receive_the_terminal_version_with_internal_authentication()
    {
        using var factory = new Clients();
        (await Client(factory).ConfirmAsync(Snapshot)).Should().BeTrue();
        factory.Requests.Should().HaveCount(4);
        factory.Requests.Should().Contain(row => row.Target == SeasonArchiveLockClient.TaskClientName &&
            row.Path == $"/internal/seasons/{Snapshot.SeasonId}/archive-lock");
        foreach (var request in factory.Requests)
        {
            request.ApiKey.Should().Be(ApiKey);
            request.Method.Should().Be(HttpMethod.Put);
            using var json = JsonDocument.Parse(request.Body);
            json.RootElement.GetProperty("status").GetString().Should().Be("ARCHIVED");
            json.RootElement.GetProperty("version").GetInt32().Should().Be(6);
            json.RootElement.GetProperty("parishId").GetGuid().Should().Be(Snapshot.ParishId);
            if (request.Target != SeasonArchiveLockClient.TaskClientName)
                request.Path.Should().Be($"/internal/season-scopes/{Snapshot.SeasonId}");
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task One_missing_acknowledgement_prevents_success(HttpStatusCode status)
    {
        using var factory = new Clients { FailedTarget = SeasonArchiveLockClient.ReadinessClientName, Status = status };
        (await Client(factory).ConfirmAsync(Snapshot)).Should().BeFalse();
        factory.Requests.Should().HaveCount(4);
    }

    [Fact]
    public async Task Missing_key_fails_closed_without_sending_requests()
    {
        using var factory = new Clients();
        (await Client(factory, "").ConfirmAsync(Snapshot)).Should().BeFalse();
        factory.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task Timeout_fails_closed_but_caller_cancellation_is_not_swallowed()
    {
        using var factory = new Clients { ThrowTimeout = true };
        (await Client(factory).ConfirmAsync(Snapshot)).Should().BeFalse();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var cancelled = () => Client(factory).ConfirmAsync(Snapshot, cancellation.Token);
        await cancelled.Should().ThrowAsync<OperationCanceledException>();
    }

    private static SeasonArchiveLockClient Client(Clients factory, string apiKey = ApiKey) => new(factory,
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["InternalApi:ApiKey"] = apiKey
        }).Build(), NullLogger<SeasonArchiveLockClient>.Instance);

    private sealed record Sent(string Target, HttpMethod Method, string Path, string ApiKey, string Body);

    private sealed class Clients : IHttpClientFactory, IDisposable
    {
        public string? FailedTarget { get; init; }
        public HttpStatusCode Status { get; init; } = HttpStatusCode.ServiceUnavailable;
        public bool ThrowTimeout { get; init; }
        public List<Sent> Requests { get; } = [];
        private readonly List<HttpClient> clients = [];

        public HttpClient CreateClient(string name)
        {
            var client = new HttpClient(new Handler(async (request, ct) =>
            {
                var body = await request.Content!.ReadAsStringAsync(ct);
                Requests.Add(new Sent(name, request.Method, request.RequestUri!.AbsolutePath,
                    request.Headers.GetValues("X-Internal-Api-Key").Single(), body));
                if (ThrowTimeout) throw new TaskCanceledException("Test timeout");
                return new HttpResponseMessage(name == FailedTarget ? Status : HttpStatusCode.OK);
            })) { BaseAddress = new Uri("http://test-service/") };
            clients.Add(client);
            return client;
        }

        public void Dispose() { foreach (var client in clients) client.Dispose(); }
    }

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using NotificationAudit.Application.Events;
using NotificationAudit.Infrastructure.Deadlines;
using Xunit;

namespace NotificationAudit.UnitTests;

public sealed class NotificationAudienceClientTests
{
    [Fact]
    public async Task Material_donation_request_notifies_every_volunteer_and_parish_user()
    {
        var parish = Guid.NewGuid(); var season = Guid.NewGuid(); var destination = Guid.NewGuid();
        var volunteer = Guid.NewGuid(); var committee = Guid.NewGuid();
        var audience = new Handler(request => new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { data = new[] {
            new { workAreaId = destination, parishId = parish, seasonId = season, materialOfficerUserId = Guid.NewGuid() } }})});
        var identity = new Handler(request =>
        {
            var path = request.RequestUri!.PathAndQuery;
            if (path.StartsWith("/internal/volunteers", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new {
                    data = new[] { new { userId = volunteer, status = "ACTIVE", role = "VOLUNTEER", parishId = parish, skills = Array.Empty<object>() } },
                    page = new { totalPages = 1 } }) };
            if (path.StartsWith("/internal/parish-users", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new {
                    data = new[] { new { userId = committee, status = "ACTIVE", role = "PARISH", parishId = parish, skills = Array.Empty<object>() } },
                    page = new { totalPages = 1 } }) };
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var recipients = await Create(audience, identity).ResolveAsync(Donation(parish, season, destination), default);

        Assert.NotNull(recipients);
        Assert.Equal(new[] { volunteer, committee }.Order(), recipients);
    }

    [Fact]
    public async Task Material_audience_comes_from_complete_authoritative_list_not_partial_projection()
    {
        var parish = Guid.NewGuid(); var season = Guid.NewGuid(); var destination = Guid.NewGuid();
        var first = Guid.NewGuid(); var second = Guid.NewGuid();
        var handler = new Handler(request =>
        {
            Assert.Equal("parish.local", request.RequestUri!.Host);
            Assert.Contains($"parishId={parish}", request.RequestUri.Query);
            Assert.Equal("correlation", request.Headers.GetValues("X-Correlation-Id").Single());
            Assert.Equal(new string('k', 32), request.Headers.GetValues("X-Internal-Api-Key").Single());
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { data = new[] {
                new { workAreaId = destination, parishId = parish, seasonId = season, materialOfficerUserId = Guid.NewGuid() },
                new { workAreaId = Guid.NewGuid(), parishId = parish, seasonId = season, materialOfficerUserId = first },
                new { workAreaId = Guid.NewGuid(), parishId = parish, seasonId = season, materialOfficerUserId = second }
            }})};
        });
        var resolver = Create(handler);
        var recipients = await resolver.ResolveAsync(Message(parish, season, destination), default);
        Assert.NotNull(recipients);
        Assert.Equal(new[] { first, second }.Order(), recipients);
    }

    [Fact]
    public async Task Missing_source_season_retains_context_instead_of_resolving_an_empty_audience()
    {
        var resolver = Create(new Handler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));
        Assert.Null(await resolver.ResolveAsync(Message(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()), default));
    }

    [Fact]
    public async Task Wrong_tenant_payload_is_not_accepted()
    {
        var resolver = Create(new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK) {
            Content = JsonContent.Create(new { data = new[] { new {
                workAreaId = Guid.NewGuid(), parishId = Guid.NewGuid(), seasonId = Guid.NewGuid()
            }}})
        }));
        Assert.Null(await resolver.ResolveAsync(Message(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()), default));
    }

    private static NotificationAudienceResolver Create(HttpMessageHandler handler) => Create(handler, handler);

    private static NotificationAudienceResolver Create(HttpMessageHandler planningHandler, HttpMessageHandler identityHandler)
    {
        var planning = new HttpClient(planningHandler) { BaseAddress = new Uri("http://parish.local/") };
        var identity = new HttpClient(identityHandler) { BaseAddress = new Uri("http://identity.local/") };
        return new NotificationAudienceResolver(identity, new Factory(planning),
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?> {
                ["InternalApi:ApiKey"] = new string('k',32) }).Build());
    }
    private static IncomingIntegrationEvent Message(Guid parish, Guid season, Guid destination) =>
        new(Guid.NewGuid(), "support.request.published", DateTimeOffset.UtcNow, "correlation", Guid.NewGuid(),
            parish, season, "support-request", Guid.NewGuid(), JsonSerializer.SerializeToElement(new {
                supportType = "MATERIAL", workAreaId = destination }));
    private static IncomingIntegrationEvent Donation(Guid parish, Guid season, Guid destination) =>
        new(Guid.NewGuid(), "support.request.published", DateTimeOffset.UtcNow, "correlation", Guid.NewGuid(),
            parish, season, "support-request", Guid.NewGuid(), JsonSerializer.SerializeToElement(new {
                supportType = "MATERIAL_DONATION", workAreaId = destination }));
    private sealed class Factory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }
    private sealed class Handler(Func<HttpRequestMessage,HttpResponseMessage> response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(response(request));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Supply_request_notifies_only_its_owning_committee(bool isCommunity)
    {
        var parish = Guid.NewGuid();
        var community = isCommunity ? Guid.NewGuid() : (Guid?)null;
        var owner = Guid.NewGuid();
        var foreign = Guid.NewGuid();
        var role = isCommunity ? "COMMUNITY" : "PARISH";
        var handler = new Handler(request =>
        {
            Assert.Contains("role=" + role, request.RequestUri!.Query);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new {
                data = new[] {
                    new { userId = owner, status = "ACTIVE", role, parishId = parish, communityId = community, skills = Array.Empty<object>() },
                    new { userId = foreign, status = "ACTIVE", role, parishId = parish, communityId = (Guid?)Guid.NewGuid(), skills = Array.Empty<object>() }
                }, page = new { totalPages = 1 }
            }) };
        });
        var message = new IncomingIntegrationEvent(Guid.NewGuid(), "purchase.request.submitted", DateTimeOffset.UtcNow,
            "correlation", Guid.NewGuid(), parish, Guid.NewGuid(), "purchase_request", Guid.NewGuid(),
            JsonSerializer.SerializeToElement(new { purchaseRequestId = Guid.NewGuid(), communityId = community }));
        Assert.Equal(new[] { owner }, await Create(handler).ResolveAsync(message, default));
    }
}

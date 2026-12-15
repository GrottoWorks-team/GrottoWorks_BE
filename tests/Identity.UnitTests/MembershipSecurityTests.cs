using System.Net;
using Identity.Application.Abstractions;
using Identity.Application.Admin;
using Identity.Domain;
using Identity.Domain.Entities;
using Identity.Infrastructure.Parish;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Identity.UnitTests;

public sealed class MembershipSecurityTests
{
    [Fact]
    public async Task Community_role_requires_membership()
    {
        var error = await Assert.ThrowsAsync<DomainException>(() => MembershipRules.ValidateAsync(
            new FakeParishDirectory(), Guid.NewGuid(), null, RoleCodes.Community, default));
        Assert.Equal("USER_COMMUNITY_REQUIRED", error.Code);
    }

    [Fact]
    public async Task Membership_cannot_cross_parish_boundaries()
    {
        var error = await Assert.ThrowsAsync<DomainException>(() => MembershipRules.ValidateAsync(
            new FakeParishDirectory(allow: false), Guid.NewGuid(), Guid.NewGuid(), RoleCodes.Volunteer, default));
        Assert.Equal("USER_COMMUNITY_OUTSIDE_PARISH", error.Code);
    }

    [Fact]
    public async Task Missing_responsibility_implementation_blocks_transfers()
    {
        var user = AppUser.Create("User", "user@example.com", null, Guid.NewGuid(),
            Role.Create(RoleCodes.Volunteer, "Volunteer"), DateTimeOffset.UtcNow);
        var error = await Assert.ThrowsAsync<DomainException>(() => MembershipRules.CheckTransferAsync(
            new DirectoryWithoutResponsibilityCheck(), user, user.ParishId, Guid.NewGuid(), default));
        Assert.Equal("PARISH_DIRECTORY_UNAVAILABLE", error.Code);
        Assert.Null(user.CommunityId);
    }

    [Fact]
    public async Task Missing_directory_configuration_blocks_requests_without_sending_http()
    {
        var transport = new DirectoryTransport(HttpStatusCode.OK, "{}");
        using var client = new HttpClient(transport);
        var directory = new PendingParishDirectory(client, new ConfigurationBuilder().Build());
        var error = await Assert.ThrowsAsync<DomainException>(() => directory.HasWorkAreaResponsibilitiesAsync(Guid.NewGuid()));
        Assert.Equal("PARISH_DIRECTORY_UNAVAILABLE", error.Code);
        Assert.Equal(0, transport.RequestCount);
    }

    [Theory]
    [InlineData(503, "{}")]
    [InlineData(404, "{}")]
    [InlineData(200, "{}")]
    [InlineData(200, "{\"data\":null}")]
    [InlineData(200, "{\"data\":[]}")]
    [InlineData(200, "{\"data\":{\"hasResponsibilities\":\"false\"}}")]
    public async Task Unavailable_or_invalid_responsibility_checks_fail_closed(int status, string body)
    {
        using var client = new HttpClient(new DirectoryTransport((HttpStatusCode)status, body));
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ParishDirectory:BaseUrl"] = "http://parish.test/",
            ["InternalApi:ApiKey"] = new string('k', 32)
        }).Build();
        var directory = new PendingParishDirectory(client, configuration);
        var error = await Assert.ThrowsAsync<DomainException>(() => directory.HasWorkAreaResponsibilitiesAsync(Guid.NewGuid()));
        Assert.Equal("PARISH_DIRECTORY_UNAVAILABLE", error.Code);
    }

    private sealed class DirectoryTransport(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public int RequestCount { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            Assert.True(request.Headers.Contains("X-Internal-Api-Key"));
            Assert.EndsWith("/work-area-responsibilities", request.RequestUri!.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    private sealed class DirectoryWithoutResponsibilityCheck : IParishDirectory
    {
        public Task<bool> CommunityBelongsToParishAsync(Guid communityId, Guid parishId, CancellationToken cancellationToken = default)
            => Task.FromResult(true);
        public Task<bool> ParishExistsAsync(Guid parishId, CancellationToken cancellationToken = default)
            => Task.FromResult(true);
    }
}

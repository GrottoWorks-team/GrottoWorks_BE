using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ParishCoordination.Api.Common;
using ParishCoordination.Api.Endpoints;
using ParishCoordination.Application.Communities;
using ParishCoordination.Application.Parishes;
using ParishCoordination.Domain.Entities;
using ParishCoordination.Domain.Enums;

namespace ParishCoordination.UnitTests;

public sealed class InternalDirectoryEndpointTests
{
    private const string Key = "directory-test-internal-key-32-characters";

    [Fact]
    public async Task Parish_lookup_returns_identity_directory_envelope()
    {
        var parish = Parish.Create("Parish", null, null, DateTimeOffset.UtcNow);
        var parishes = new FakeParishRepository(); parishes.Items.Add(parish);
        await using var app = CreateApp(parishes, new FakeCommunityRepository());
        var response = await InvokeAsync(app, "internalGetParish", "parishId", parish.Id);
        response.Response.StatusCode.Should().Be(200);
        using var json = JsonDocument.Parse(((MemoryStream)response.Response.Body).ToArray());
        json.RootElement.GetProperty("data").GetProperty("id").GetGuid().Should().Be(parish.Id);
    }

    [Theory]
    [InlineData(CommunityStatus.Active, "ACTIVE")]
    [InlineData(CommunityStatus.Inactive, "INACTIVE")]
    public async Task Community_lookup_returns_id_parish_and_authoritative_status(CommunityStatus status, string expectedStatus)
    {
        var parishId = Guid.NewGuid();
        var community = Community.Create(parishId, "Community", null, DateTimeOffset.UtcNow);
        community.Update(community.Name, null, status, DateTimeOffset.UtcNow);
        var communities = new FakeCommunityRepository(); communities.Items.Add(community);
        await using var app = CreateApp(new FakeParishRepository(), communities);
        var response = await InvokeAsync(app, "internalGetCommunity", "communityId", community.Id);
        response.Response.StatusCode.Should().Be(200);
        using var json = JsonDocument.Parse(((MemoryStream)response.Response.Body).ToArray());
        var data = json.RootElement.GetProperty("data");
        data.GetProperty("id").GetGuid().Should().Be(community.Id);
        data.GetProperty("parishId").GetGuid().Should().Be(parishId);
        data.GetProperty("status").GetString().Should().Be(expectedStatus);
    }

    [Theory]
    [InlineData("internalGetParish", "parishId")]
    [InlineData("internalGetCommunity", "communityId")]
    public async Task Missing_records_and_empty_ids_are_distinguished(string route, string parameter)
    {
        await using var app = CreateApp(new FakeParishRepository(), new FakeCommunityRepository());
        (await InvokeAsync(app, route, parameter, Guid.NewGuid())).Response.StatusCode.Should().Be(404);
        (await InvokeAsync(app, route, parameter, Guid.Empty)).Response.StatusCode.Should().Be(400);
    }

    [Theory]
    [InlineData("internalGetParish", "parishId", null)]
    [InlineData("internalGetParish", "parishId", "invalid-key")]
    [InlineData("internalGetCommunity", "communityId", null)]
    [InlineData("internalGetCommunity", "communityId", "invalid-key")]
    public async Task Directory_routes_require_internal_key_and_are_hidden(string route, string parameter, string? key)
    {
        await using var app = CreateApp(new FakeParishRepository(), new FakeCommunityRepository());
        var endpoint = FindEndpoint(app, route);
        endpoint.Metadata.GetMetadata<IExcludeFromDescriptionMetadata>()!.ExcludeFromDescription.Should().BeTrue();
        (await InvokeAsync(app, route, parameter, Guid.NewGuid(), key)).Response.StatusCode.Should().Be(401);
    }

    private static WebApplication CreateApp(FakeParishRepository parishes, FakeCommunityRepository communities)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { [InternalApiKeyFilter.ConfigurationKey] = Key });
        builder.Services.AddSingleton<IParishRepository>(parishes);
        builder.Services.AddSingleton<ICommunityRepository>(communities);
        var app = builder.Build();
        app.MapInternalDirectoryEndpoints();
        return app;
    }

    private static RouteEndpoint FindEndpoint(WebApplication app, string name) =>
        ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>().Single(endpoint => endpoint.Metadata.GetMetadata<EndpointNameMetadata>()?.EndpointName == name);

    private static async Task<DefaultHttpContext> InvokeAsync(WebApplication app, string route, string parameter, Guid id, string? key = Key)
    {
        var context = new DefaultHttpContext { RequestServices = app.Services };
        context.Request.Method = "GET";
        context.Request.RouteValues[parameter] = id.ToString();
        if (key is not null) context.Request.Headers[InternalApiKeyFilter.HeaderName] = key;
        context.Response.Body = new MemoryStream();
        await FindEndpoint(app, route).RequestDelegate!(context);
        return context;
    }
}

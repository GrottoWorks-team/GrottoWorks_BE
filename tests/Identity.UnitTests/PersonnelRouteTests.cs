using Identity.Api.Endpoints;
using Identity.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Identity.UnitTests;

public sealed class PersonnelRouteTests
{
    [Theory]
    [InlineData("listPersonnel", "GET", 200)]
    [InlineData("createPersonnel", "POST", 201)]
    [InlineData("updatePersonnel", "PATCH", 200)]
    [InlineData("assignPersonnelRole", "PUT", 200)]
    public async Task Personnel_routes_have_scoped_roles_and_documented_responses(string name, string method, int status)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddApplication();
        builder.Services.AddAuthorization();
        await using var app = builder.Build();
        app.MapPersonnelEndpoints();
        var endpoints = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints);
        var route = Assert.Single(endpoints, endpoint => endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName == name);
        Assert.Contains(method, route.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods);
        // RequireAuthorization(builder => ...) stores roles in the policy, not AuthorizeData.Roles.
        var policy = Assert.IsType<AuthorizationPolicy>(route.Metadata.GetMetadata<AuthorizationPolicy>());
        var roleRequirement = Assert.Single(policy.Requirements.OfType<RolesAuthorizationRequirement>());
        Assert.Equal(new[] { "COMMUNITY", "PARISH" }, roleRequirement.AllowedRoles.OrderBy(role => role, StringComparer.Ordinal));
        Assert.Contains(route.Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>(), response => response.StatusCode == status);
    }
}

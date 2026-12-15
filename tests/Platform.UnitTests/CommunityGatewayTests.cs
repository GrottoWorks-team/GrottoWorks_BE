using System.Text.Json;
using Xunit;

namespace Platform.UnitTests;

public sealed class CommunityGatewayTests
{
    [Theory]
    [InlineData("identity-personnel-route", "identity", "/api/v1/personnel/{**catch-all}")]
    [InlineData("resource-community-inventory-route", "resource", "/api/v1/community-inventory/{**catch-all}")]
    [InlineData("resource-community-inventory-adjustments-route", "resource", "/api/v1/community-inventory-adjustments/{**catch-all}")]
    [InlineData("resource-community-distributions-route", "resource", "/api/v1/community-distributions/{**catch-all}")]
    [InlineData("resource-community-returns-route", "resource", "/api/v1/community-returns/{**catch-all}")]
    public void Community_routes_require_authentication(string name, string cluster, string path)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "GrottoWorks_BE.slnx")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        using var settings = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(directory!.FullName, "ApiGateway/YarpApiGateway/appsettings.json")));
        var route = settings.RootElement.GetProperty("ReverseProxy").GetProperty("Routes").GetProperty(name);
        Assert.Equal(cluster, route.GetProperty("ClusterId").GetString());
        Assert.Equal("authenticated", route.GetProperty("AuthorizationPolicy").GetString());
        Assert.Equal(path, route.GetProperty("Match").GetProperty("Path").GetString());
    }
}

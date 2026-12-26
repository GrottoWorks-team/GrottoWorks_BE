using System.Text.Json;

namespace Resource.UnitTests.Inventory;

public sealed class StockBlockersGatewayRouteTests
{
    [Fact]
    public void Stock_blockers_reach_resource_before_the_parish_work_area_catch_all()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "GrottoWorks_BE.slnx")))
            directory = directory.Parent;
        directory.Should().NotBeNull();
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory!.FullName,
            "ApiGateway", "YarpApiGateway", "appsettings.json")));
        var routes = json.RootElement.GetProperty("ReverseProxy").GetProperty("Routes");
        var route = routes.GetProperty("resource-work-area-stock-blockers-route");
        route.GetProperty("ClusterId").GetString().Should().Be("resource");
        route.GetProperty("AuthorizationPolicy").GetString().Should().Be("authenticated");
        route.GetProperty("Order").GetInt32().Should().BeLessThan(0);
        route.GetProperty("Match").GetProperty("Path").GetString().Should()
            .Be("/api/v1/work-areas/{workAreaId}/stock-blockers");
        route.GetProperty("Match").GetProperty("Methods").EnumerateArray()
            .Select(method => method.GetString()).Should().Equal("GET");
    }
}

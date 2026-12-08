using System.Text.Json;
using FluentAssertions;

namespace TaskExecution.UnitTests.Api;

public sealed class TaskGatewayRouteTests
{
    [Fact]
    public void Support_summary_takes_priority_over_the_parish_season_route()
    {
        using var document=JsonDocument.Parse(File.ReadAllText(GetGatewaySettingsPath()));
        var route=document.RootElement.GetProperty("ReverseProxy").GetProperty("Routes").GetProperty("task-season-support-summary-route");
        route.GetProperty("ClusterId").GetString().Should().Be("task");
        route.GetProperty("Order").GetInt32().Should().Be(-1);
        route.GetProperty("AuthorizationPolicy").GetString().Should().Be("authenticated");
        route.GetProperty("Match").GetProperty("Path").GetString().Should().Be("/api/v1/seasons/{seasonId}/support-summary");
        route.GetProperty("Match").GetProperty("Methods").EnumerateArray().Select(value=>value.GetString()).Should().Equal("GET");
    }
    [Fact]
    public void Support_response_route_keeps_resource_material_receipt_route_separate()
    {
        using var document=JsonDocument.Parse(File.ReadAllText(GetGatewaySettingsPath()));
        var routes=document.RootElement.GetProperty("ReverseProxy").GetProperty("Routes");
        routes.GetProperty("task-support-responses-route").GetProperty("ClusterId").GetString().Should().Be("task");
        routes.GetProperty("resource-support-material-receipt-route").GetProperty("ClusterId").GetString().Should().Be("resource");
        routes.GetProperty("task-support-member-approve-route").GetProperty("ClusterId").GetString().Should().Be("task");
        routes.GetProperty("task-support-member-reject-route").GetProperty("ClusterId").GetString().Should().Be("task");
    }
    [Fact]
    public void Support_publication_routes_only_post_to_task_with_authentication()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(GetGatewaySettingsPath()));
        var route = document.RootElement.GetProperty("ReverseProxy").GetProperty("Routes").GetProperty("task-support-request-publish-route");
        route.GetProperty("ClusterId").GetString().Should().Be("task");
        route.GetProperty("AuthorizationPolicy").GetString().Should().Be("authenticated");
        route.GetProperty("Match").GetProperty("Path").GetString().Should().Be("/api/v1/support-requests/{requestId}/publish");
        route.GetProperty("Match").GetProperty("Methods").EnumerateArray().Select(value => value.GetString()).Should().Equal("POST");
    }
    [Fact]
    public void Task_material_update_routes_to_task_without_overriding_resource_reports()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(GetGatewaySettingsPath()));
        var route = document.RootElement.GetProperty("ReverseProxy").GetProperty("Routes").GetProperty("task-materials-route");
        route.GetProperty("ClusterId").GetString().Should().Be("task");
        route.GetProperty("Order").GetInt32().Should().Be(-1);
        route.GetProperty("Match").GetProperty("Methods").EnumerateArray().Select(item => item.GetString()).Should().Equal("PUT");
    }
    [Fact]
    public void Volunteer_matches_route_targets_task_cluster_with_high_priority()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(GetGatewaySettingsPath()));
        var route = document.RootElement.GetProperty("ReverseProxy").GetProperty("Routes").GetProperty("task-volunteer-matches-route");
        route.GetProperty("ClusterId").GetString().Should().Be("task");
        route.GetProperty("Order").GetInt32().Should().Be(-1);
        route.GetProperty("Match").GetProperty("Path").GetString().Should().Be("/api/v1/tasks/{taskId}/volunteer-matches");
    }
    [Fact]
    public void Completion_criteria_route_targets_task_cluster_with_high_priority()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(GetGatewaySettingsPath()));
        var route = document.RootElement
            .GetProperty("ReverseProxy")
            .GetProperty("Routes")
            .GetProperty("task-completion-criteria-route");

        route.GetProperty("ClusterId").GetString().Should().Be("task");
        route.GetProperty("Order").GetInt32().Should().Be(-1);
        route.GetProperty("Match").GetProperty("Path").GetString()
            .Should().Be("/api/v1/tasks/{taskId}/completion-criteria");
    }

    [Fact]
    public void Task_skills_route_targets_task_cluster_with_high_priority()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(GetGatewaySettingsPath()));
        var route = document.RootElement
            .GetProperty("ReverseProxy")
            .GetProperty("Routes")
            .GetProperty("task-skills-route");

        route.GetProperty("ClusterId").GetString().Should().Be("task");
        route.GetProperty("Order").GetInt32().Should().Be(-1);
        route.GetProperty("Match").GetProperty("Path").GetString()
            .Should().Be("/api/v1/tasks/{taskId}/skills");
    }

    [Fact]
    public void Ready_task_route_targets_task_cluster_with_high_priority()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(GetGatewaySettingsPath()));
        var route = document.RootElement
            .GetProperty("ReverseProxy")
            .GetProperty("Routes")
            .GetProperty("task-ready-route");

        route.GetProperty("ClusterId").GetString().Should().Be("task");
        route.GetProperty("Order").GetInt32().Should().Be(-1);
        route.GetProperty("Match").GetProperty("Path").GetString()
            .Should().Be("/api/v1/tasks/{taskId}/ready");
    }

    [Theory]
    [InlineData("task-start-route", "start", "POST")]
    [InlineData("task-start-eligibility-route", "start-eligibility", "GET")]
    public void Task_start_routes_target_the_authenticated_task_cluster(string routeId, string suffix, string method)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(GetGatewaySettingsPath()));
        var route = document.RootElement.GetProperty("ReverseProxy").GetProperty("Routes").GetProperty(routeId);
        route.GetProperty("ClusterId").GetString().Should().Be("task");
        route.GetProperty("AuthorizationPolicy").GetString().Should().Be("authenticated");
        route.GetProperty("Order").GetInt32().Should().Be(-1);
        var match = route.GetProperty("Match");
        match.GetProperty("Path").GetString().Should().Be($"/api/v1/tasks/{{taskId}}/{suffix}");
        match.GetProperty("Methods").EnumerateArray().Select(value => value.GetString()).Should().Equal(method);
    }

    // 04/12/2026: FE gọi các endpoint này qua gateway; thiếu route ⇒ 404 dù service đã có endpoint
    // (đã gặp thật với luồng "vật tư hỗ trợ từ khu khác").
    [Theory]
    [InlineData("task-support-request-fulfill-route", "/api/v1/support-requests/{requestId}/fulfill", "POST")]
    [InlineData("task-support-material-source-approve-route",
        "/api/v1/support-requests/{requestId}/responses/materials/{materialId}/approve-source", "POST")]
    [InlineData("task-support-material-pending-source-route", "/api/v1/support-material-offers/pending-source", "GET")]
    [InlineData("task-support-material-reconcile-route", "/api/v1/support-response-materials/{itemId}/reconcile", "POST")]
    public void Material_support_lifecycle_routes_target_task_cluster(string routeId, string path, string method)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(GetGatewaySettingsPath()));
        var route = document.RootElement.GetProperty("ReverseProxy").GetProperty("Routes").GetProperty(routeId);
        route.GetProperty("ClusterId").GetString().Should().Be("task");
        route.GetProperty("AuthorizationPolicy").GetString().Should().Be("authenticated");
        route.GetProperty("Order").GetInt32().Should().Be(-1);
        var match = route.GetProperty("Match");
        match.GetProperty("Path").GetString().Should().Be(path);
        match.GetProperty("Methods").EnumerateArray().Select(value => value.GetString()).Should().Equal(method);
    }

    [Fact]
    public void Support_transfer_read_route_targets_resource_without_shadowing_task_approval()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(GetGatewaySettingsPath()));
        var routes = document.RootElement.GetProperty("ReverseProxy").GetProperty("Routes");
        var transfer = routes.GetProperty("resource-support-material-transfer-route");
        transfer.GetProperty("ClusterId").GetString().Should().Be("resource");
        transfer.GetProperty("AuthorizationPolicy").GetString().Should().Be("authenticated");
        transfer.GetProperty("Order").GetInt32().Should().Be(-1);
        transfer.GetProperty("Match").GetProperty("Path").GetString()
            .Should().Be("/api/v1/support-response-materials/{itemId}/support-transfer");
        transfer.GetProperty("Match").GetProperty("Methods").EnumerateArray()
            .Select(value => value.GetString()).Should().Equal("GET");
        // Route duyệt số lượng vẫn phải là của TaskExecution.
        routes.GetProperty("task-support-material-approve-route").GetProperty("ClusterId").GetString().Should().Be("task");
    }

    // 08/12/2026: MO lập phiếu hoàn ứng qua gateway — thiếu route thì FE nhận 404 dù Resource đã có endpoint.
    [Fact]
    public void Task_reimbursement_route_targets_resource()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(GetGatewaySettingsPath()));
        var route = document.RootElement.GetProperty("ReverseProxy").GetProperty("Routes")
            .GetProperty("resource-task-reimbursements-route");
        route.GetProperty("ClusterId").GetString().Should().Be("resource");
        route.GetProperty("AuthorizationPolicy").GetString().Should().Be("authenticated");
        route.GetProperty("Order").GetInt32().Should().Be(-1);
        route.GetProperty("Match").GetProperty("Path").GetString().Should().Be("/api/v1/tasks/{taskId}/reimbursements");
    }

    private static string GetGatewaySettingsPath()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "GrottoWorks_BE.slnx")))
        {
            directory = directory.Parent;
        }

        directory.Should().NotBeNull("the tests run from inside the repository");
        return Path.Combine(directory!.FullName, "ApiGateway", "YarpApiGateway", "appsettings.json");
    }
}

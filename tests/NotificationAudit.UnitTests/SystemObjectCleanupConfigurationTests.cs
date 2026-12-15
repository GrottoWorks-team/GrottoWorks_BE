using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NotificationAudit.Infrastructure.SystemJobs;
using Xunit;

namespace NotificationAudit.UnitTests;

public sealed class SystemObjectCleanupConfigurationTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("false")]
    public void Cleanup_worker_is_not_registered_without_explicit_opt_in(string? enabled)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["SystemJobs:CleanupEnabled"] = enabled }).Build();
        var services = new ServiceCollection();

        services.AddSystemJobs(configuration);

        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(IHostedService) &&
            descriptor.ImplementationType == typeof(SystemObjectCleanupWorker));
    }

    [Fact]
    public void Cleanup_worker_can_be_registered_for_an_explicit_operator_review()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["SystemJobs:CleanupEnabled"] = "true" }).Build();
        var services = new ServiceCollection();

        services.AddSystemJobs(configuration);

        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(IHostedService) &&
            descriptor.ImplementationType == typeof(SystemObjectCleanupWorker));
    }
}

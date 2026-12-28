using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ParishCoordination.Application.Communities;
using ParishCoordination.Application.Parishes;
using ParishCoordination.Application.Seasons;
using ParishCoordination.Application.WorkAreas;
using ParishCoordination.Application.WorkAreaCategories;
using ParishCoordination.Infrastructure.Data;
using ParishCoordination.Infrastructure.Identity;
using ParishCoordination.Infrastructure.Repositories;
using ParishCoordination.Application.Users;
using Microsoft.Extensions.Http.Resilience;
using ParishCoordination.Infrastructure.TaskExecution;
using ParishCoordination.Infrastructure.Closeout;
using ParishCoordination.Application.Seasons.Commands.CompleteSeason;
using ParishCoordination.Application.Seasons.Commands.ArchiveSeason;
using ParishCoordination.Infrastructure.Events;
using ParishCoordination.Infrastructure.Lifecycle;
using ParishCoordination.Infrastructure.Files;

namespace ParishCoordination.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("ParishCoordinationDatabase");

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "Connection string 'ParishCoordinationDatabase' is missing.");
        }

        services.AddDbContext<ParishCoordinationDbContext>(options =>
            options.UseNpgsql(connectionString));
        services.AddSingleton(TimeProvider.System);
        var planningDispatch = configuration.GetValue("PlanningEvents:DispatchEnabled", false);
        var lifecycleEnabled = configuration.GetValue("LifecycleEvents:Enabled", false);
        if (planningDispatch || lifecycleEnabled)
            BuildingBlocks.Messaging.MassTransit.Extensions.AddMessageBroker(services, configuration,
                lifecycleEnabled ? typeof(LifecycleTaskSnapshotConsumer).Assembly : null);
        if (lifecycleEnabled)
        {
            services.AddScoped<LifecycleEventProcessor>();
            services.AddHostedService<LifecycleRecoveryWorker>();
        }
        if (planningDispatch)
        {
            services.AddScoped<ParishCoordination.Infrastructure.Events.PlanningSnapshotReconciliation>();
            services.AddHostedService<ParishCoordination.Infrastructure.Events.PlanningSnapshotReconciliationWorker>();
            services.AddHostedService<ParishCoordination.Infrastructure.Events.PlanningEventDispatcher>();
        }

        services.AddScoped<IParishRepository, ParishRepository>();
        services.AddScoped<ICommunityRepository, CommunityRepository>();
        services.AddScoped<ISeasonRepository, SeasonRepository>();
        services.AddScoped<IWorkAreaRepository, WorkAreaRepository>();
        services.AddScoped<ParishCoordination.Application.WorkAreas.Scenes.IWorkAreaSceneRepository,
            WorkAreaSceneRepository>();
        services.AddScoped<ParishCoordination.Application.DesignAssets.IDesignAssetRepository,
            DesignAssetRepository>();
        services.AddScoped<ParishCoordination.Application.SceneTemplates.ISceneTemplateRepository,
            SceneTemplateRepository>();
        services.AddScoped<INotificationAudienceQuery, NotificationAudienceQuery>();
        services.AddScoped<IWorkAreaCategoryRepository, WorkAreaCategoryRepository>();
        services.AddScoped<IParishCoordinationDataSeeder, ParishCoordinationDataSeeder>();

        var fileAddress = configuration[NotificationAuditClientOptions.BaseAddressConfigurationKey];
        var validFiles = Uri.TryCreate(fileAddress, UriKind.Absolute, out var files) &&
            (files.Scheme == Uri.UriSchemeHttp || files.Scheme == Uri.UriSchemeHttps);
        services.AddScoped<IParishMapAttachmentStore, ParishMapAttachmentStore>();
        services.AddScoped<ParishMapAttachmentRecovery>();
        if (validFiles)
            services.AddHostedService<ParishMapAttachmentWorker>();
        services.AddSingleton(new NotificationAuditClientOptions(
            validFiles ? files! : new Uri("http://unconfigured.invalid/"),
            validFiles ? configuration["InternalApi:ApiKey"] ?? string.Empty : string.Empty));
        services.AddHttpClient<IParishFileAttachmentClient, ParishFileAttachmentClient>(client =>
        {
            client.BaseAddress = validFiles ? files : new Uri("http://unconfigured.invalid/");
            client.Timeout = Timeout.InfiniteTimeSpan;
        }).AddStandardResilienceHandler(options =>
        {
            options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(10);
            options.Retry.DisableForUnsafeHttpMethods();
        });

        var identityClientOptions = IdentityClientOptions.FromConfiguration(configuration);
        services.AddSingleton(identityClientOptions);
        services.AddHttpClient<IIdentityUserLookup, IdentityUserLookupClient>(client =>
            {
                client.BaseAddress = identityClientOptions.BaseAddress;
                client.Timeout = Timeout.InfiniteTimeSpan;
            })
            .AddStandardResilienceHandler(options =>
            {
                options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(10);
            });

        var taskExecutionClientOptions = TaskExecutionClientOptions.FromConfiguration(configuration);
        services.AddSingleton(taskExecutionClientOptions);
        services.AddHttpClient<IWorkAreaTaskCountClient, WorkAreaTaskCountClient>(client =>
            {
                client.BaseAddress = taskExecutionClientOptions.BaseAddress;
                client.Timeout = Timeout.InfiniteTimeSpan;
            })
            .AddStandardResilienceHandler(options =>
            {
                var timeout = TimeSpan.FromSeconds(10);
                options.TotalRequestTimeout.Timeout = timeout;
                options.AttemptTimeout.Timeout = timeout;
                options.CircuitBreaker.SamplingDuration = timeout * 3;
            });

        // 07/12/2026: kiểm tra điều kiện chốt mùa — TaskExecution (task/support) + Resource (kho/đồ mượn/hoàn tiền).
        var resourceClientOptions = ResourceClientOptions.FromConfiguration(configuration);
        services.AddSingleton(resourceClientOptions);
        services.AddHttpClient(SeasonCloseoutClient.TaskClientName, client =>
            {
                client.BaseAddress = taskExecutionClientOptions.BaseAddress;
                client.Timeout = Timeout.InfiniteTimeSpan;
            })
            .AddStandardResilienceHandler(options =>
            {
                var timeout = TimeSpan.FromSeconds(10);
                options.TotalRequestTimeout.Timeout = timeout;
                options.AttemptTimeout.Timeout = timeout;
                options.CircuitBreaker.SamplingDuration = timeout * 3;
            });
        services.AddHttpClient(SeasonCloseoutClient.ResourceClientName, client =>
            {
                client.BaseAddress = resourceClientOptions.BaseAddress;
                client.Timeout = Timeout.InfiniteTimeSpan;
            })
            .AddStandardResilienceHandler(options =>
            {
                var timeout = TimeSpan.FromSeconds(10);
                options.TotalRequestTimeout.Timeout = timeout;
                options.AttemptTimeout.Timeout = timeout;
                options.CircuitBreaker.SamplingDuration = timeout * 3;
            });
        services.AddScoped<ISeasonCloseoutClient, SeasonCloseoutClient>();

        // 07/12/2026: điều kiện chốt mùa "đã công bố quyết toán" — Reporting (bản đã công bố).
        var reportingClientOptions = ReportingClientOptions.FromConfiguration(configuration);
        services.AddSingleton(reportingClientOptions);
        services.AddHttpClient(SeasonCloseoutClient.ReportingClientName, client =>
            {
                client.BaseAddress = reportingClientOptions.BaseAddress;
                client.Timeout = Timeout.InfiniteTimeSpan;
            })
            .AddStandardResilienceHandler(options =>
            {
                var timeout = TimeSpan.FromSeconds(10);
                options.TotalRequestTimeout.Timeout = timeout;
                options.AttemptTimeout.Timeout = timeout;
                options.CircuitBreaker.SamplingDuration = timeout * 3;
            });

        var readinessAddress = configuration["ReadinessClient:BaseAddress"];
        var readinessConfigured = Uri.TryCreate(readinessAddress, UriKind.Absolute, out var readinessUri) &&
            (readinessUri.Scheme == Uri.UriSchemeHttp || readinessUri.Scheme == Uri.UriSchemeHttps);
        var archiveTargets = new[]
        {
            (SeasonArchiveLockClient.TaskClientName, taskExecutionClientOptions.BaseAddress),
            (SeasonArchiveLockClient.ResourceClientName, resourceClientOptions.BaseAddress),
            (SeasonArchiveLockClient.ReadinessClientName, readinessConfigured ? readinessUri! : new Uri("http://unconfigured.invalid/")),
            (SeasonArchiveLockClient.ReportingClientName, reportingClientOptions.BaseAddress)
        };
        foreach (var (clientName, address) in archiveTargets)
        {
            services.AddHttpClient(clientName, client =>
            {
                client.BaseAddress = address;
                client.Timeout = TimeSpan.FromSeconds(10);
            });
        }
        services.AddScoped<ISeasonArchiveLockClient, SeasonArchiveLockClient>();

        return services;
    }
}

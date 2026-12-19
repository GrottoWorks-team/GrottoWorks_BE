using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NotificationAudit.Infrastructure.Data;
using NotificationAudit.Application.Files;
using NotificationAudit.Infrastructure.Files;
using NotificationAudit.Application.Notifications;
using NotificationAudit.Infrastructure.Notifications;
using NotificationAudit.Application.Audit;
using NotificationAudit.Infrastructure.Audit;
using BuildingBlocks.Messaging.MassTransit;
using NotificationAudit.Application.Events;
using NotificationAudit.Infrastructure.Events;

namespace NotificationAudit.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("NotificationAuditDatabase");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("Connection string 'NotificationAuditDatabase' is missing.");
        }

        services.AddDbContext<NotificationAuditDbContext>(options => options.UseNpgsql(connectionString));
        services.Configure<ObjectStorageOptions>(configuration.GetSection(ObjectStorageOptions.SectionName));
        services.Configure<FileUploadOptions>(configuration.GetSection(FileUploadOptions.SectionName));
        services.AddScoped<IFileObjectRepository, FileObjectRepository>();
        services.TryAddSingleton<ObjectStorageClients>();
        services.AddScoped<IFileObjectStorage, S3FileObjectStorage>();
        services.AddHostedService<ObjectStorageInitializer>();
        services.AddScoped<INotificationRepository, NotificationRepository>();
        services.AddScoped<INotificationPreferenceRepository, NotificationPreferenceRepository>();
        services.AddScoped<INotificationRuleRepository, NotificationRuleRepository>();
        services.AddScoped<INotificationRuleSeeder, NotificationRuleSeeder>();
        services.AddScoped<IActivityLogRepository, ActivityLogRepository>();
        services.AddScoped<INotificationEventStore, NotificationEventStore>();
        // P2-6: push to the phone (Expo push service) instead of polling every minute.
        services.AddScoped<IDeviceTokenStore, DeviceTokenStore>();
        services.AddScoped<NotificationAudit.Application.Notifications.PushDispatcher>();
        var pushEndpoint = configuration["Push:Endpoint"] ?? "https://exp.host/--/api/v2/push/send";
        var pushEnabled = configuration.GetValue("Push:Enabled", false) && Uri.TryCreate(pushEndpoint, UriKind.Absolute, out _);
        if (pushEnabled)
        {
            // Push là best effort: KHÔNG bọc `AddStandardResilienceHandler` vì handler đó bắt buộc
            // `Retry.MaxRetryAttempts >= 1` (đặt 0 sẽ làm `ValidateOnStart` ném OptionsValidationException
            // và service không khởi động được — phát hiện 02/12/2026 khi bật `Push:Enabled=true`).
            // Không retry cũng đúng ý đồ: tránh gửi trùng thông báo; lỗi mạng thì hộp thư in-app vẫn có.
            services.AddHttpClient<IPushSender, ExpoPushSender>(client =>
            {
                client.BaseAddress = new Uri(pushEndpoint);
                client.Timeout = TimeSpan.FromSeconds(10);
            });
        }
        else
        {
            services.AddSingleton<IPushSender, DisabledPushSender>();
        }

        services.AddScoped<IUnresolvedNotificationEventStore, UnresolvedNotificationEventStore>();
        services.AddOptions<NotificationContextReplayOptions>()
            .Bind(configuration.GetSection(NotificationContextReplayOptions.SectionName))
            .Validate(value => value.PollSeconds is >= 5 and <= 300 && value.BatchSize is >= 1 and <= 1000,
                "Notification replay requires a poll interval of 5-300 seconds and batch size of 1-1000.")
            .ValidateOnStart();
        if (configuration.GetValue("NotificationContextReplay:Enabled", true))
            services.AddHostedService<NotificationContextReplayWorker>();
        if (configuration.GetValue("NotificationEvents:Enabled", false))
        {
            services.AddMessageBroker(configuration, typeof(TaskIntegrationEventConsumer).Assembly);
        }
        services.AddNotificationCompletion(configuration);
        SystemJobs.SystemJobRegistration.AddSystemJobs(services, configuration);
        return services;
    }
}

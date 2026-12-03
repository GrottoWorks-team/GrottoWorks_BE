using Microsoft.Extensions.DependencyInjection;
using NotificationAudit.Application.Files;
using NotificationAudit.Application.Notifications;
using NotificationAudit.Application.Audit;
using NotificationAudit.Application.Events;

namespace NotificationAudit.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<CreateUploadRequestHandler>();
        services.AddScoped<CompleteUploadHandler>();
        services.AddScoped<ProxyUploadPendingHandler>();
        services.AddScoped<GetFileDownloadHandler>();
        services.AddScoped<GetFileContentHandler>();
        services.AddScoped<DeleteUnattachedFileHandler>();
        services.AddScoped<GetInternalFileHandler>();
        services.AddScoped<FileAttachmentHandler>();
        services.AddScoped<ListNotificationsHandler>();
        services.AddScoped<MarkNotificationReadHandler>();
        services.AddScoped<MarkAllNotificationsReadHandler>();
        services.AddScoped<GetNotificationPreferenceHandler>();
        services.AddScoped<UpdateNotificationPreferenceHandler>();
        services.AddScoped<UpdateNotificationRuleHandler>();
        services.AddScoped<ListActivityLogsHandler>();
        services.AddScoped<GetActivityLogHandler>();
        services.AddScoped<GetResourceHistoryHandler>();
        services.AddScoped<IntegrationEventIngestionHandler>();
        services.AddScoped<ReplayNotificationContextHandler>();
        // P2-6: đăng ký/huỷ token push của điện thoại.
        services.AddScoped<RegisterDeviceCommandHandler>();
        services.AddScoped<RevokeDeviceCommandHandler>();
        return services;
    }
}

using BuildingBlocks.Web;
using BuildingBlocks.Web.Exceptions;
using Microsoft.AspNetCore.Mvc;
using NotificationAudit.Application.Files;
using NotificationAudit.Contracts.Files;
using NotificationAudit.Api.Common;
using NotificationAudit.Application.Notifications;
using NotificationAudit.Contracts.Notifications;
using BuildingBlocks.Security;
using NotificationAudit.Application.Audit;
using NotificationAudit.Contracts.Audit;

namespace NotificationAudit.Api.Endpoints;

/// <summary>P2-6 <c>registerNotificationDevice</c>: the phone's push token and its platform.</summary>
public sealed class RegisterDeviceRequest
{
    [System.ComponentModel.DataAnnotations.Required(ErrorMessage = "token is required.")]
    [System.ComponentModel.DataAnnotations.StringLength(400, MinimumLength = 1)]
    public string? Token { get; init; }

    [System.ComponentModel.DataAnnotations.Required(ErrorMessage = "platform is required.")]
    [System.ComponentModel.DataAnnotations.StringLength(20)]
    public string? Platform { get; init; }
}


public static class NotificationAuditEndpoints
{
    public static void MapNotificationAuditEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/files/upload-requests", CreateUploadRequestAsync)
            .WithName("createUploadRequest")
            .WithTags("Files")
            .RequireAuthorization()
            .Produces<ApiResponse<UploadRequestDto>>(StatusCodes.Status201Created)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)
            .Produces<ProblemDetails>(StatusCodes.Status503ServiceUnavailable);

        app.MapPost("/api/v1/files/{fileId:guid}/complete", CompleteUploadAsync)
            .WithName("completeUpload")
            .WithTags("Files")
            .RequireAuthorization()
            .Produces<ApiResponse<FileReferenceDto>>()
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status409Conflict)
            .Produces<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)
            .Produces<ProblemDetails>(StatusCodes.Status503ServiceUnavailable);

        app.MapGet("/api/v1/files/{fileId:guid}/download-url", GetDownloadUrlAsync)
            .WithName("getDownloadUrl")
            .WithTags("Files")
            .RequireAuthorization()
            .Produces<ApiResponse<FileDownloadDto>>()
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status409Conflict)
            .Produces<ProblemDetails>(StatusCodes.Status503ServiceUnavailable);

        // 03/12/2026: stream file qua gateway (trình dựng web / app TNV tải model .glb không cần CORS bucket).
        app.MapGet("/api/v1/files/{fileId:guid}/content", GetContentAsync)
            .WithName("getFileContent")
            .WithTags("Files")
            .RequireAuthorization()
            .Produces(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status409Conflict)
            .Produces<ProblemDetails>(StatusCodes.Status503ServiceUnavailable);

        app.MapDelete("/api/v1/files/{fileId:guid}", DeleteFileAsync)
            .WithName("deleteUnattachedFile")
            .WithTags("Files")
            .RequireAuthorization()
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status409Conflict)
            .Produces<ProblemDetails>(StatusCodes.Status503ServiceUnavailable);

        app.MapGet("/internal/files/{fileId:guid}", GetInternalFileAsync)
            .WithName("getInternalFile")
            .ExcludeFromDescription()
            .AddEndpointFilter<InternalApiKeyFilter>()
            .Produces<ApiResponse<InternalFileDto>>()
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound);

        app.MapGet("/api/v1/notifications", ListNotificationsAsync)
            .WithName("listNotifications").WithTags("Notifications").RequireAuthorization()
            .Produces<PagedResponse<NotificationDto>>().Produces<ProblemDetails>(400).Produces<ProblemDetails>(401);
        app.MapPost("/api/v1/notifications/{notificationId:guid}/read", MarkNotificationReadAsync)
            .WithName("markNotificationRead").WithTags("Notifications").RequireAuthorization()
            .Produces(204).Produces<ProblemDetails>(401).Produces<ProblemDetails>(404);
        app.MapPost("/api/v1/notifications/read-all", MarkAllNotificationsReadAsync)
            .WithName("markAllNotificationsRead").WithTags("Notifications").RequireAuthorization()
            .Produces(204).Produces<ProblemDetails>(401);

        // P2-6 (02/12/2026): đăng ký/huỷ token push của điện thoại để nhận thông báo ngay thay vì poll 60s.
        app.MapPost("/api/v1/notifications/devices", RegisterDeviceAsync)
            .WithName("registerNotificationDevice").WithTags("Notifications").RequireAuthorization()
            .Accepts<RegisterDeviceRequest>("application/json")
            .Produces(204).Produces<ProblemDetails>(400).Produces<ProblemDetails>(401).Produces<ProblemDetails>(422);
        app.MapDelete("/api/v1/notifications/devices/{token}", RevokeDeviceAsync)
            .WithName("revokeNotificationDevice").WithTags("Notifications").RequireAuthorization()
            .Produces(204).Produces<ProblemDetails>(401);

        app.MapGet("/api/v1/users/me/notification-preferences", GetNotificationPreferencesAsync)
            .WithName("getNotificationPreferences").WithTags("Notifications").RequireAuthorization()
            .Produces<ApiResponse<NotificationPreferenceDto>>().Produces<ProblemDetails>(401);
        app.MapPut("/api/v1/users/me/notification-preferences", UpdateNotificationPreferencesAsync)
            .WithName("replaceNotificationPreferences").WithTags("Notifications").RequireAuthorization()
            .Produces<ApiResponse<NotificationPreferenceDto>>().Produces<ProblemDetails>(400).Produces<ProblemDetails>(401).Produces<ProblemDetails>(422);

        app.MapPatch("/api/v1/notification-rules/{ruleId:guid}", UpdateNotificationRuleAsync)
            .WithName("updateNotificationRule").WithTags("Notifications")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Admin))
            .Produces<ApiResponse<NotificationRuleDto>>().Produces<ProblemDetails>(400).Produces<ProblemDetails>(401)
            .Produces<ProblemDetails>(403).Produces<ProblemDetails>(404).Produces<ProblemDetails>(412).Produces<ProblemDetails>(422);

        app.MapGet("/api/v1/activity-logs", ListActivityLogsAsync)
            .WithName("listActivityLogs").WithTags("Audit")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Admin))
            .Produces<PagedResponse<ActivityLogDto>>().Produces<ProblemDetails>(400).Produces<ProblemDetails>(401).Produces<ProblemDetails>(403);
        app.MapGet("/api/v1/activity-logs/{logId:guid}", GetActivityLogAsync)
            .WithName("getActivityLog").WithTags("Audit")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Admin))
            .Produces<ApiResponse<ActivityLogDto>>().Produces<ProblemDetails>(401).Produces<ProblemDetails>(403).Produces<ProblemDetails>(404);
        app.MapGet("/api/v1/resource-history/{resourceType}/{resourceId:guid}", GetResourceHistoryAsync)
            .WithName("getResourceHistory").WithTags("Audit")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Admin))
            .Produces<ApiResponse<IReadOnlyList<StateChangeDto>>>().Produces<ProblemDetails>(400).Produces<ProblemDetails>(401).Produces<ProblemDetails>(403);
    }

    private static async Task<IResult> ListActivityLogsAsync(
        Guid? actorUserId,
        Guid? parishId,
        Guid? seasonId,
        string? action,
        string? entityType,
        Guid? entityId,
        DateTimeOffset? from,
        DateTimeOffset? to,
        int? page,
        int? size,
        HttpContext httpContext,
        ListActivityLogsHandler handler,
        CancellationToken cancellationToken)
    {
        var pageNumber = Math.Max(page ?? 1, 1);
        var pageSize = Math.Clamp(size ?? 20, 1, 100);
        var filter = new ActivityLogFilter(
            actorUserId, parishId, seasonId, action?.Trim(), entityType?.Trim(), entityId,
            from, to, pageNumber, pageSize);
        var result = await handler.HandleAsync(filter, cancellationToken);
        return Results.Ok(ApiResults.Page(result.Items, result.Total, pageNumber, pageSize, httpContext));
    }

    private static async Task<IResult> GetActivityLogAsync(
        Guid logId,
        HttpContext httpContext,
        GetActivityLogHandler handler,
        CancellationToken cancellationToken) =>
        Results.Ok(ApiResults.Ok(await handler.HandleAsync(logId, cancellationToken), httpContext));

    private static async Task<IResult> GetResourceHistoryAsync(
        string resourceType,
        Guid resourceId,
        DateTimeOffset? from,
        DateTimeOffset? to,
        HttpContext httpContext,
        GetResourceHistoryHandler handler,
        CancellationToken cancellationToken) =>
        Results.Ok(ApiResults.Ok(await handler.HandleAsync(resourceType, resourceId, from, to, cancellationToken), httpContext));

    private static async Task<IResult> CreateUploadRequestAsync(
        CreateUploadRequest request,
        HttpContext httpContext,
        CreateUploadRequestHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(request, cancellationToken);
        return Results.Created($"/api/v1/files/{result.FileId}", ApiResults.Ok(result, httpContext));
    }

    private static async Task<IResult> CompleteUploadAsync(
        Guid fileId,
        CompleteUploadRequest request,
        HttpContext httpContext,
        CompleteUploadHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(fileId, request, cancellationToken);
        return Results.Ok(ApiResults.Ok(result, httpContext));
    }

    private static async Task<IResult> GetDownloadUrlAsync(
        Guid fileId,
        HttpContext httpContext,
        GetFileDownloadHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(fileId, cancellationToken);
        return Results.Ok(ApiResults.Ok(result, httpContext));
    }

    /// <summary>03/12/2026: trả nội dung file (stream) — dùng cho model `.glb`/thumbnail của catalog mẫu 3D.</summary>
    private static async Task<IResult> GetContentAsync(
        Guid fileId,
        GetFileContentHandler handler,
        CancellationToken cancellationToken)
    {
        var (content, fileName) = await handler.HandleAsync(fileId, cancellationToken);
        return Results.Stream(
            content.Content,
            content.ContentType ?? "application/octet-stream",
            fileDownloadName: fileName,
            enableRangeProcessing: true);
    }

    private static async Task<IResult> DeleteFileAsync(
        Guid fileId,
        DeleteUnattachedFileHandler handler,
        CancellationToken cancellationToken)
    {
        await handler.HandleAsync(fileId, cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> GetInternalFileAsync(
        Guid fileId,
        HttpContext httpContext,
        GetInternalFileHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(fileId, cancellationToken);
        return Results.Ok(ApiResults.Ok(result, httpContext));
    }

    private static async Task<IResult> ListNotificationsAsync(
        bool? isRead,
        string? eventType,
        int? page,
        int? size,
        HttpContext httpContext,
        ListNotificationsHandler handler,
        CancellationToken cancellationToken)
    {
        var pageNumber = Math.Max(page ?? 1, 1);
        var pageSize = Math.Clamp(size ?? 20, 1, 100);
        var result = await handler.HandleAsync(isRead, eventType, pageNumber, pageSize, cancellationToken);
        return Results.Ok(ApiResults.Page(result.Items, result.Total, pageNumber, pageSize, httpContext));
    }

    private static async Task<IResult> MarkNotificationReadAsync(
        Guid notificationId,
        MarkNotificationReadHandler handler,
        CancellationToken cancellationToken)
    {
        await handler.HandleAsync(notificationId, cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> RegisterDeviceAsync(
        RegisterDeviceRequest request,
        NotificationAudit.Application.Notifications.RegisterDeviceCommandHandler handler,
        CancellationToken cancellationToken)
    {
        await handler.HandleAsync(
            new NotificationAudit.Application.Notifications.RegisterDeviceCommand(request.Token ?? string.Empty, request.Platform ?? string.Empty),
            cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> RevokeDeviceAsync(
        string token,
        NotificationAudit.Application.Notifications.RevokeDeviceCommandHandler handler,
        CancellationToken cancellationToken)
    {
        await handler.HandleAsync(token, cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> MarkAllNotificationsReadAsync(
        MarkAllNotificationsReadHandler handler,
        CancellationToken cancellationToken)
    {
        await handler.HandleAsync(cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> GetNotificationPreferencesAsync(
        HttpContext httpContext,
        GetNotificationPreferenceHandler handler,
        CancellationToken cancellationToken) =>
        Results.Ok(ApiResults.Ok(await handler.HandleAsync(cancellationToken), httpContext));

    private static async Task<IResult> UpdateNotificationPreferencesAsync(
        UpdateNotificationPreferenceRequest request,
        HttpContext httpContext,
        UpdateNotificationPreferenceHandler handler,
        CancellationToken cancellationToken) =>
        Results.Ok(ApiResults.Ok(await handler.HandleAsync(request, cancellationToken), httpContext));

    private static async Task<IResult> UpdateNotificationRuleAsync(
        Guid ruleId,
        UpdateNotificationRuleRequest request,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        HttpContext httpContext,
        UpdateNotificationRuleHandler handler,
        CancellationToken cancellationToken)
    {
        if (!TryParseVersion(ifMatch, out var expectedVersion))
        {
            return Results.Problem(
                statusCode: 400,
                title: "Invalid If-Match header",
                detail: "If-Match must contain a positive integer version.",
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = "INVALID_IF_MATCH",
                    ["correlationId"] = BuildingBlocks.Web.CorrelationIdMiddlewareExtensions.GetCorrelationId(httpContext),
                    ["traceId"] = httpContext.TraceIdentifier
                });
        }

        var result = await handler.HandleAsync(ruleId, request.InAppEnabled!.Value, expectedVersion, cancellationToken);
        httpContext.Response.Headers.ETag = $"\"{result.Version}\"";
        return Results.Ok(ApiResults.Ok(result, httpContext));
    }

    private static bool TryParseVersion(string? value, out int? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(value)) return true;
        var normalized = value.Trim().Trim('"');
        if (!int.TryParse(normalized, out var parsed) || parsed <= 0) return false;
        version = parsed;
        return true;
    }
}

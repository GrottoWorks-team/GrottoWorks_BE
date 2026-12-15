using BuildingBlocks.Security;
using BuildingBlocks.Web;
using Microsoft.AspNetCore.Mvc;
using ParishCoordination.Api.Common;
using ParishCoordination.Api.Requests;
using ParishCoordination.Application.WorkAreas.Scenes;

namespace ParishCoordination.Api.Endpoints;

/// <summary>
/// 02/12/2026 (3D phase B): API lưu/đọc bản thiết kế 3D của khu vực công tác.
///
/// • `GET  .../design-scene`          → scene hiện tại (204 nếu chưa từng lưu)
/// • `PUT  .../design-scene`          → lưu (If-Match = revision, 409 khi lệch)
/// • `GET  .../design-scene/versions` → lịch sử phiên bản
/// • `GET  /api/v1/scene-versions/{id}` → một ảnh chụp bất biến
///
/// Đọc: mọi vai trò đã đăng nhập trong **cùng giáo xứ** (trưởng khu duyệt, TNV xem lớp của mình ở app).
/// Ghi: ADMIN, ban hành giáo, và trưởng khu của chính khu vực đó (kiểm trong handler).
/// </summary>
public static class DesignSceneEndpoints
{
    public static void MapDesignSceneEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/work-areas/{workAreaId:guid}/design-scene", GetSceneAsync)
            .WithName("getWorkAreaDesignScene")
            .WithTags("Design scenes")
            .WithDescription("Returns the saved 3D design scene of a work area, or 204 when it has never been saved.")
            .RequireAuthorization()
            .Produces<ApiResponse<WorkAreaSceneDto>>()
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);

        app.MapPut("/api/v1/work-areas/{workAreaId:guid}/design-scene", SaveSceneAsync)
            .WithName("saveWorkAreaDesignScene")
            .WithTags("Design scenes")
            .WithDescription("Saves the 3D design scene. Send If-Match with the current revision to avoid overwriting another edit (409 SCENE_REVISION_CONFLICT).")
            .RequireAuthorization(policy => policy.RequireRole(
                GrottoWorksRoles.Admin, GrottoWorksRoles.Parish, GrottoWorksRoles.Community, GrottoWorksRoles.Leader))
            .Accepts<SaveSceneRequest>("application/json")
            .Produces<ApiResponse<WorkAreaSceneDto>>()
            .ProducesProblem(400).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404)
            .ProducesProblem(409).ProducesProblem(413).ProducesProblem(422);

        app.MapGet("/api/v1/work-areas/{workAreaId:guid}/design-scene/versions", ListVersionsAsync)
            .WithName("listWorkAreaDesignSceneVersions")
            .WithTags("Design scenes")
            .WithDescription("Returns the immutable scene snapshots of a work area, newest first.")
            .RequireAuthorization()
            .Produces<ApiResponse<IReadOnlyList<SceneVersionSummaryDto>>>()
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);

        app.MapGet("/api/v1/scene-versions/{versionId:guid}", GetVersionAsync)
            .WithName("getDesignSceneVersion")
            .WithTags("Design scenes")
            .WithDescription("Returns one immutable scene snapshot with its full document.")
            .RequireAuthorization()
            .Produces<ApiResponse<SceneVersionDto>>()
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);
    }

    private static async Task<IResult> GetSceneAsync(
        Guid workAreaId,
        HttpContext httpContext,
        GetWorkAreaSceneQueryHandler handler,
        CancellationToken cancellationToken)
    {
        var scene = await handler.HandleAsync(workAreaId, cancellationToken);
        if (scene is null)
        {
            return Results.NoContent();
        }

        SetETag(httpContext, scene.Revision);
        return Results.Ok(ApiResults.Ok(scene, httpContext));
    }

    private static async Task<IResult> SaveSceneAsync(
        Guid workAreaId,
        SaveSceneRequest request,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        HttpContext httpContext,
        SaveWorkAreaSceneCommandHandler handler,
        CancellationToken cancellationToken)
    {
        if (!TryParseExpectedVersion(ifMatch, out var expectedRevision))
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status400BadRequest,
                "Invalid If-Match header",
                "If-Match must contain a positive integer revision.",
                "INVALID_IF_MATCH");
        }

        var document = request.Scene!;
        var result = await handler.HandleAsync(
            new SaveWorkAreaSceneCommand(workAreaId, document.SchemaVersion, document, request.Note, expectedRevision),
            cancellationToken);

        return result.Outcome switch
        {
            SaveSceneOutcome.Success => Success(httpContext, result),
            SaveSceneOutcome.WorkAreaNotFound => CreateProblem(
                httpContext,
                StatusCodes.Status404NotFound,
                "Work area not found",
                "The work area does not exist.",
                "WORK_AREA_NOT_FOUND"),
            SaveSceneOutcome.SeasonArchived => CreateProblem(
                httpContext,
                StatusCodes.Status409Conflict,
                "Season archived",
                "The design of an archived season can no longer be changed.",
                "SEASON_INVALID_STATE"),
            _ => RevisionConflict(httpContext, result)
        };
    }

    private static async Task<IResult> ListVersionsAsync(
        Guid workAreaId,
        HttpContext httpContext,
        ListSceneVersionsQueryHandler handler,
        CancellationToken cancellationToken)
    {
        var versions = await handler.HandleAsync(workAreaId, cancellationToken);
        return Results.Ok(ApiResults.Ok(versions, httpContext));
    }

    private static async Task<IResult> GetVersionAsync(
        Guid versionId,
        HttpContext httpContext,
        GetSceneVersionQueryHandler handler,
        CancellationToken cancellationToken)
    {
        var version = await handler.HandleAsync(versionId, cancellationToken);
        return Results.Ok(ApiResults.Ok(version, httpContext));
    }

    private static IResult Success(HttpContext httpContext, SaveWorkAreaSceneResult result)
    {
        SetETag(httpContext, result.Scene!.Revision);
        httpContext.Response.Headers["X-Scene-Version-Created"] = result.VersionCreated ? "true" : "false";
        return Results.Ok(ApiResults.Ok(result.Scene, httpContext));
    }

    private static IResult RevisionConflict(HttpContext httpContext, SaveWorkAreaSceneResult result) =>
        Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: "Scene revision conflict",
            detail: "Another user saved this scene in the meantime. Reload before saving again.",
            extensions: new Dictionary<string, object?>
            {
                ["code"] = "SCENE_REVISION_CONFLICT",
                ["currentRevision"] = result.CurrentRevision,
                ["updatedBy"] = result.UpdatedByUserId,
                ["updatedAt"] = result.UpdatedAt,
                ["correlationId"] = CorrelationIdMiddlewareExtensions.GetCorrelationId(httpContext),
                ["traceId"] = httpContext.TraceIdentifier
            });

    private static bool TryParseExpectedVersion(string? ifMatch, out int? expectedRevision)
    {
        expectedRevision = null;
        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return true;
        }

        var value = ifMatch.Trim();
        if (value.StartsWith('"') && value.EndsWith('"') && value.Length > 2)
        {
            value = value[1..^1];
        }

        if (!int.TryParse(value, out var revision) || revision <= 0)
        {
            return false;
        }

        expectedRevision = revision;
        return true;
    }

    private static void SetETag(HttpContext httpContext, int revision) =>
        httpContext.Response.Headers.ETag = $"\"{revision}\"";

    private static IResult CreateProblem(
        HttpContext httpContext,
        int statusCode,
        string title,
        string detail,
        string code) =>
        Results.Problem(
            statusCode: statusCode,
            title: title,
            detail: detail,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = code,
                ["correlationId"] = CorrelationIdMiddlewareExtensions.GetCorrelationId(httpContext),
                ["traceId"] = httpContext.TraceIdentifier
            });
}

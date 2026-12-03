using System.ComponentModel.DataAnnotations;
using BuildingBlocks.Security;
using BuildingBlocks.Web;
using Microsoft.AspNetCore.Mvc;
using ParishCoordination.Api.Common;
using ParishCoordination.Application.SceneTemplates;
using ParishCoordination.Application.WorkAreas.Scenes;
using ParishCoordination.Domain.Entities;

namespace ParishCoordination.Api.Endpoints;

/// <summary>
/// 03/12/2026: **template công trình dùng chung** — trưởng khu dựng xong một khu vực rồi chia sẻ scene
/// nhiều lớp lên hệ thống để khu vực khác áp dụng lại (khác với catalog `design-assets` là từng model lẻ).
///
/// • `GET  /api/v1/scene-templates?status=&mine=` → danh sách (mặc định PUBLISHED toàn hệ thống)
/// • `GET  /api/v1/scene-templates/{id}`          → một template kèm tài liệu scene để áp dụng
/// • `POST /api/v1/scene-templates`               → chia sẻ (LEADER/PARISH/ADMIN), `publish=false` = lưu nháp
/// • `PATCH /api/v1/scene-templates/{id}`         → đổi tên/mô tả (tác giả hoặc ADMIN)
/// • `POST /api/v1/scene-templates/{id}/publish|deprecate` → đổi trạng thái dùng chung
///
/// Đọc: mọi vai trò đã đăng nhập. Ghi: LEADER / PARISH / ADMIN — tác giả hoặc ADMIN đổi trạng thái.
/// </summary>
public static class SceneTemplateEndpoints
{
    public static void MapSceneTemplateEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/scene-templates", ListAsync)
            .WithName("listSceneTemplates")
            .WithTags("Scene templates")
            .WithDescription("Lists shared construction templates. Regular users see PUBLISHED templates; add mine=true to include their own drafts.")
            .RequireAuthorization()
            .Produces<ApiResponse<IReadOnlyList<SceneTemplateSummaryDto>>>()
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);

        app.MapGet("/api/v1/scene-templates/{templateId:guid}", GetAsync)
            .WithName("getSceneTemplate")
            .WithTags("Scene templates")
            .WithDescription("Returns one shared construction template with its full scene document.")
            .RequireAuthorization()
            .Produces<ApiResponse<SceneTemplateDto>>()
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);

        app.MapPost("/api/v1/scene-templates", CreateAsync)
            .WithName("createSceneTemplate")
            .WithTags("Scene templates")
            .WithDescription("Shares the current scene as a reusable construction template (publish=false keeps it as a private draft).")
            .RequireAuthorization(policy => policy.RequireRole(
                GrottoWorksRoles.Admin, GrottoWorksRoles.Parish, GrottoWorksRoles.Leader))
            .Accepts<CreateSceneTemplateRequest>("application/json")
            .Produces<ApiResponse<SceneTemplateSummaryDto>>(StatusCodes.Status201Created)
            .ProducesProblem(400).ProducesProblem(401).ProducesProblem(403)
            .ProducesProblem(409).ProducesProblem(422);

        app.MapPatch("/api/v1/scene-templates/{templateId:guid}", RenameAsync)
            .WithName("renameSceneTemplate")
            .WithTags("Scene templates")
            .WithDescription("Renames a shared template. The scene content itself is immutable — share a new template instead.")
            .RequireAuthorization(policy => policy.RequireRole(
                GrottoWorksRoles.Admin, GrottoWorksRoles.Parish, GrottoWorksRoles.Leader))
            .Accepts<RenameSceneTemplateRequest>("application/json")
            .Produces<ApiResponse<SceneTemplateSummaryDto>>()
            .ProducesProblem(400).ProducesProblem(401).ProducesProblem(403)
            .ProducesProblem(404).ProducesProblem(422);

        app.MapPost("/api/v1/scene-templates/{templateId:guid}/publish", PublishAsync)
            .WithName("publishSceneTemplate")
            .WithTags("Scene templates")
            .WithDescription("Publishes a template so every parish can reuse it.")
            .RequireAuthorization(policy => policy.RequireRole(
                GrottoWorksRoles.Admin, GrottoWorksRoles.Parish, GrottoWorksRoles.Leader))
            .Produces<ApiResponse<SceneTemplateSummaryDto>>()
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);

        app.MapPost("/api/v1/scene-templates/{templateId:guid}/deprecate", DeprecateAsync)
            .WithName("deprecateSceneTemplate")
            .WithTags("Scene templates")
            .WithDescription("Stops offering a template for new designs. Areas that already applied it keep their copy.")
            .RequireAuthorization(policy => policy.RequireRole(
                GrottoWorksRoles.Admin, GrottoWorksRoles.Parish, GrottoWorksRoles.Leader))
            .Produces<ApiResponse<SceneTemplateSummaryDto>>()
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);
    }

    private static async Task<IResult> ListAsync(
        string? status,
        bool? mine,
        HttpContext httpContext,
        ListSceneTemplatesQueryHandler handler,
        CancellationToken cancellationToken)
    {
        var items = await handler.HandleAsync(status, mine ?? false, cancellationToken);
        return Results.Ok(ApiResults.Ok(items, httpContext));
    }

    private static async Task<IResult> GetAsync(
        Guid templateId,
        HttpContext httpContext,
        GetSceneTemplateQueryHandler handler,
        CancellationToken cancellationToken)
    {
        var template = await handler.HandleAsync(templateId, cancellationToken);
        return Results.Ok(ApiResults.Ok(template, httpContext));
    }

    private static async Task<IResult> CreateAsync(
        CreateSceneTemplateRequest request,
        HttpContext httpContext,
        CreateSceneTemplateCommandHandler handler,
        CancellationToken cancellationToken)
    {
        var template = await handler.HandleAsync(
            new CreateSceneTemplateCommand(
                request.Name,
                request.Description,
                request.Scene!,
                request.SourceWorkAreaId,
                request.Publish),
            cancellationToken);

        return Results.Created(
            $"/api/v1/scene-templates/{template.Id}",
            ApiResults.Ok(template, httpContext));
    }

    private static async Task<IResult> RenameAsync(
        Guid templateId,
        RenameSceneTemplateRequest request,
        HttpContext httpContext,
        RenameSceneTemplateCommandHandler handler,
        CancellationToken cancellationToken)
    {
        var template = await handler.HandleAsync(
            new RenameSceneTemplateCommand(templateId, request.Name, request.Description),
            cancellationToken);

        return Results.Ok(ApiResults.Ok(template, httpContext));
    }

    private static async Task<IResult> PublishAsync(
        Guid templateId,
        HttpContext httpContext,
        ChangeSceneTemplateStatusCommandHandler handler,
        CancellationToken cancellationToken)
    {
        var template = await handler.PublishAsync(templateId, cancellationToken);
        return Results.Ok(ApiResults.Ok(template, httpContext));
    }

    private static async Task<IResult> DeprecateAsync(
        Guid templateId,
        HttpContext httpContext,
        ChangeSceneTemplateStatusCommandHandler handler,
        CancellationToken cancellationToken)
    {
        var template = await handler.DeprecateAsync(templateId, cancellationToken);
        return Results.Ok(ApiResults.Ok(template, httpContext));
    }
}

public sealed record CreateSceneTemplateRequest(
    [property: Required, StringLength(SceneTemplate.MaxNameLength, MinimumLength = 1)] string Name,
    [property: StringLength(SceneTemplate.MaxDescriptionLength)] string? Description,
    [property: Required] SceneDocumentDto? Scene,
    Guid? SourceWorkAreaId,
    bool Publish = true);

public sealed record RenameSceneTemplateRequest(
    [property: Required, StringLength(SceneTemplate.MaxNameLength, MinimumLength = 1)] string Name,
    [property: StringLength(SceneTemplate.MaxDescriptionLength)] string? Description);

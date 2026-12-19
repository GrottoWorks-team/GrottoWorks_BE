using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using BuildingBlocks.Security;
using BuildingBlocks.Web;
using ParishCoordination.Api.Common;
using ParishCoordination.Application.DesignAssets;

namespace ParishCoordination.Api.Endpoints;

/// <summary>
/// 02/12/2026 (3D giai đoạn C): catalog mẫu model 3D (`.glb`) dùng chung do ADMIN quản lý.
///
/// • `GET  /api/v1/design-assets?status=&category=` — mọi vai trò (mặc định chỉ PUBLISHED);
/// • `POST /api/v1/design-assets` — ADMIN tạo mẫu DRAFT (file `.glb` đã upload với purpose `DesignAsset`);
/// • `PATCH /api/v1/design-assets/{id}` — ADMIN sửa khi còn DRAFT (mẫu đã phát hành là bất biến);
/// • `POST /api/v1/design-assets/{id}/publish|deprecate` — ADMIN đổi trạng thái.
/// </summary>
public static class DesignAssetEndpoints
{
    public static void MapDesignAssetEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/design-assets", ListAsync)
            .WithName("listDesignAssets")
            .WithTags("Design assets")
            .WithDescription("Lists 3D model templates. Regular users only see PUBLISHED templates unless they are the system administrator.")
            .RequireAuthorization()
            .Produces<ApiResponse<IReadOnlyList<DesignAssetDto>>>()
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);

        app.MapPost("/api/v1/design-assets", CreateAsync)
            .WithName("createDesignAsset")
            .WithTags("Design assets")
            // 03/12/2026: ban hành giáo (PARISH) quản lý catalog model 3D; ADMIN vẫn giữ quyền.
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Parish, GrottoWorksRoles.Admin))
            .Accepts<CreateDesignAssetRequest>("application/json")
            .Produces<ApiResponse<DesignAssetDto>>(StatusCodes.Status201Created)
            .ProducesProblem(400).ProducesProblem(401).ProducesProblem(403).ProducesProblem(409).ProducesProblem(422);

        app.MapPatch("/api/v1/design-assets/{assetId:guid}", UpdateAsync)
            .WithName("updateDesignAsset")
            .WithTags("Design assets")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Parish, GrottoWorksRoles.Admin))
            .Accepts<UpdateDesignAssetRequest>("application/json")
            .Produces<ApiResponse<DesignAssetDto>>()
            .ProducesProblem(400).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(422);

        app.MapPost("/api/v1/design-assets/{assetId:guid}/publish", PublishAsync)
            .WithName("publishDesignAsset")
            .WithTags("Design assets")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Parish, GrottoWorksRoles.Admin))
            .Produces<ApiResponse<DesignAssetDto>>()
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(422);

        app.MapPost("/api/v1/design-assets/{assetId:guid}/deprecate", DeprecateAsync)
            .WithName("deprecateDesignAsset")
            .WithTags("Design assets")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Parish, GrottoWorksRoles.Admin))
            .Produces<ApiResponse<DesignAssetDto>>()
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(422);
    }

    private static async Task<IResult> ListAsync(
        string? status,
        string? category,
        HttpContext httpContext,
        ListDesignAssetsQueryHandler handler,
        CancellationToken cancellationToken)
    {
        var items = await handler.HandleAsync(status, category, cancellationToken);
        return Results.Ok(ApiResults.Ok(items, httpContext));
    }

    private static async Task<IResult> CreateAsync(
        CreateDesignAssetRequest request,
        HttpContext httpContext,
        CreateDesignAssetCommandHandler handler,
        CancellationToken cancellationToken)
    {
        var asset = await handler.HandleAsync(
            new CreateDesignAssetCommand(
                request.Code,
                request.Name,
                request.Category,
                request.GlbFileId,
                request.ThumbnailFileId,
                request.RealWidthM,
                request.RealHeightM,
                request.RealDepthM,
                request.License,
                request.SourceUrl),
            cancellationToken);

        return Results.Created($"/api/v1/design-assets/{asset.Id}", ApiResults.Ok(asset, httpContext));
    }

    private static async Task<IResult> UpdateAsync(
        Guid assetId,
        UpdateDesignAssetRequest request,
        HttpContext httpContext,
        UpdateDesignAssetCommandHandler handler,
        CancellationToken cancellationToken)
    {
        var asset = await handler.HandleAsync(
            new UpdateDesignAssetCommand(
                assetId,
                request.Name,
                request.Category,
                request.GlbFileId,
                request.ThumbnailFileId,
                request.RealWidthM,
                request.RealHeightM,
                request.RealDepthM,
                request.License,
                request.SourceUrl),
            cancellationToken);

        return Results.Ok(ApiResults.Ok(asset, httpContext));
    }

    private static async Task<IResult> PublishAsync(
        Guid assetId,
        HttpContext httpContext,
        PublishDesignAssetCommandHandler handler,
        CancellationToken cancellationToken)
    {
        var asset = await handler.PublishAsync(assetId, cancellationToken);
        return Results.Ok(ApiResults.Ok(asset, httpContext));
    }

    private static async Task<IResult> DeprecateAsync(
        Guid assetId,
        HttpContext httpContext,
        PublishDesignAssetCommandHandler handler,
        CancellationToken cancellationToken)
    {
        var asset = await handler.DeprecateAsync(assetId, cancellationToken);
        return Results.Ok(ApiResults.Ok(asset, httpContext));
    }
}

public sealed record CreateDesignAssetRequest(
    [property: Required, StringLength(50, MinimumLength = 2)] string Code,
    [property: Required, StringLength(120, MinimumLength = 1)] string Name,
    [property: Required, StringLength(60, MinimumLength = 1)] string Category,
    [property: Required] Guid GlbFileId,
    Guid? ThumbnailFileId,
    [property: Range(0.001, 500)] decimal RealWidthM,
    [property: Range(0.001, 500)] decimal RealHeightM,
    [property: Range(0.001, 500)] decimal RealDepthM,
    [property: StringLength(120)] string? License,
    [property: StringLength(400)] string? SourceUrl);

public sealed class UpdateDesignAssetRequest
{
    [StringLength(120, MinimumLength = 1)]
    public string? Name { get; init; }

    [StringLength(60, MinimumLength = 1)]
    public string? Category { get; init; }

    public Guid? GlbFileId { get; init; }
    public Guid? ThumbnailFileId { get; init; }

    [Range(0.001, 500)]
    public decimal? RealWidthM { get; init; }

    [Range(0.001, 500)]
    public decimal? RealHeightM { get; init; }

    [Range(0.001, 500)]
    public decimal? RealDepthM { get; init; }

    [StringLength(120)]
    public string? License { get; init; }

    [StringLength(400)]
    public string? SourceUrl { get; init; }
}

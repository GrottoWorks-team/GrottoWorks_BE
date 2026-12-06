using System.Security.Cryptography;
using System.Text;
using BuildingBlocks.Security;
using BuildingBlocks.Web.Exceptions;
using Microsoft.AspNetCore.Http;
using ParishCoordination.Application.WorkAreas.Scenes;
using ParishCoordination.Domain.Entities;

namespace ParishCoordination.Application.SceneTemplates;

/// <summary>Dòng trong danh sách template (không kèm tài liệu scene để nhẹ payload).</summary>
public sealed record SceneTemplateSummaryDto(
    Guid Id,
    string Name,
    string? Description,
    int LayerCount,
    int ItemCount,
    string Status,
    Guid? SourceWorkAreaId,
    Guid CreatedByUserId,
    DateTimeOffset CreatedAt,
    DateTimeOffset? PublishedAt)
{
    public static SceneTemplateSummaryDto From(SceneTemplate template) =>
        new(
            template.Id,
            template.Name,
            template.Description,
            template.LayerCount,
            template.ItemCount,
            template.Status.ToString().ToUpperInvariant(),
            template.SourceWorkAreaId,
            template.CreatedByUserId,
            template.CreatedAt,
            template.PublishedAt);
}

/// <summary>Template kèm tài liệu scene đầy đủ — dùng khi áp vào khu vực.</summary>
public sealed record SceneTemplateDto(
    Guid Id,
    string Name,
    string? Description,
    int LayerCount,
    int ItemCount,
    string Status,
    Guid? SourceWorkAreaId,
    Guid CreatedByUserId,
    DateTimeOffset CreatedAt,
    DateTimeOffset? PublishedAt,
    SceneDocumentDto Scene)
{
    public static SceneTemplateDto From(SceneTemplate template, SceneDocumentDto scene) =>
        new(
            template.Id,
            template.Name,
            template.Description,
            template.LayerCount,
            template.ItemCount,
            template.Status.ToString().ToUpperInvariant(),
            template.SourceWorkAreaId,
            template.CreatedByUserId,
            template.CreatedAt,
            template.PublishedAt,
            scene);
}

public interface ISceneTemplateRepository
{
    Task<SceneTemplate?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SceneTemplate>> ListAsync(
        SceneTemplateStatus? status,
        Guid? createdByUserId,
        CancellationToken cancellationToken = default);

    Task<bool> ContentHashExistsAsync(string contentHash, CancellationToken cancellationToken = default);

    void Add(SceneTemplate template);

    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}

/// <summary>Quyền với template: ai cũng chia sẻ được (trừ TNV), chỉ chủ sở hữu/ADMIN đổi trạng thái.</summary>
internal static class SceneTemplateAccess
{
    public static bool IsAdmin(ICurrentUser currentUser) =>
        string.Equals(currentUser.Role, GrottoWorksRoles.Admin, StringComparison.Ordinal);

    public static void EnsureCanShare(ICurrentUser currentUser)
    {
        var role = currentUser.Role;
        if (string.Equals(role, GrottoWorksRoles.Admin, StringComparison.Ordinal) ||
            string.Equals(role, GrottoWorksRoles.Parish, StringComparison.Ordinal) ||
            string.Equals(role, GrottoWorksRoles.Leader, StringComparison.Ordinal))
        {
            return;
        }

        throw new DomainException(
            "SCENE_TEMPLATE_ACCESS_DENIED",
            "Only the parish board or a work-area leader can share a construction template.",
            StatusCodes.Status403Forbidden);
    }

    public static void EnsureOwnerOrAdmin(ICurrentUser currentUser, SceneTemplate template)
    {
        if (IsAdmin(currentUser) || template.CreatedByUserId == currentUser.UserId)
        {
            return;
        }

        throw new DomainException(
            "SCENE_TEMPLATE_ACCESS_DENIED",
            "Only the author or the system administrator can change this template.",
            StatusCodes.Status403Forbidden);
    }

    public static void EnsureVisible(ICurrentUser currentUser, SceneTemplate template)
    {
        if (template.IsVisibleTo(currentUser.UserId, IsAdmin(currentUser)))
        {
            return;
        }

        throw new DomainException(
            "SCENE_TEMPLATE_NOT_FOUND",
            "The template does not exist.",
            StatusCodes.Status404NotFound);
    }
}

/// <summary>Dịch lỗi quy tắc của Domain sang `DomainException` 422 với đúng mã lỗi.</summary>
internal static class SceneTemplateRules
{
    public static T Run<T>(Func<T> action)
    {
        try
        {
            return action();
        }
        catch (SceneTemplateRuleException exception)
        {
            throw new DomainException(exception.Code, exception.Message, StatusCodes.Status422UnprocessableEntity);
        }
    }

    public static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}

/// <summary>
/// 03/12/2026: danh sách template công trình. Người dùng thường chỉ thấy PUBLISHED (dùng chung toàn hệ
/// thống); thêm `mine=true` để xem cả bản nháp của chính mình. ADMIN thấy tất cả.
/// </summary>
public sealed class ListSceneTemplatesQueryHandler(
    ISceneTemplateRepository templates,
    ICurrentUser currentUser)
{
    public async Task<IReadOnlyList<SceneTemplateSummaryDto>> HandleAsync(
        string? status,
        bool mine,
        CancellationToken cancellationToken = default)
    {
        var isAdmin = SceneTemplateAccess.IsAdmin(currentUser);

        SceneTemplateStatus? filter = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<SceneTemplateStatus>(status, ignoreCase: true, out var parsed))
            {
                throw new DomainException(
                    "SCENE_TEMPLATE_STATUS_INVALID",
                    "Status must be DRAFT, PUBLISHED or DEPRECATED.",
                    StatusCodes.Status422UnprocessableEntity);
            }

            filter = parsed;
            if (parsed is SceneTemplateStatus.Draft && !isAdmin && !mine)
            {
                throw new DomainException(
                    "SCENE_TEMPLATE_ACCESS_DENIED",
                    "Only the author or the system administrator can list draft templates.",
                    StatusCodes.Status403Forbidden);
            }
        }
        else if (!isAdmin && !mine)
        {
            // Mặc định chỉ PUBLISHED; `mine=true` lấy cả bản nháp của chính mình (lọc ở bước dưới).
            filter = SceneTemplateStatus.Published;
        }

        var items = await templates.ListAsync(filter, mine ? currentUser.UserId : null, cancellationToken);
        return items
            .Where(template => template.IsVisibleTo(currentUser.UserId, isAdmin))
            .Select(SceneTemplateSummaryDto.From)
            .ToArray();
    }
}

public sealed class GetSceneTemplateQueryHandler(
    ISceneTemplateRepository templates,
    ICurrentUser currentUser)
{
    public async Task<SceneTemplateDto> HandleAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var template = await templates.GetByIdAsync(id, cancellationToken)
            ?? throw new DomainException(
                "SCENE_TEMPLATE_NOT_FOUND",
                "The template does not exist.",
                StatusCodes.Status404NotFound);

        SceneTemplateAccess.EnsureVisible(currentUser, template);

        var scene = SceneDocumentRules.TryParse(template.SceneJson)
            ?? throw new DomainException(
                "SCENE_TEMPLATE_SCENE_INVALID",
                "The stored template scene cannot be parsed.",
                StatusCodes.Status422UnprocessableEntity);

        return SceneTemplateDto.From(template, scene);
    }
}

public sealed record CreateSceneTemplateCommand(
    string Name,
    string? Description,
    SceneDocumentDto Scene,
    Guid? SourceWorkAreaId,
    bool Publish);

public sealed class CreateSceneTemplateCommandHandler(
    ISceneTemplateRepository templates,
    ICurrentUser currentUser)
{
    public async Task<SceneTemplateSummaryDto> HandleAsync(
        CreateSceneTemplateCommand command,
        CancellationToken cancellationToken = default)
    {
        SceneTemplateAccess.EnsureCanShare(currentUser);

        // Không tin client: kiểm lại tài liệu scene bằng đúng bộ quy tắc của `PUT design-scene`.
        SceneDocumentRules.EnsureValid(command.Scene);

        var sceneJson = SceneDocumentRules.Serialize(command.Scene);
        var contentHash = SceneTemplateRules.Hash(sceneJson);
        if (await templates.ContentHashExistsAsync(contentHash, cancellationToken))
        {
            throw new DomainException(
                "SCENE_TEMPLATE_DUPLICATE",
                "A template with exactly this content has already been shared.",
                StatusCodes.Status409Conflict);
        }

        var layers = command.Scene.Layers?.Count ?? 0;
        var items = command.Scene.Items?.Count ?? 0;

        var template = SceneTemplateRules.Run(() => SceneTemplate.Create(
            Guid.NewGuid(),
            command.Name,
            command.Description,
            command.Scene.SchemaVersion,
            sceneJson,
            contentHash,
            layers,
            items,
            command.SourceWorkAreaId,
            currentUser.ParishId,
            currentUser.UserId,
            command.Publish,
            DateTimeOffset.UtcNow));

        templates.Add(template);
        await templates.SaveChangesAsync(cancellationToken);
        return SceneTemplateSummaryDto.From(template);
    }
}

/// <summary>Phát hành / ngừng dùng một template (chỉ chủ sở hữu hoặc ADMIN).</summary>
public sealed class ChangeSceneTemplateStatusCommandHandler(
    ISceneTemplateRepository templates,
    ICurrentUser currentUser)
{
    public Task<SceneTemplateSummaryDto> PublishAsync(Guid id, CancellationToken cancellationToken = default) =>
        ChangeAsync(id, publish: true, cancellationToken);

    public Task<SceneTemplateSummaryDto> DeprecateAsync(Guid id, CancellationToken cancellationToken = default) =>
        ChangeAsync(id, publish: false, cancellationToken);

    private async Task<SceneTemplateSummaryDto> ChangeAsync(
        Guid id,
        bool publish,
        CancellationToken cancellationToken)
    {
        var template = await templates.GetByIdAsync(id, cancellationToken)
            ?? throw new DomainException(
                "SCENE_TEMPLATE_NOT_FOUND",
                "The template does not exist.",
                StatusCodes.Status404NotFound);

        SceneTemplateAccess.EnsureOwnerOrAdmin(currentUser, template);

        if (publish)
        {
            template.Publish(DateTimeOffset.UtcNow);
        }
        else
        {
            template.Deprecate(DateTimeOffset.UtcNow);
        }

        await templates.SaveChangesAsync(cancellationToken);
        return SceneTemplateSummaryDto.From(template);
    }
}

/// <summary>Đổi tên/mô tả template (chủ sở hữu hoặc ADMIN).</summary>
public sealed record RenameSceneTemplateCommand(Guid Id, string Name, string? Description);

public sealed class RenameSceneTemplateCommandHandler(
    ISceneTemplateRepository templates,
    ICurrentUser currentUser)
{
    public async Task<SceneTemplateSummaryDto> HandleAsync(
        RenameSceneTemplateCommand command,
        CancellationToken cancellationToken = default)
    {
        var template = await templates.GetByIdAsync(command.Id, cancellationToken)
            ?? throw new DomainException(
                "SCENE_TEMPLATE_NOT_FOUND",
                "The template does not exist.",
                StatusCodes.Status404NotFound);

        SceneTemplateAccess.EnsureOwnerOrAdmin(currentUser, template);
        SceneTemplateRules.Run(() =>
        {
            template.Rename(command.Name, command.Description, DateTimeOffset.UtcNow);
            return true;
        });

        await templates.SaveChangesAsync(cancellationToken);
        return SceneTemplateSummaryDto.From(template);
    }
}

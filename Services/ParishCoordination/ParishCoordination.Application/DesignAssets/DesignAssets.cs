using BuildingBlocks.Security;
using BuildingBlocks.Web.Exceptions;
using Microsoft.AspNetCore.Http;
using ParishCoordination.Domain.Entities;

namespace ParishCoordination.Application.DesignAssets;

/// <summary>Mẫu model 3D trong catalog (BE `design_asset`). File `.glb`/thumbnail lấy qua file service.</summary>
public sealed record DesignAssetDto(
    Guid Id,
    string Code,
    string Name,
    string Category,
    Guid GlbFileId,
    Guid? ThumbnailFileId,
    decimal RealWidthM,
    decimal RealHeightM,
    decimal RealDepthM,
    string Anchor,
    string? License,
    string? SourceUrl,
    string Status,
    int Version,
    Guid CreatedByUserId,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt)
{
    public static DesignAssetDto From(DesignAsset asset) =>
        new(
            asset.Id,
            asset.Code,
            asset.Name,
            asset.Category,
            asset.GlbFileId,
            asset.ThumbnailFileId,
            asset.RealWidthM,
            asset.RealHeightM,
            asset.RealDepthM,
            asset.Anchor,
            asset.License,
            asset.SourceUrl,
            asset.Status.ToString().ToUpperInvariant(),
            asset.Version,
            asset.CreatedByUserId,
            asset.CreatedAt,
            asset.UpdatedAt);
}

public sealed record CreateDesignAssetCommand(
    string Code,
    string Name,
    string Category,
    Guid GlbFileId,
    Guid? ThumbnailFileId,
    decimal RealWidthM,
    decimal RealHeightM,
    decimal RealDepthM,
    string? License,
    string? SourceUrl);

public sealed record UpdateDesignAssetCommand(
    Guid Id,
    string? Name,
    string? Category,
    Guid? GlbFileId,
    Guid? ThumbnailFileId,
    decimal? RealWidthM,
    decimal? RealHeightM,
    decimal? RealDepthM,
    string? License,
    string? SourceUrl);

public interface IDesignAssetRepository
{
    Task<DesignAsset?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DesignAsset>> ListAsync(
        DesignAssetStatus? status,
        string? category,
        CancellationToken cancellationToken = default);

    void Add(DesignAsset asset);

    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}

/// <summary>03/12/2026: ban hành giáo (PARISH) quản lý catalog; ADMIN vẫn giữ quyền; vai trò khác chỉ đọc mẫu đã phát hành.</summary>
internal static class DesignAssetAccess
{
    public static void EnsureAdmin(ICurrentUser currentUser)
    {
        if (!string.Equals(currentUser.Role, GrottoWorksRoles.Admin, StringComparison.Ordinal) &&
            !string.Equals(currentUser.Role, GrottoWorksRoles.Parish, StringComparison.Ordinal))
        {
            throw new DomainException(
                "DESIGN_ASSET_ADMIN_ONLY",
                "Only the parish committee can manage the 3D asset catalog.",
                StatusCodes.Status403Forbidden);
        }
    }

    public static bool IsAdmin(ICurrentUser currentUser) =>
        string.Equals(currentUser.Role, GrottoWorksRoles.Admin, StringComparison.Ordinal) ||
        string.Equals(currentUser.Role, GrottoWorksRoles.Parish, StringComparison.Ordinal);
}

/// <summary>
/// Dịch lỗi quy tắc của Domain (`DesignAssetRuleException`) sang `DomainException` 422 với đúng mã lỗi —
/// Domain không tham chiếu BuildingBlocks nên việc dịch đặt ở Application.
/// </summary>
internal static class DesignAssetRules
{
    public static T Run<T>(Func<T> action)
    {
        try
        {
            return action();
        }
        catch (Domain.Entities.DesignAssetRuleException exception)
        {
            throw new DomainException(exception.Code, exception.Message, StatusCodes.Status422UnprocessableEntity);
        }
    }
}

/// <summary>
/// Danh sách mẫu model cho trình dựng. Người dùng thường chỉ thấy PUBLISHED (+ DEPRECATED nếu lọc rõ)
/// để không chọn mẫu nháp; ADMIN thấy tất cả.
/// </summary>
public sealed class ListDesignAssetsQueryHandler(
    IDesignAssetRepository assets,
    ICurrentUser currentUser)
{
    public async Task<IReadOnlyList<DesignAssetDto>> HandleAsync(
        string? status,
        string? category,
        CancellationToken cancellationToken = default)
    {
        var isAdmin = DesignAssetAccess.IsAdmin(currentUser);
        DesignAssetStatus? filter = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<DesignAssetStatus>(status, ignoreCase: true, out var parsed))
            {
                throw new DomainException(
                    "DESIGN_ASSET_STATUS_INVALID",
                    "Status must be DRAFT, PUBLISHED or DEPRECATED.",
                    StatusCodes.Status422UnprocessableEntity);
            }

            filter = parsed;
            if (!isAdmin && parsed is DesignAssetStatus.Draft)
            {
                throw new DomainException(
                    "DESIGN_ASSET_ADMIN_ONLY",
                    "Only the system administrator can list draft assets.",
                    StatusCodes.Status403Forbidden);
            }
        }
        else if (!isAdmin)
        {
            filter = DesignAssetStatus.Published;
        }

        var items = await assets.ListAsync(filter, category, cancellationToken);
        return items.Select(DesignAssetDto.From).ToArray();
    }
}

public sealed class CreateDesignAssetCommandHandler(
    IDesignAssetRepository assets,
    ICurrentUser currentUser)
{
    public async Task<DesignAssetDto> HandleAsync(
        CreateDesignAssetCommand command,
        CancellationToken cancellationToken = default)
    {
        DesignAssetAccess.EnsureAdmin(currentUser);

        var code = (command.Code ?? string.Empty).Trim().ToLowerInvariant();
        if (await assets.CodeExistsAsync(code, cancellationToken))
        {
            throw new DomainException(
                "DESIGN_ASSET_CODE_EXISTS",
                "An asset with this code already exists.",
                StatusCodes.Status409Conflict);
        }

        var asset = DesignAssetRules.Run(() => DesignAsset.CreateDraft(
            Guid.NewGuid(),
            code,
            command.Name,
            command.Category,
            command.GlbFileId,
            command.ThumbnailFileId,
            command.RealWidthM,
            command.RealHeightM,
            command.RealDepthM,
            command.License,
            command.SourceUrl,
            currentUser.UserId,
            DateTimeOffset.UtcNow));

        assets.Add(asset);
        await assets.SaveChangesAsync(cancellationToken);
        return DesignAssetDto.From(asset);
    }
}

public sealed class UpdateDesignAssetCommandHandler(
    IDesignAssetRepository assets,
    ICurrentUser currentUser)
{
    public async Task<DesignAssetDto> HandleAsync(
        UpdateDesignAssetCommand command,
        CancellationToken cancellationToken = default)
    {
        DesignAssetAccess.EnsureAdmin(currentUser);

        var asset = await assets.GetByIdAsync(command.Id, cancellationToken)
            ?? throw new DomainException("DESIGN_ASSET_NOT_FOUND", "The asset does not exist.", StatusCodes.Status404NotFound);

        DesignAssetRules.Run(() =>
        {
            asset.UpdateDraft(
                command.Name,
                command.Category,
                command.GlbFileId,
                command.ThumbnailFileId,
                command.RealWidthM,
                command.RealHeightM,
                command.RealDepthM,
                command.License,
                command.SourceUrl,
                DateTimeOffset.UtcNow);
            return true;
        });

        await assets.SaveChangesAsync(cancellationToken);
        return DesignAssetDto.From(asset);
    }
}

public sealed class PublishDesignAssetCommandHandler(
    IDesignAssetRepository assets,
    ICurrentUser currentUser)
{
    public Task<DesignAssetDto> PublishAsync(Guid id, CancellationToken cancellationToken = default) =>
        ChangeAsync(id, publish: true, cancellationToken);

    public Task<DesignAssetDto> DeprecateAsync(Guid id, CancellationToken cancellationToken = default) =>
        ChangeAsync(id, publish: false, cancellationToken);

    private async Task<DesignAssetDto> ChangeAsync(Guid id, bool publish, CancellationToken cancellationToken)
    {
        DesignAssetAccess.EnsureAdmin(currentUser);

        var asset = await assets.GetByIdAsync(id, cancellationToken)
            ?? throw new DomainException("DESIGN_ASSET_NOT_FOUND", "The asset does not exist.", StatusCodes.Status404NotFound);

        DesignAssetRules.Run(() =>
        {
            if (publish)
            {
                asset.Publish(DateTimeOffset.UtcNow);
            }
            else
            {
                asset.Deprecate(DateTimeOffset.UtcNow);
            }

            return true;
        });

        await assets.SaveChangesAsync(cancellationToken);
        return DesignAssetDto.From(asset);
    }
}

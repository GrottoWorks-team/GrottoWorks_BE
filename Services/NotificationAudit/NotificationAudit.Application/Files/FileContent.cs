using BuildingBlocks.Security;
using BuildingBlocks.Web.Exceptions;
using NotificationAudit.Domain.Files;

namespace NotificationAudit.Application.Files;

/// <summary>
/// 03/12/2026: stream nội dung file qua API gateway (`GET /api/v1/files/{id}/content`) — dùng cho trình dựng web
/// và app TNV khi cần tải model `.glb`/thumbnail mà không phụ thuộc CORS của bucket (R2 cần cấu hình CORS riêng).
/// Quyền đọc dùng chung với `download-url` (<see cref="FileReadAccess"/>).
/// </summary>
public sealed class GetFileContentHandler(
    ICurrentUser currentUser,
    IFileObjectRepository repository,
    IFileObjectStorage storage)
{
    public async Task<(ObjectReadResult Content, string FileName)> HandleAsync(
        Guid fileId,
        CancellationToken cancellationToken)
    {
        var file = await repository.GetAsync(fileId, cancellationToken);
        if (file is null || !FileReadAccess.CanRead(file, currentUser))
        {
            throw new DomainException("FILE_NOT_FOUND", "The file does not exist.", 404);
        }

        if (file.Status is not (FileObjectStatus.Uploaded or FileObjectStatus.Attached))
        {
            throw new DomainException("FILE_NOT_READY", "The file has not been completed.", 409);
        }

        try
        {
            return (await storage.OpenReadAsync(file.ObjectKey, cancellationToken), file.OriginalFileName);
        }
        catch (FileObjectMissingException)
        {
            // 07/12/2026: metadata còn nhưng object đã mất → 404, không phải storage sập (503).
            throw new DomainException("FILE_NOT_FOUND", "The file content does not exist in storage.", 404);
        }
        catch (FileStorageUnavailableException)
        {
            throw new DomainException("FILE_STORAGE_UNAVAILABLE", "File storage is temporarily unavailable.", 503);
        }
    }
}

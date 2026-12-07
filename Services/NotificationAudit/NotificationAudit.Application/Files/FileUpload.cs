using BuildingBlocks.Security;
using BuildingBlocks.Web.Exceptions;
using NotificationAudit.Contracts.Files;
using NotificationAudit.Domain.Files;

namespace NotificationAudit.Application.Files;

public interface IFileObjectRepository
{
    void Add(FileObject file);
    Task<IFileObjectTransaction> BeginTransactionAsync(CancellationToken cancellationToken);
    Task<FileObject?> GetForUpdateAsync(Guid fileId, CancellationToken cancellationToken);
    Task<FileObject?> GetAsync(Guid fileId, CancellationToken cancellationToken);
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

public interface IFileObjectTransaction : IAsyncDisposable
{
    Task CommitAsync(CancellationToken cancellationToken);
}

public interface IFileObjectStorage
{
    Task<PresignedObjectRequest> CreateUploadRequestAsync(
        string objectKey,
        string contentType,
        TimeSpan lifetime,
        CancellationToken cancellationToken);

    Task<StoredObjectInspection> InspectAsync(string objectKey, long maximumBytes, CancellationToken cancellationToken);
    Task UploadAsync(string objectKey, Stream content, string contentType, CancellationToken cancellationToken);
    // Copy only. The pending upload remains available until the metadata transaction commits.
    Task CopyToPrivateAsync(string pendingObjectKey, string completedObjectKey, CancellationToken cancellationToken);
    Task<PresignedObjectRequest> CreateDownloadRequestAsync(
        string objectKey,
        TimeSpan lifetime,
        CancellationToken cancellationToken);

    /// <summary>
    /// 03/12/2026: đọc thẳng object để phục vụ qua API gateway (`GET /files/{id}/content`) — không phụ thuộc CORS
    /// của bucket (R2 cần cấu hình CORS riêng, trình duyệt/WebView sẽ chặn tải .glb nếu thiếu).
    /// </summary>
    Task<ObjectReadResult> OpenReadAsync(string objectKey, CancellationToken cancellationToken);
    Task DeleteAsync(string objectKey, CancellationToken cancellationToken);
}

public sealed record PresignedObjectRequest(
    string Url,
    IReadOnlyDictionary<string, string> Headers,
    DateTimeOffset ExpiresAt);

public sealed record StoredObjectInspection(
    long SizeBytes,
    string? ContentType,
    string Sha256,
    string DetectedContentType);

/// <summary>Nội dung object đọc qua gateway (stream + metadata để đặt header).</summary>
public sealed record ObjectReadResult(Stream Content, string? ContentType, long? LengthBytes);

/// <summary>
/// 03/12/2026: quy tắc đọc file dùng chung cho `download-url` và `content`:
/// chủ sở hữu, ảnh sơ đồ của giáo xứ, và mẫu 3D trong catalog (dùng chung toàn hệ thống).
/// </summary>
internal static class FileReadAccess
{
    public static bool CanRead(FileObject file, ICurrentUser currentUser)
    {
        if (!currentUser.IsAuthenticated) return false;
        if (file.UploadedByUserId == currentUser.UserId) return true;
        if (file.Status is not (FileObjectStatus.Uploaded or FileObjectStatus.Attached)) return false;
        if (file.Purpose == FilePurpose.DesignAsset) return true;
        if (file.Purpose == FilePurpose.MapImage && file.ReferenceType == "PARISH")
            return currentUser.Role == GrottoWorksRoles.Admin ||
                (currentUser.ParishId.HasValue && file.ReferenceId == currentUser.ParishId);
        return false;
    }
}

public sealed class FileStorageUnavailableException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>
/// 07/12/2026: `file_object` có row nhưng object key không còn trong bucket (bị dời/xoá bucket, seed giữ metadata
/// nhưng mất object). Phân biệt với <see cref="FileStorageUnavailableException"/> để API trả 404 thay vì 503 —
/// lỗi dữ liệu, không phải storage sập.
/// </summary>
public sealed class FileObjectMissingException(string message, Exception? innerException = null)
    : Exception(message, innerException);

public sealed class UploadedObjectTooLargeException() : Exception("The uploaded object exceeds the inspection limit.");

public sealed class FileUploadOptions
{
    public const string SectionName = "FileUpload";
    public int UploadUrlMinutes { get; init; } = 10;
    public int DownloadUrlMinutes { get; init; } = 5;
    public bool AllowOtherPdf { get; init; }
}

public static class FileUploadLimits
{
    public const int EvidenceBytes = 10 * 1024 * 1024;
    public const int ReceiptBytes = 15 * 1024 * 1024;
    public const int GeneralBytes = 20 * 1024 * 1024;
    public const int DesignAssetBytes = 100 * 1024 * 1024;
    public const string GlbContentType = "model/gltf-binary";
    public const string BinaryContentType = "application/octet-stream";

    public static int For(FilePurpose purpose) => purpose switch
    {
        FilePurpose.ProgressEvidence or FilePurpose.ReadinessEvidence => EvidenceBytes,
        FilePurpose.PurchaseReceipt => ReceiptBytes,
        FilePurpose.DesignAsset => DesignAssetBytes,
        _ => GeneralBytes
    };
}

public sealed class ProxyUploadPendingHandler(
    ICurrentUser currentUser,
    IFileObjectRepository repository,
    IFileObjectStorage storage,
    CompleteUploadHandler completeUpload)
{
    public async Task<FileReferenceDto> HandleAsync(
        Guid fileId,
        Stream content,
        string contentType,
        CancellationToken cancellationToken)
    {
        var file = await repository.GetAsync(fileId, cancellationToken);
        if (file is null || file.UploadedByUserId != currentUser.UserId)
        {
            throw new DomainException("FILE_NOT_FOUND", "The file does not exist.", 404);
        }

        if (file.Status != FileObjectStatus.PendingUpload)
        {
            throw new DomainException("FILE_INVALID_STATE", "The file cannot be uploaded in its current state.", 409);
        }

        if (!string.Equals(file.ContentType, contentType, StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainException("FILE_CONTENT_TYPE_MISMATCH", "Uploaded content does not match the declared type.", 422);
        }

        try
        {
            var temporaryPath = Path.Combine(Path.GetTempPath(), $"grotto-upload-{Guid.NewGuid():N}.tmp");
            await using var buffer = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
                bufferSize: 81920, FileOptions.Asynchronous | FileOptions.SequentialScan | FileOptions.DeleteOnClose);
            var readBuffer = new byte[81920];
            var total = 0L;
            var maximum = Math.Min(file.SizeBytes, FileUploadLimits.For(file.Purpose));
            while (true)
            {
                var limit = (int)Math.Min(readBuffer.Length, maximum - total + 1);
                var read = await content.ReadAsync(readBuffer.AsMemory(0, limit), cancellationToken);
                if (read == 0) break;
                total += read;
                if (total > maximum)
                {
                    throw SizeMismatch();
                }
                await buffer.WriteAsync(readBuffer.AsMemory(0, read), cancellationToken);
            }
            if (total != file.SizeBytes) throw SizeMismatch();
            buffer.Position = 0;
            await storage.UploadAsync(file.ObjectKey, buffer, contentType, cancellationToken);
        }
        catch (Exception error) when (error is FileStorageUnavailableException or IOException)
        {
            throw new DomainException("FILE_STORAGE_UNAVAILABLE", "File storage is temporarily unavailable.", 503);
        }

        return await completeUpload.HandleAsync(fileId, new CompleteUploadRequest(null), cancellationToken);
    }

    private static DomainException SizeMismatch() =>
        new("FILE_SIZE_MISMATCH", "Uploaded file size does not match the upload request.", 422);
}

public sealed class GetFileDownloadHandler(
    ICurrentUser currentUser,
    IFileObjectRepository repository,
    IFileObjectStorage storage,
    Microsoft.Extensions.Options.IOptions<FileUploadOptions> options,
    NotificationAudit.Application.SystemJobs.ISystemArtifactAccess? artifactAccess = null,
    TimeProvider? clock = null)
{
    public async Task<FileDownloadDto> HandleAsync(Guid fileId, CancellationToken cancellationToken)
    {
        var file = await repository.GetAsync(fileId, cancellationToken);
        if (file is null || !FileReadAccess.CanRead(file, currentUser))
        {
            throw new DomainException("FILE_NOT_FOUND", "The file does not exist.", 404);
        }

        DateTimeOffset? artifactExpiry = null;
        if (file.Purpose is FilePurpose.SystemExport or FilePurpose.DatabaseBackup)
        {
            if (artifactAccess is not null)
                artifactExpiry = await artifactAccess.GetExpiryAsync(file.Id, currentUser.UserId, cancellationToken);
            if (!currentUser.IsAuthenticated || currentUser.Role != GrottoWorksRoles.Admin || artifactExpiry is null ||
                artifactExpiry <= (clock ?? TimeProvider.System).GetUtcNow().AddSeconds(60))
                throw new DomainException("FILE_NOT_FOUND", "The file does not exist or has expired.", 404);
        }

        if (file.Status is not (FileObjectStatus.Uploaded or FileObjectStatus.Attached))
        {
            throw new DomainException("FILE_NOT_READY", "The file has not been completed.", 409);
        }

        try
        {
            var lifetime = TimeSpan.FromMinutes(Math.Clamp(options.Value.DownloadUrlMinutes, 1, 60));
            if (artifactExpiry.HasValue)
            {
                var remaining = artifactExpiry.Value - (clock ?? TimeProvider.System).GetUtcNow();
                if (remaining < lifetime) lifetime = remaining;
            }
            var request = await storage.CreateDownloadRequestAsync(file.ObjectKey, lifetime, cancellationToken);
            return new FileDownloadDto(request.Url, request.ExpiresAt);
        }
        catch (FileStorageUnavailableException)
        {
            throw new DomainException("FILE_STORAGE_UNAVAILABLE", "File storage is temporarily unavailable.", 503);
        }
    }
}

public sealed class DeleteUnattachedFileHandler(
    ICurrentUser currentUser,
    IFileObjectRepository repository,
    IFileObjectStorage storage)
{
    public async Task HandleAsync(Guid fileId, CancellationToken cancellationToken)
    {
        await using var transaction = await repository.BeginTransactionAsync(cancellationToken);
        var file = await repository.GetForUpdateAsync(fileId, cancellationToken);
        if (file is null || file.UploadedByUserId != currentUser.UserId)
        {
            throw new DomainException("FILE_NOT_FOUND", "The file does not exist.", 404);
        }

        if (file.Status == FileObjectStatus.Deleted)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        else
        {
            if (file.Status == FileObjectStatus.Attached)
                throw new DomainException("FILE_ATTACHED", "An attached file cannot be deleted.", 409);
            if (file.AttachmentReservationId.HasValue)
                throw new DomainException("FILE_RESERVED", "The file is reserved by a business operation.", 409);

            // Persist the tombstone first. A failed database commit must not destroy a live object.
            file.MarkDeleted();
            await repository.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        try
        {
            await storage.DeleteAsync(file.ObjectKey, cancellationToken);
        }
        catch (FileStorageUnavailableException)
        {
            throw new DomainException("FILE_STORAGE_UNAVAILABLE", "File storage is temporarily unavailable.", 503);
        }

    }
}

public sealed class GetInternalFileHandler(IFileObjectRepository repository)
{
    public async Task<InternalFileDto> HandleAsync(Guid fileId, CancellationToken cancellationToken)
    {
        var file = await repository.GetAsync(fileId, cancellationToken);
        if (file is null)
        {
            throw new DomainException("FILE_NOT_FOUND", "The file does not exist.", 404);
        }

        return new InternalFileDto(
            file.Id,
            file.UploadedByUserId,
            ToContractValue(file.Purpose),
            ToContractValue(file.Status),
            file.OriginalFileName,
            file.ContentType,
            file.SizeBytes,
            file.Checksum,
            file.ReferenceType,
            file.ReferenceId,
            file.CreatedAt,
            file.CompletedAt);
    }

    private static string ToContractValue<TEnum>(TEnum value) where TEnum : struct, Enum =>
        string.Concat(value.ToString().Select((character, index) =>
            index > 0 && char.IsUpper(character) ? "_" + character : character.ToString())).ToUpperInvariant();
}

public sealed class CompleteUploadHandler(
    ICurrentUser currentUser,
    IFileObjectRepository repository,
    IFileObjectStorage storage,
    TimeProvider timeProvider)
{
    public async Task<FileReferenceDto> HandleAsync(
        Guid fileId,
        CompleteUploadRequest request,
        CancellationToken cancellationToken)
    {
        await using var transaction = await repository.BeginTransactionAsync(cancellationToken);
        var file = await repository.GetForUpdateAsync(fileId, cancellationToken);
        if (file is null || file.UploadedByUserId != currentUser.UserId)
        {
            throw new DomainException("FILE_NOT_FOUND", "The file does not exist.", 404);
        }

        if (file.Status == FileObjectStatus.Uploaded || file.Status == FileObjectStatus.Attached)
        {
            await transaction.CommitAsync(cancellationToken);
            return Map(file);
        }

        if (file.Status != FileObjectStatus.PendingUpload)
        {
            throw new DomainException("FILE_INVALID_STATE", "The file cannot be completed in its current state.", 409);
        }

        // Each attempt freezes its own private object; the browser cannot overwrite this key.
        var pendingObjectKey = file.ObjectKey;
        var completedObjectKey = $"completed/{file.UploadedByUserId:N}/{file.Id:N}/{Guid.NewGuid():N}";
        StoredObjectInspection inspection;
        try
        {
            await storage.CopyToPrivateAsync(pendingObjectKey, completedObjectKey, cancellationToken);
            var maximum = Math.Min(file.SizeBytes, FileUploadLimits.For(file.Purpose));
            inspection = await storage.InspectAsync(completedObjectKey, maximum, cancellationToken);
        }
        catch (UploadedObjectTooLargeException)
        {
            throw new DomainException("FILE_SIZE_MISMATCH", "Uploaded file exceeds the permitted size.", 422);
        }
        catch (FileObjectMissingException)
        {
            // 07/12/2026: object tạm (pending) đã biến mất (presigned URL hết hạn hoặc bucket bị dời) → 404.
            throw new DomainException("FILE_NOT_FOUND", "The uploaded file no longer exists in storage.", 404);
        }
        catch (FileStorageUnavailableException)
        {
            throw new DomainException("FILE_STORAGE_UNAVAILABLE", "File storage is temporarily unavailable.", 503);
        }

        ValidateStoredObject(file, request.Checksum, inspection);

        file.Complete(completedObjectKey, inspection.Sha256, timeProvider.GetUtcNow());
        await repository.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        // Best-effort cleanup after commit; failure must not invalidate a completed upload.
        try { await storage.DeleteAsync(pendingObjectKey, cancellationToken); }
        catch (FileStorageUnavailableException) { }
        return Map(file);
    }

    public static void ValidateStoredObject(
        FileObject file,
        string? requestedChecksum,
        StoredObjectInspection inspection)
    {
        if (inspection.SizeBytes != file.SizeBytes)
        {
            throw new DomainException("FILE_SIZE_MISMATCH", "Uploaded file size does not match the upload request.", 422);
        }

        if (!MatchesContentType(file, inspection))
        {
            throw new DomainException("FILE_CONTENT_TYPE_MISMATCH", "Uploaded content does not match the declared type.", 422);
        }

        var expectedChecksum = string.IsNullOrWhiteSpace(file.Checksum)
            ? requestedChecksum?.Trim().ToLowerInvariant()
            : file.Checksum;
        if (!string.IsNullOrWhiteSpace(requestedChecksum) &&
            !string.IsNullOrWhiteSpace(file.Checksum) &&
            !string.Equals(requestedChecksum.Trim(), file.Checksum, StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainException("FILE_CHECKSUM_MISMATCH", "Checksum does not match the upload request.", 422);
        }

        if (!string.IsNullOrWhiteSpace(expectedChecksum) &&
            !string.Equals(expectedChecksum, inspection.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainException("FILE_CHECKSUM_MISMATCH", "Uploaded file checksum is invalid.", 422);
        }
    }

    private static bool MatchesContentType(FileObject file, StoredObjectInspection inspection)
    {
        if (file.Purpose == FilePurpose.DesignAsset &&
            file.ContentType is FileUploadLimits.GlbContentType or FileUploadLimits.BinaryContentType)
        {
            return inspection.DetectedContentType == FileUploadLimits.GlbContentType &&
                (string.IsNullOrWhiteSpace(inspection.ContentType) ||
                 inspection.ContentType == FileUploadLimits.GlbContentType ||
                 inspection.ContentType == FileUploadLimits.BinaryContentType);
        }

        return string.Equals(inspection.DetectedContentType, file.ContentType, StringComparison.OrdinalIgnoreCase) &&
            (string.IsNullOrWhiteSpace(inspection.ContentType) ||
             string.Equals(inspection.ContentType, file.ContentType, StringComparison.OrdinalIgnoreCase));
    }

    private static FileReferenceDto Map(FileObject file) =>
        new(file.Id, file.OriginalFileName, file.ContentType, file.SizeBytes);
}

public sealed class CreateUploadRequestHandler(
    ICurrentUser currentUser,
    IFileObjectRepository repository,
    IFileObjectStorage storage,
    Microsoft.Extensions.Options.IOptions<FileUploadOptions> options,
    TimeProvider timeProvider)
{
    public async Task<UploadRequestDto> HandleAsync(
        CreateUploadRequest request,
        CancellationToken cancellationToken)
    {
        var contentType = request.ContentType.Trim().ToLowerInvariant();
        ValidateFile(request.Purpose, contentType, request.SizeBytes, options.Value.AllowOtherPdf);

        var now = timeProvider.GetUtcNow();
        var file = FileObject.CreateUploadRequest(
            currentUser.UserId,
            request.FileName,
            contentType,
            request.SizeBytes,
            request.Checksum,
            MapPurpose(request.Purpose),
            now);

        var lifetime = TimeSpan.FromMinutes(Math.Clamp(options.Value.UploadUrlMinutes, 1, 60));
        var presigned = await storage.CreateUploadRequestAsync(
            file.ObjectKey,
            file.ContentType,
            lifetime,
            cancellationToken);

        repository.Add(file);
        await repository.SaveChangesAsync(cancellationToken);

        return new UploadRequestDto(file.Id, presigned.Url, "PUT", presigned.Headers, presigned.ExpiresAt);
    }

    public static void ValidateFile(
        FilePurposeDto purpose,
        string contentType,
        long sizeBytes,
        bool allowOtherPdf)
    {
        var imageTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "image/jpeg", "image/png", "image/webp"
        };

        var valid = purpose switch
        {
            FilePurposeDto.ProgressEvidence or FilePurposeDto.ReadinessEvidence =>
                imageTypes.Contains(contentType) && sizeBytes <= FileUploadLimits.EvidenceBytes,
            FilePurposeDto.PurchaseReceipt =>
                (imageTypes.Contains(contentType) || contentType == "application/pdf") &&
                sizeBytes <= FileUploadLimits.ReceiptBytes,
            FilePurposeDto.MapImage =>
                imageTypes.Contains(contentType) && sizeBytes <= FileUploadLimits.GeneralBytes,
            FilePurposeDto.DesignAsset =>
                (imageTypes.Contains(contentType) || contentType is FileUploadLimits.GlbContentType or FileUploadLimits.BinaryContentType) &&
                sizeBytes <= FileUploadLimits.DesignAssetBytes,
            FilePurposeDto.Other =>
                allowOtherPdf && contentType == "application/pdf" && sizeBytes <= FileUploadLimits.GeneralBytes,
            _ => false
        };

        if (!valid || sizeBytes <= 0)
        {
            throw new DomainException(
                "FILE_UPLOAD_NOT_ALLOWED",
                "The file type or size is not allowed for the selected purpose.",
                422);
        }
    }

    private static FilePurpose MapPurpose(FilePurposeDto purpose) => purpose switch
    {
        FilePurposeDto.ProgressEvidence => FilePurpose.ProgressEvidence,
        FilePurposeDto.ReadinessEvidence => FilePurpose.ReadinessEvidence,
        FilePurposeDto.PurchaseReceipt => FilePurpose.PurchaseReceipt,
        FilePurposeDto.MapImage => FilePurpose.MapImage,
        FilePurposeDto.DesignAsset => FilePurpose.DesignAsset,
        FilePurposeDto.Other => FilePurpose.Other,
        _ => throw new ArgumentOutOfRangeException(nameof(purpose))
    };
}

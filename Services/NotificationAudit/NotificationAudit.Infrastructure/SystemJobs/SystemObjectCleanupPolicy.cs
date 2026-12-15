using NotificationAudit.Domain.Files;
using NotificationAudit.Domain.SystemJobs;

namespace NotificationAudit.Infrastructure.SystemJobs;

public static class SystemObjectCleanupPolicy
{
    public static string? GetDeletionReason(string objectKey, FileObject? file, SystemJob? job, DateTimeOffset now)
    {
        // A missing row may mean a restored database or a different environment's object.
        // Neither missing metadata nor the object's age proves permission to delete it.
        if (file is null || file.ObjectKey != objectKey || file.AttachmentReservationId.HasValue)
            return null;

        if (file.Status == FileObjectStatus.Deleted)
            return "ExplicitlyDeleted";

        if (job is null || job.Status != SystemJobStatus.Completed ||
            job.ArtifactObjectKey != objectKey || job.ArtifactFileId != file.Id ||
            job.ArtifactExpiresAt is null || job.ArtifactExpiresAt > now)
            return null;

        if (file.Status != FileObjectStatus.Attached ||
            file.Purpose is not (FilePurpose.SystemExport or FilePurpose.DatabaseBackup) ||
            file.ReferenceType != "SYSTEM_JOB" || file.ReferenceId != job.Id)
            return null;

        return "ExpiredSystemArtifact";
    }
}

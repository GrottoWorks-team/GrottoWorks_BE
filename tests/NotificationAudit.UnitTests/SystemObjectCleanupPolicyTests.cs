using System.Text.Json;
using FluentAssertions;
using NotificationAudit.Domain.Files;
using NotificationAudit.Domain.SystemJobs;
using NotificationAudit.Infrastructure.SystemJobs;
using Xunit;

namespace NotificationAudit.UnitTests;

public sealed class SystemObjectCleanupPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset CreatedAt = Now.AddYears(-1);
    private const string ObjectKey = "system/artifacts/export.jsonl";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Missing_file_is_retained_even_when_job_artifact_has_expired(bool hasJob)
    {
        var job = NewJob();
        var file = NewArtifact(job);
        CompleteJob(job, file, Now.AddTicks(-1));

        AssertReason(ObjectKey, null, hasJob ? job : null, null);
    }

    [Theory]
    [InlineData("other/object.jsonl")]
    [InlineData("SYSTEM/artifacts/export.jsonl")]
    [InlineData("system/artifacts/export.jsonl ")]
    public void File_key_must_match_exactly_even_when_file_is_deleted(string candidateKey)
    {
        var file = NewRegularFile(FileObjectStatus.Deleted);

        AssertReason(candidateKey, file, null, null);
    }

    [Theory]
    [InlineData("other/object.jsonl")]
    [InlineData("SYSTEM/artifacts/export.jsonl")]
    [InlineData("system/artifacts/export.jsonl ")]
    public void Expired_artifact_is_retained_when_candidate_key_differs(string candidateKey)
    {
        var job = NewJob();
        var file = NewArtifact(job);
        CompleteJob(job, file, Now.AddDays(-1));

        AssertReason(candidateKey, file, job, null);
    }

    [Theory]
    [InlineData(FileObjectStatus.PendingUpload)]
    [InlineData(FileObjectStatus.Uploaded)]
    public void Explicitly_deleted_file_is_eligible_without_a_job(FileObjectStatus initialStatus)
    {
        var file = NewRegularFile(initialStatus);
        file.MarkDeleted();

        AssertReason(file.ObjectKey, file, null, "ExplicitlyDeleted");
    }

    [Theory]
    [InlineData(FileObjectStatus.PendingUpload)]
    [InlineData(FileObjectStatus.Uploaded)]
    [InlineData(FileObjectStatus.Attached)]
    public void Old_regular_file_is_retained(FileObjectStatus status)
    {
        var file = NewRegularFile(status);
        file.Status.Should().Be(status);
        file.CreatedAt.Should().Be(CreatedAt);

        AssertReason(file.ObjectKey, file, null, null);
    }

    [Theory]
    [InlineData(FileObjectStatus.Uploaded)]
    [InlineData(FileObjectStatus.Attached)]
    public void Attachment_reservation_is_retained(FileObjectStatus status)
    {
        var file = NewRegularFile(FileObjectStatus.Uploaded);
        var reservationId = Guid.NewGuid();
        var referenceId = Guid.NewGuid();
        file.ReserveAttachment(reservationId, "TaskExecution", "TASK_PROGRESS", referenceId);
        if (status == FileObjectStatus.Attached)
            file.FinalizeAttachment(reservationId, "TaskExecution", "TASK_PROGRESS", referenceId);
        file.Status.Should().Be(status);
        file.AttachmentReservationId.Should().Be(reservationId);

        AssertReason(file.ObjectKey, file, null, null);
    }

    [Theory]
    [InlineData(false, -1)]
    [InlineData(false, 0)]
    [InlineData(true, -1)]
    [InlineData(true, 0)]
    public void Completed_system_artifact_is_eligible_at_or_after_expiry(bool isBackup, int expiryTicks)
    {
        var job = NewJob(isBackup);
        var file = NewArtifact(job, isBackup);
        CompleteJob(job, file, Now.AddTicks(expiryTicks));
        file.Status.Should().Be(FileObjectStatus.Attached);
        file.Purpose.Should().Be(isBackup ? FilePurpose.DatabaseBackup : FilePurpose.SystemExport);
        job.Status.Should().Be(SystemJobStatus.Completed);

        AssertReason(ObjectKey, file, job, "ExpiredSystemArtifact");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void System_artifact_is_retained_until_expiry(bool isBackup)
    {
        var job = NewJob(isBackup);
        var file = NewArtifact(job, isBackup);
        CompleteJob(job, file, Now.AddTicks(1));

        AssertReason(ObjectKey, file, job, null);
    }

    [Fact]
    public void System_artifact_without_job_is_retained()
    {
        var file = NewArtifact(NewJob());

        AssertReason(ObjectKey, file, null, null);
    }

    [Theory]
    [InlineData(SystemJobStatus.Queued)]
    [InlineData(SystemJobStatus.Running)]
    [InlineData(SystemJobStatus.Failed)]
    public void Unfinished_or_failed_job_artifact_is_retained(SystemJobStatus status)
    {
        var job = NewJob();
        var file = NewArtifact(job);
        if (status != SystemJobStatus.Queued)
        {
            var token = Guid.NewGuid();
            job.Claim(token, Now, TimeSpan.FromMinutes(5));
            if (status == SystemJobStatus.Failed)
                job.Fail(token, "EXPORT_FAILED", "{}", Now, 1);
        }
        job.Status.Should().Be(status);
        // Keep expired metadata so the job status is the only failed condition.
        SetPersistedProperty(job, nameof(SystemJob.ArtifactFileId), file.Id);
        SetPersistedProperty(job, nameof(SystemJob.ArtifactObjectKey), ObjectKey);
        SetPersistedProperty(job, nameof(SystemJob.ArtifactExpiresAt), Now.AddDays(-1));

        AssertReason(ObjectKey, file, job, null);
    }

    [Theory]
    [InlineData("other/object.jsonl")]
    [InlineData("SYSTEM/artifacts/export.jsonl")]
    [InlineData("system/artifacts/export.jsonl ")]
    [InlineData(null)]
    public void Completed_job_with_different_or_missing_artifact_key_is_retained(string? artifactKey)
    {
        var job = NewJob();
        var file = NewArtifact(job);
        CompleteJob(job, file, Now.AddDays(-1));
        SetPersistedProperty(job, nameof(SystemJob.ArtifactObjectKey), artifactKey);

        AssertReason(ObjectKey, file, job, null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Completed_job_with_different_or_missing_file_id_is_retained(bool missing)
    {
        var job = NewJob();
        var file = NewArtifact(job);
        CompleteJob(job, file, Now.AddDays(-1));
        SetPersistedProperty(job, nameof(SystemJob.ArtifactFileId), missing ? null : Guid.NewGuid());

        AssertReason(ObjectKey, file, job, null);
    }

    [Fact]
    public void Completed_job_without_expiry_is_retained()
    {
        var job = NewJob();
        var file = NewArtifact(job);
        CompleteJob(job, file, Now.AddDays(-1));
        SetPersistedProperty(job, nameof(SystemJob.ArtifactExpiresAt), null);

        AssertReason(ObjectKey, file, job, null);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("TASK_PROGRESS")]
    [InlineData("system_job")]
    [InlineData("SYSTEM_JOB ")]
    public void System_artifact_reference_type_must_match_exactly(string? referenceType)
    {
        var job = NewJob();
        var file = NewArtifact(job);
        CompleteJob(job, file, Now.AddDays(-1));
        SetPersistedProperty(file, nameof(FileObject.ReferenceType), referenceType);

        AssertReason(ObjectKey, file, job, null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void System_artifact_with_different_or_missing_job_reference_is_retained(bool missing)
    {
        var job = NewJob();
        var file = NewArtifact(job);
        CompleteJob(job, file, Now.AddDays(-1));
        SetPersistedProperty(file, nameof(FileObject.ReferenceId), missing ? null : Guid.NewGuid());

        AssertReason(ObjectKey, file, job, null);
    }

    [Theory]
    [InlineData(FilePurpose.ProgressEvidence)]
    [InlineData(FilePurpose.ReadinessEvidence)]
    [InlineData(FilePurpose.PurchaseReceipt)]
    [InlineData(FilePurpose.MapImage)]
    [InlineData(FilePurpose.DesignAsset)]
    [InlineData(FilePurpose.Other)]
    public void Regular_purpose_is_retained_even_with_expired_job_metadata(FilePurpose purpose)
    {
        var job = NewJob();
        var file = NewArtifact(job);
        CompleteJob(job, file, Now.AddDays(-1));
        SetPersistedProperty(file, nameof(FileObject.Purpose), purpose);

        AssertReason(ObjectKey, file, job, null);
    }

    [Theory]
    [InlineData(FileObjectStatus.PendingUpload)]
    [InlineData(FileObjectStatus.Uploaded)]
    public void Expired_system_artifact_must_be_attached(FileObjectStatus status)
    {
        var job = NewJob();
        var file = NewArtifact(job);
        CompleteJob(job, file, Now.AddDays(-1));
        SetPersistedProperty(file, nameof(FileObject.Status), status);

        AssertReason(ObjectKey, file, job, null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Explicit_deletion_takes_priority_over_system_artifact_expiry(bool expired)
    {
        var job = NewJob();
        var file = NewArtifact(job);
        CompleteJob(job, file, expired ? Now.AddDays(-1) : Now.AddDays(1));
        file.ExpireSystemArtifact();

        AssertReason(ObjectKey, file, job, "ExplicitlyDeleted");
    }

    [Theory]
    [InlineData(FileObjectStatus.Attached)]
    [InlineData(FileObjectStatus.Deleted)]
    public void Reservation_blocks_both_expired_artifact_and_explicit_deletion(FileObjectStatus status)
    {
        var job = NewJob();
        var file = NewArtifact(job);
        CompleteJob(job, file, Now.AddDays(-1));
        if (status == FileObjectStatus.Deleted)
            file.ExpireSystemArtifact();
        SetPersistedProperty(file, nameof(FileObject.AttachmentReservationId), Guid.NewGuid());

        AssertReason(ObjectKey, file, job, null);
    }

    private static SystemJob NewJob(bool isBackup = false) => SystemJob.Create(
        Guid.NewGuid(), isBackup ? SystemJobKind.Backup : SystemJobKind.Export,
        Guid.NewGuid(), "fingerprint", "[]", CreatedAt, null);

    private static FileObject NewArtifact(SystemJob job, bool isBackup = false) => FileObject.CreateSystemArtifact(
        job.OwnerUserId, job.Id, ObjectKey, "artifact.jsonl", "application/octet-stream",
        100, "checksum", isBackup, CreatedAt);

    private static void CompleteJob(SystemJob job, FileObject file, DateTimeOffset expiresAt)
    {
        var token = Guid.NewGuid();
        job.Claim(token, CreatedAt, TimeSpan.FromMinutes(5));
        job.Complete(token, file.Id, file.ObjectKey, "{}", CreatedAt.AddMinutes(1), expiresAt);
    }

    private static FileObject NewRegularFile(FileObjectStatus status)
    {
        var file = FileObject.CreateUploadRequest(Guid.NewGuid(), "evidence.jpg", "image/jpeg",
            100, null, FilePurpose.ProgressEvidence, CreatedAt);
        if (status == FileObjectStatus.PendingUpload)
            return file;

        file.Complete(ObjectKey, "checksum", CreatedAt.AddMinutes(1));
        if (status == FileObjectStatus.Deleted)
            file.MarkDeleted();
        if (status == FileObjectStatus.Attached)
        {
            var reservationId = Guid.NewGuid();
            var referenceId = Guid.NewGuid();
            file.ReserveAttachment(reservationId, "TaskExecution", "TASK_PROGRESS", referenceId);
            file.FinalizeAttachment(reservationId, "TaskExecution", "TASK_PROGRESS", referenceId);
            // Isolate attached-file retention from the reservation guard.
            SetPersistedProperty(file, nameof(FileObject.AttachmentReservationId), null);
            SetPersistedProperty(file, nameof(FileObject.AttachmentService), null);
            SetPersistedProperty(file, nameof(FileObject.ReservedReferenceType), null);
            SetPersistedProperty(file, nameof(FileObject.ReservedReferenceId), null);
        }
        return file;
    }

    // Reflection is limited to persisted states that domain transitions cannot produce.
    private static void SetPersistedProperty(object entity, string propertyName, object? value) =>
        entity.GetType().GetProperty(propertyName)!.SetValue(entity, value);

    private static void AssertReason(string objectKey, FileObject? file, SystemJob? job, string? expected)
    {
        var fileBefore = JsonSerializer.Serialize(file);
        var jobBefore = JsonSerializer.Serialize(job);

        var reason = SystemObjectCleanupPolicy.GetDeletionReason(objectKey, file, job, Now);

        reason.Should().Be(expected);
        JsonSerializer.Serialize(file).Should().Be(fileBefore, "cleanup must not change any public file state");
        JsonSerializer.Serialize(job).Should().Be(jobBefore, "cleanup must not change any public job state");
    }
}

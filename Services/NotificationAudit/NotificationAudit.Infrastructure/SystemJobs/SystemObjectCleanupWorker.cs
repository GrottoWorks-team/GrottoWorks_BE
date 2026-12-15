using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using Amazon.S3.Model;
using NotificationAudit.Domain.Files;
using NotificationAudit.Domain.SystemJobs;
using NotificationAudit.Infrastructure.Data;
using NotificationAudit.Infrastructure.Files;

namespace NotificationAudit.Infrastructure.SystemJobs;

/// <summary>Only confirmed tombstones and explicitly expired system artifacts may be removed.</summary>
public sealed class SystemObjectCleanupWorker(IServiceScopeFactory scopes, ObjectStorageClients clients,
    TimeProvider clock, ILogger<SystemObjectCleanupWorker> logger, IConfiguration configuration) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(30));
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await SweepAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception) { logger.LogWarning("Object cleanup could not complete; the next sweep will retry."); }
            try { if (!await timer.WaitForNextTickAsync(stoppingToken)) break; }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }

    public async Task SweepAsync(CancellationToken ct)
    {
        var options = clients.Options;
        var client = clients.Internal;
        foreach (var prefix in new[] { "system-jobs/", "completed/", "pending/" })
        {
            var objects = client.Paginators.ListObjectsV2(new ListObjectsV2Request { BucketName = options.Bucket, Prefix = prefix }).S3Objects;
            await foreach (var item in objects.WithCancellation(ct))
            {
                ct.ThrowIfCancellationRequested();
                if (item.Key.EndsWith('/') || item.LastModified is not { } lastModified ||
                    new DateTimeOffset(DateTime.SpecifyKind(lastModified.ToUniversalTime(), DateTimeKind.Utc)) > clock.GetUtcNow().AddDays(-1)) continue;
                if (!await IsRemovableAsync(item.Key, ct)) continue;
                await client.DeleteObjectAsync(new DeleteObjectRequest { BucketName = options.Bucket, Key = item.Key }, ct);
                logger.LogInformation("Storage cleanup deleted object {ObjectKey}.", item.Key);
            }
        }
    }

    private async Task<bool> IsRemovableAsync(string key, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationAuditDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var parts = key.Split('/');
        var now = clock.GetUtcNow();
        FileObject? file;
        SystemJob? job = null;
        if (parts.Length == 3 && parts[0] == "system-jobs" && Guid.TryParseExact(parts[1], "N", out var jobId))
        {
            var tokenText = parts[2].Split('.')[0];
            if (!Guid.TryParseExact(tokenText, "N", out var token)) return false;
            job = (await db.Set<SystemJob>().FromSqlInterpolated($"SELECT * FROM system_job WHERE id = {jobId} FOR UPDATE").ToListAsync(ct)).SingleOrDefault();
            if (job?.ArtifactFileId is not { } artifactFileId)
            {
                logger.LogWarning("Storage cleanup retained object {ObjectKey}: no matching artifact metadata.", key);
                return false;
            }
            file = (await db.FileObjects.FromSqlInterpolated($"SELECT * FROM file_object WHERE file_id = {artifactFileId} FOR UPDATE").ToListAsync(ct)).SingleOrDefault();
        }
        else if ((parts.Length == 3 && parts[0] == "pending" || parts.Length == 4 && parts[0] == "completed") &&
            Guid.TryParseExact(parts[2], "N", out var fileId))
        {
            file = (await db.FileObjects.FromSqlInterpolated($"SELECT * FROM file_object WHERE file_id = {fileId} FOR UPDATE").ToListAsync(ct)).SingleOrDefault();
        }
        else return false;

        var reason = SystemObjectCleanupPolicy.GetDeletionReason(key, file, job, now);
        if (reason is null)
        {
            if (file is null || file.ObjectKey != key)
                logger.LogWarning("Storage cleanup retained object {ObjectKey}: metadata is missing or does not match.", key);
            return false;
        }

        if (configuration.GetValue("SystemJobs:CleanupDryRun", true))
        {
            logger.LogInformation("Storage cleanup dry run: would delete object {ObjectKey}, reason {Reason}.", key, reason);
            return false;
        }

        if (reason == "ExpiredSystemArtifact")
        {
            file!.ExpireSystemArtifact();
            await db.SaveChangesAsync(ct);
        }
        await transaction.CommitAsync(ct);
        logger.LogInformation("Storage cleanup approved object {ObjectKey}, reason {Reason}.", key, reason);
        return true;
    }
}

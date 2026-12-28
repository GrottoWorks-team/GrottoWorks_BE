using BuildingBlocks.Security;
using BuildingBlocks.Web.Exceptions;
using Microsoft.AspNetCore.Http;
using ParishCoordination.Domain.Enums;

namespace ParishCoordination.Application.Seasons.Commands.ArchiveSeason;

public sealed class ArchiveSeasonCommandHandler(
    ISeasonRepository seasonRepository,
    ICurrentUser currentUser,
    ISeasonArchiveLockClient archiveLocks)
{
    public async Task<ArchiveSeasonResult> HandleAsync(
        ArchiveSeasonCommand command,
        CancellationToken cancellationToken = default)
    {
        var season = await seasonRepository.GetByIdForUpdateAsync(
            command.SeasonId,
            cancellationToken);

        if (season is null)
        {
            return ArchiveSeasonResult.NotFound();
        }

        ParishAccess.EnsureSameParish(currentUser, season.ParishId);
        ParishCoordination.Application.WorkAreas.WorkAreaAccess.EnsureSeasonManagement(currentUser);
        EnsureCanArchiveSeason();

        // A timed-out confirmation may leave the owner archived already. Replay the lock confirmation,
        // accepting only the archived version or the version used for the original archive command.
        if (season.Status is SeasonStatus.Archived)
        {
            if (command.ExpectedVersion is { } retryVersion &&
                retryVersion != season.Version && retryVersion != season.Version - 1)
            {
                return ArchiveSeasonResult.VersionMismatch();
            }

            return await ConfirmLocksAsync(season, cancellationToken);
        }

        if (season.Status is not SeasonStatus.Completed)
        {
            return ArchiveSeasonResult.InvalidState();
        }

        if (season.SettledAt is null)
        {
            return ArchiveSeasonResult.NotSettled();
        }

        if (command.ExpectedVersion.HasValue &&
            command.ExpectedVersion.Value != season.Version)
        {
            return ArchiveSeasonResult.VersionMismatch();
        }

        season.Archive(DateTimeOffset.UtcNow);

        try
        {
            await seasonRepository.SaveChangesAsync(cancellationToken);
        }
        catch (SeasonConcurrencyException)
        {
            return ArchiveSeasonResult.VersionMismatch();
        }

        return await ConfirmLocksAsync(season, cancellationToken);
    }

    private async Task<ArchiveSeasonResult> ConfirmLocksAsync(
        ParishCoordination.Domain.Entities.Season season,
        CancellationToken cancellationToken)
    {
        var confirmed = await archiveLocks.ConfirmAsync(
            new SeasonArchiveLock(season.Id, season.ParishId, season.StartDate, season.EndDate, season.Version),
            cancellationToken);
        var snapshot = SeasonDto.From(season);
        return confirmed ? ArchiveSeasonResult.Success(snapshot) : ArchiveSeasonResult.LockUnavailable(snapshot);
    }

    private void EnsureCanArchiveSeason()
    {
        var isAdmin = string.Equals(
            currentUser.Role,
            GrottoWorksRoles.Admin,
            StringComparison.Ordinal);
        var isParishUser = string.Equals(
            currentUser.Role,
            GrottoWorksRoles.Parish,
            StringComparison.Ordinal);

        if (isAdmin || isParishUser)
        {
            return;
        }

        throw new DomainException(
            "SEASON_ACCESS_DENIED",
            "Only parish coordinators can archive a season.",
            StatusCodes.Status403Forbidden);
    }
}

namespace ParishCoordination.Application.Seasons.Commands.ArchiveSeason;

public sealed record SeasonArchiveLock(
    Guid SeasonId,
    Guid ParishId,
    DateOnly StartDate,
    DateOnly EndDate,
    int Version);

/// <summary>Confirms the terminal write lock in every service before archive can report success.</summary>
public interface ISeasonArchiveLockClient
{
    Task<bool> ConfirmAsync(SeasonArchiveLock season, CancellationToken cancellationToken = default);
}

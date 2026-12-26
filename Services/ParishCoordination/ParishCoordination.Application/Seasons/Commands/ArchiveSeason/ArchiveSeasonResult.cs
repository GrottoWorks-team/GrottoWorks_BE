namespace ParishCoordination.Application.Seasons.Commands.ArchiveSeason;

public enum ArchiveSeasonOutcome
{
    Success,
    NotFound,
    InvalidState,
    NotSettled,
    VersionMismatch,
    LockUnavailable
}

public sealed record ArchiveSeasonResult(
    ArchiveSeasonOutcome Outcome,
    SeasonDto? Season)
{
    public static ArchiveSeasonResult Success(SeasonDto season) =>
        new(ArchiveSeasonOutcome.Success, season);

    public static ArchiveSeasonResult NotFound() =>
        new(ArchiveSeasonOutcome.NotFound, null);

    public static ArchiveSeasonResult InvalidState() =>
        new(ArchiveSeasonOutcome.InvalidState, null);

    public static ArchiveSeasonResult NotSettled() =>
        new(ArchiveSeasonOutcome.NotSettled, null);

    public static ArchiveSeasonResult VersionMismatch() =>
        new(ArchiveSeasonOutcome.VersionMismatch, null);

    public static ArchiveSeasonResult LockUnavailable(SeasonDto season) =>
        new(ArchiveSeasonOutcome.LockUnavailable, season);
}

namespace ParishCoordination.Application.Seasons.Commands.CompleteSeason;

public enum CompleteSeasonOutcome
{
    Success,
    NotFound,
    InvalidState,
    VersionMismatch,
    /// <summary>07/12/2026: còn việc chưa xong (task, vật tư, kiểm kê, đồ mượn, YCC, hoàn tiền).</summary>
    CloseoutIncomplete,
    /// <summary>07/12/2026: không gọi được Resource/TaskExecution để kiểm tra → từ chối chốt.</summary>
    CloseoutUnavailable
}

public sealed record CompleteSeasonResult(
    CompleteSeasonOutcome Outcome,
    SeasonDto? Season,
    IReadOnlyList<string>? Blockers = null)
{
    public static CompleteSeasonResult Success(SeasonDto season) =>
        new(CompleteSeasonOutcome.Success, season);

    public static CompleteSeasonResult NotFound() =>
        new(CompleteSeasonOutcome.NotFound, null);

    public static CompleteSeasonResult InvalidState() =>
        new(CompleteSeasonOutcome.InvalidState, null);

    public static CompleteSeasonResult VersionMismatch() =>
        new(CompleteSeasonOutcome.VersionMismatch, null);

    public static CompleteSeasonResult CloseoutIncomplete(IReadOnlyList<string> blockers) =>
        new(CompleteSeasonOutcome.CloseoutIncomplete, null, blockers);

    public static CompleteSeasonResult CloseoutUnavailable() =>
        new(CompleteSeasonOutcome.CloseoutUnavailable, null);
}

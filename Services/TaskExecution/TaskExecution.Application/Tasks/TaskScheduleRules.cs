using TaskExecution.Domain;
using TaskExecution.Domain.Scopes;

namespace TaskExecution.Application.Tasks;

internal static class TaskScheduleRules
{
    /// <summary>
    /// P2-11 (01/12/2026): season and work-area dates are calendar dates in Vietnam (UTC+7). Comparing them against
    /// <c>UtcDateTime</c> rejected or accepted tasks around midnight (e.g. 20/12 01:00 local = 19/12 18:00 UTC).
    /// </summary>
    private static readonly TimeSpan LocalOffset = TimeSpan.FromHours(7);

    private static DateOnly LocalDate(DateTimeOffset value) =>
        DateOnly.FromDateTime(value.ToOffset(LocalOffset).DateTime);

    public static void EnsureFitsScope(
        DateTimeOffset? startAt,
        DateTimeOffset? deadline,
        WorkAreaScope workArea,
        SeasonScope season,
        bool allowAfterEnd = false)
    {
        EnsureDateInsideSeason(startAt, season);
        if (startAt.HasValue && LocalDate(startAt.Value) >= new DateOnly(season.StartDate.Year, 12, 24))
        {
            throw DomainRuleException.Validation("TASK_START_DATE_INVALID",
                "Task start date must be before December 24 of the season's starting year.");
        }
        if (!allowAfterEnd)
        {
            EnsureDateInsideSeason(deadline, season);
        }

        if (startAt.HasValue && workArea.StartDate.HasValue &&
            LocalDate(startAt.Value) < workArea.StartDate.Value)
        {
            throw DomainRuleException.Validation(
                "TASK_DATE_OUT_OF_WORK_AREA",
                "Task start time is before the work area starts.");
        }

        if (!allowAfterEnd && deadline.HasValue && workArea.Deadline.HasValue &&
            LocalDate(deadline.Value) > workArea.Deadline.Value)
        {
            throw DomainRuleException.Validation(
                "TASK_DATE_OUT_OF_WORK_AREA",
                "Task deadline is after the work area deadline.");
        }
    }

    private static void EnsureDateInsideSeason(DateTimeOffset? value, SeasonScope season)
    {
        if (!value.HasValue)
        {
            return;
        }

        var date = LocalDate(value.Value);
        if (date < season.StartDate || date > season.EndDate)
        {
            throw DomainRuleException.Validation(
                "TASK_DATE_OUT_OF_SEASON",
                "Task schedule must be within the owning season.");
        }
    }
}

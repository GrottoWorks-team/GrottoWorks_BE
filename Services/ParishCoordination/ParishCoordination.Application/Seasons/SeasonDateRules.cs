using BuildingBlocks.Web.Exceptions;
using Microsoft.AspNetCore.Http;

namespace ParishCoordination.Application.Seasons;

public static class SeasonDateRules
{
    public static void EnsureStartBeforeChristmasEve(DateOnly startDate, int seasonYear)
    {
        if (startDate.Year < seasonYear ||
            startDate.Year == seasonYear && (startDate.Month < 12 || startDate.Day < 24))
        {
            return;
        }

        throw new DomainException(
            "SEASON_START_DATE_INVALID",
            "Season start date must be before December 24 of the season year.",
            StatusCodes.Status422UnprocessableEntity);
    }
}

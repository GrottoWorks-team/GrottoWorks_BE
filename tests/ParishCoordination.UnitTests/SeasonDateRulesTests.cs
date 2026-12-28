using BuildingBlocks.Web.Exceptions;
using FluentAssertions;
using ParishCoordination.Application.Seasons;

namespace ParishCoordination.UnitTests;

public sealed class SeasonDateRulesTests
{
    [Theory]
    [InlineData(2026, 12, 23, 2026, true)]
    [InlineData(2026, 12, 24, 2026, false)]
    [InlineData(2026, 12, 25, 2026, false)]
    [InlineData(2026, 11, 30, 2026, true)]
    [InlineData(2027, 1, 1, 2026, false)]
    [InlineData(2026, 12, 25, 2027, true)]
    public void Start_is_compared_to_December_24_of_the_selected_season_year(
        int year, int month, int day, int seasonYear, bool valid)
    {
        var action = () => SeasonDateRules.EnsureStartBeforeChristmasEve(new DateOnly(year, month, day), seasonYear);
        if (valid) action.Should().NotThrow();
        else
        {
            var error = action.Should().Throw<DomainException>().Which;
            error.Code.Should().Be("SEASON_START_DATE_INVALID");
            error.StatusCode.Should().Be(422);
        }
    }
}

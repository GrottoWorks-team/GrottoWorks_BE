using FluentAssertions;
using BuildingBlocks.Security;
using ParishCoordination.Application.Seasons.Commands.CloneSeason;
using ParishCoordination.Domain.Entities;
using ParishCoordination.Domain.Enums;

namespace ParishCoordination.UnitTests;

/// <summary>
/// <c>cloneSeason</c> (02/12/2026): besides the season + work areas it must ask the outbox to copy the work-area data
/// (Resource material estimate, Readiness checklist) through <c>planning.season.cloned</c>.
/// </summary>
public sealed class CloneSeasonTests
{
    private static readonly Guid Parish = Guid.NewGuid();
    private static readonly Guid User = Guid.NewGuid();

    [Fact]
    public async Task Clone_stages_the_source_to_target_pairs_of_every_copied_area()
    {
        var seasons = new FakeSeasonRepository();
        var areas = new FakeWorkAreaRepository();
        var source = Season.Create(Parish, User, "Mùa Giáng sinh 2025", 2025,
            new DateOnly(2025, 10, 1), new DateOnly(2026, 1, 15), null, null, DateTimeOffset.UtcNow);
        seasons.Add(source);
        var first = WorkArea.Create(source.Id, null, null, null, null, "Hang đá", null, null, null,
            WorkAreaStatus.Ready, DateTimeOffset.UtcNow);
        var second = WorkArea.Create(source.Id, null, null, null, null, "Đường kiệu", null, null, null,
            WorkAreaStatus.Ready, DateTimeOffset.UtcNow);
        areas.Add(first);
        areas.Add(second);

        var user = new FakeCurrentUser { IsAuthenticated = true, UserId = User, Role = GrottoWorksRoles.Parish, ParishId = Parish };
        var handler = new CloneSeasonCommandHandler(seasons, areas, user);
        var result = await handler.HandleAsync(new CloneSeasonCommand(source.Id, "Mùa Giáng sinh 2026", 2026,
            new DateOnly(2026, 10, 1), new DateOnly(2027, 1, 15), null, null, CloneSeasonCommandHandler.SameDayOfSeason,
            CopyAssignments: true, null));

        result.Areas.Should().HaveCount(2);
        seasons.ClonedPairs.Should().HaveCount(2);
        foreach (var area in result.Areas)
        {
            var sourceArea = areas.Items.Single(item => item.SeasonId == source.Id && item.Name == area.Name);
            seasons.ClonedPairs.Should().Contain((sourceArea.Id, area.Id));
        }
    }
}

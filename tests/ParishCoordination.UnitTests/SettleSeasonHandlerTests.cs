using BuildingBlocks.Security;
using BuildingBlocks.Web.Exceptions;
using FluentAssertions;
using ParishCoordination.Application.Seasons.Commands.SettleSeason;
using ParishCoordination.Domain.Entities;
using ParishCoordination.Domain.Enums;

namespace ParishCoordination.UnitTests;

public sealed class SettleSeasonHandlerTests
{
    private static readonly Guid ParishNorth =
        Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid ParishSouth =
        Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid SeasonId =
        Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    private static readonly Guid SignerId =
        Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");

    [Fact]
    public async Task Parish_user_settles_a_completed_season()
    {
        var season = BuildSeason();
        var repository = Seasons(season);

        var result = await Handler(
                repository,
                User(GrottoWorksRoles.Parish, ParishNorth))
            .HandleAsync(new SettleSeasonCommand(SeasonId, 1));

        result.Outcome.Should().Be(SettleSeasonOutcome.Success);
        result.Season!.SettledAt.Should().NotBeNull();
        result.Season.SettledByUserId.Should().Be(SignerId);
        result.Season.Version.Should().Be(2);
        repository.SaveChangesCount.Should().Be(1);
    }

    [Fact]
    public async Task Season_that_is_not_completed_cannot_be_settled()
    {
        var repository = Seasons(BuildSeason(status: SeasonStatus.Active));

        var result = await Handler(
                repository,
                User(GrottoWorksRoles.Admin))
            .HandleAsync(new SettleSeasonCommand(SeasonId, null));

        result.Outcome.Should().Be(SettleSeasonOutcome.InvalidState);
        repository.SaveChangesCount.Should().Be(0);
    }

    [Fact]
    public async Task Missing_season_returns_not_found_and_stale_version_is_rejected()
    {
        var missing = await Handler(Seasons(), User(GrottoWorksRoles.Admin))
            .HandleAsync(new SettleSeasonCommand(SeasonId, null));

        var staleRepository = Seasons(BuildSeason());
        var stale = await Handler(staleRepository, User(GrottoWorksRoles.Admin))
            .HandleAsync(new SettleSeasonCommand(SeasonId, 9));

        missing.Outcome.Should().Be(SettleSeasonOutcome.NotFound);
        stale.Outcome.Should().Be(SettleSeasonOutcome.VersionMismatch);
        staleRepository.SaveChangesCount.Should().Be(0);
    }

    [Fact]
    public async Task Caller_from_another_parish_and_unsupported_role_are_denied()
    {
        var otherParish = () => Handler(
                Seasons(BuildSeason()),
                User(GrottoWorksRoles.Parish, ParishSouth))
            .HandleAsync(new SettleSeasonCommand(SeasonId, null));
        var unsupported = () => Handler(
                Seasons(BuildSeason()),
                User(GrottoWorksRoles.Leader, ParishNorth))
            .HandleAsync(new SettleSeasonCommand(SeasonId, null));

        (await otherParish.Should().ThrowAsync<DomainException>())
            .Which.Code.Should().Be("PARISH_ACCESS_DENIED");
        (await unsupported.Should().ThrowAsync<DomainException>())
            .Which.Code.Should().Be("SEASON_ACCESS_DENIED");
    }

    private static SettleSeasonCommandHandler Handler(
        FakeSeasonRepository seasons,
        FakeCurrentUser currentUser) =>
        new(seasons, currentUser);

    private static FakeSeasonRepository Seasons(params Season[] seasons)
    {
        var repository = new FakeSeasonRepository();
        repository.Items.AddRange(seasons);
        return repository;
    }

    private static FakeCurrentUser User(string role, Guid? parishId = null) =>
        new()
        {
            IsAuthenticated = true,
            UserId = SignerId,
            Role = role,
            ParishId = parishId
        };

    private static Season BuildSeason(SeasonStatus status = SeasonStatus.Completed) =>
        Season.Create(
            SeasonId,
            ParishNorth,
            Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd"),
            "Christmas 2026",
            2026,
            new DateOnly(2026, 10, 1),
            new DateOnly(2027, 1, 15),
            status,
            "Annual Christmas season",
            100_000_000m,
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
}

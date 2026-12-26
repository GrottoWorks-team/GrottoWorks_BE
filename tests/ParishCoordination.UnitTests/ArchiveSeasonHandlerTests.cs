using BuildingBlocks.Security;
using BuildingBlocks.Web.Exceptions;
using FluentAssertions;
using ParishCoordination.Api.Common;
using ParishCoordination.Application.Seasons.Commands.ArchiveSeason;
using ParishCoordination.Domain.Entities;
using ParishCoordination.Domain.Enums;

namespace ParishCoordination.UnitTests;

public sealed class ArchiveSeasonHandlerTests
{
    private static readonly Guid ParishNorth =
        Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid ParishSouth =
        Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid SeasonId =
        Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");

    [Fact]
    public async Task Parish_user_archives_completed_season_in_same_parish()
    {
        var season = BuildSeason(settled: true);
        var originalName = season.Name;
        var originalYear = season.SeasonYear;
        var originalStartDate = season.StartDate;
        var originalEndDate = season.EndDate;
        var repository = Seasons(season);

        var result = await Handler(
                repository,
                User(GrottoWorksRoles.Parish, ParishNorth))
            .HandleAsync(Command(expectedVersion: 2));

        result.Outcome.Should().Be(ArchiveSeasonOutcome.Success);
        result.Season!.Status.Should().Be(SeasonStatus.Archived);
        result.Season.Version.Should().Be(3);
        result.Season.UpdatedAt.Should().NotBeNull();
        result.Season.Name.Should().Be(originalName);
        result.Season.SeasonYear.Should().Be(originalYear);
        result.Season.StartDate.Should().Be(originalStartDate);
        result.Season.EndDate.Should().Be(originalEndDate);
        repository.SaveChangesCount.Should().Be(1);
    }

    [Fact]
    public async Task Admin_archives_completed_season_in_any_parish()
    {
        var season = BuildSeason(parishId: ParishSouth, settled: true);

        var result = await Handler(
                Seasons(season),
                User(GrottoWorksRoles.Admin))
            .HandleAsync(new ArchiveSeasonCommand(season.Id, null));

        result.Outcome.Should().Be(ArchiveSeasonOutcome.Success);
        result.Season!.ParishId.Should().Be(ParishSouth);
        result.Season.Status.Should().Be(SeasonStatus.Archived);
    }

    [Fact]
    public async Task Caller_from_another_parish_is_denied()
    {
        var action = () => Handler(
                Seasons(BuildSeason()),
                User(GrottoWorksRoles.Parish, ParishSouth))
            .HandleAsync(Command());

        (await action.Should().ThrowAsync<DomainException>())
            .Which.Code.Should().Be("PARISH_ACCESS_DENIED");
    }

    [Fact]
    public async Task Anonymous_and_unsupported_role_are_denied()
    {
        var anonymous = () => Handler(
                Seasons(BuildSeason()),
                new FakeCurrentUser { IsAuthenticated = false })
            .HandleAsync(Command());
        var unsupportedRole = () => Handler(
                Seasons(BuildSeason()),
                User(GrottoWorksRoles.Leader, ParishNorth))
            .HandleAsync(Command());

        (await anonymous.Should().ThrowAsync<DomainException>())
            .Which.StatusCode.Should().Be(401);
        (await unsupportedRole.Should().ThrowAsync<DomainException>())
            .Which.Code.Should().Be("SEASON_ACCESS_DENIED");
    }

    [Fact]
    public async Task Missing_season_returns_not_found()
    {
        var result = await Handler(
                Seasons(),
                User(GrottoWorksRoles.Parish, ParishNorth))
            .HandleAsync(Command());

        result.Outcome.Should().Be(ArchiveSeasonOutcome.NotFound);
    }

    [Theory]
    [InlineData(SeasonStatus.Planning)]
    [InlineData(SeasonStatus.Active)]
    [InlineData(SeasonStatus.Ready)]
    public async Task Only_completed_season_can_be_archived(SeasonStatus status)
    {
        var repository = Seasons(BuildSeason(status: status));

        var result = await Handler(
                repository,
                User(GrottoWorksRoles.Parish, ParishNorth))
            .HandleAsync(Command());

        result.Outcome.Should().Be(ArchiveSeasonOutcome.InvalidState);
        repository.SaveChangesCount.Should().Be(0);
    }

    [Fact]
    public async Task Completed_but_unsettled_season_cannot_be_archived()
    {
        var repository = Seasons(BuildSeason());

        var result = await Handler(
                repository,
                User(GrottoWorksRoles.Parish, ParishNorth))
            .HandleAsync(Command(expectedVersion: 1));

        result.Outcome.Should().Be(ArchiveSeasonOutcome.NotSettled);
        repository.SaveChangesCount.Should().Be(0);
    }

    [Fact]
    public async Task Stale_version_and_database_concurrency_return_version_mismatch()
    {
        var staleRepository = Seasons(BuildSeason(settled: true));
        var stale = await Handler(
                staleRepository,
                User(GrottoWorksRoles.Parish, ParishNorth))
            .HandleAsync(Command(expectedVersion: 3));

        var raceRepository = Seasons(BuildSeason(settled: true));
        raceRepository.ThrowConcurrencyOnSave = true;
        var race = await Handler(
                raceRepository,
                User(GrottoWorksRoles.Parish, ParishNorth))
            .HandleAsync(Command(expectedVersion: 2));

        stale.Outcome.Should().Be(ArchiveSeasonOutcome.VersionMismatch);
        staleRepository.SaveChangesCount.Should().Be(0);
        race.Outcome.Should().Be(ArchiveSeasonOutcome.VersionMismatch);
    }

    [Fact]
    public void Version_precondition_rejects_invalid_header_and_disagreement()
    {
        SeasonVersionPrecondition.Resolve(null, "invalid").Error.Should()
            .Be(SeasonVersionPreconditionError.InvalidIfMatch);
        SeasonVersionPrecondition.Resolve(1, "2").Error.Should()
            .Be(SeasonVersionPreconditionError.VersionMismatch);
        SeasonVersionPrecondition.Resolve(2, "\"2\"").Version.Should().Be(2);
    }

    [Fact]
    public void Domain_rejects_archiving_when_season_is_not_completed()
    {
        var season = BuildSeason(status: SeasonStatus.Ready);

        var action = () => season.Archive(DateTimeOffset.UtcNow);

        action.Should().Throw<InvalidOperationException>();
        season.Status.Should().Be(SeasonStatus.Ready);
        season.Version.Should().Be(1);
        season.UpdatedAt.Should().BeNull();
    }

    [Fact]
    public void Domain_rejects_archiving_when_season_is_not_settled()
    {
        var season = BuildSeason();

        var action = () => season.Archive(DateTimeOffset.UtcNow);

        action.Should().Throw<InvalidOperationException>();
        season.Status.Should().Be(SeasonStatus.Completed);
        season.Version.Should().Be(1);
    }

    [Fact]
    public void Settle_records_the_signer_and_blocks_non_completed_seasons()
    {
        var season = BuildSeason();
        var signerId = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");
        var now = new DateTimeOffset(2026, 12, 1, 3, 0, 0, TimeSpan.Zero);

        season.Settle(signerId, now);

        season.SettledAt.Should().Be(now);
        season.SettledByUserId.Should().Be(signerId);
        season.Version.Should().Be(2);

        var active = BuildSeason(status: SeasonStatus.Active);
        var action = () => active.Settle(signerId, now);
        action.Should().Throw<InvalidOperationException>();
    }

    private static ArchiveSeasonCommand Command(int? expectedVersion = null) =>
        new(SeasonId, expectedVersion);

    private static ArchiveSeasonCommandHandler Handler(
        FakeSeasonRepository seasons,
        FakeCurrentUser currentUser,
        FakeArchiveLocks? locks = null) =>
        new(seasons, currentUser, locks ?? new FakeArchiveLocks());

    [Fact]
    public async Task Archive_waits_for_write_locks_after_persisting_the_owner()
    {
        var season = BuildSeason(settled: true);
        var repository = Seasons(season);
        var acknowledgement = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var locks = new FakeArchiveLocks { Pending = acknowledgement.Task };
        var pending = Handler(repository, User(GrottoWorksRoles.Parish, ParishNorth), locks)
            .HandleAsync(Command(expectedVersion: 2));

        repository.SaveChangesCount.Should().Be(1);
        season.Status.Should().Be(SeasonStatus.Archived);
        pending.IsCompleted.Should().BeFalse();
        locks.Calls.Single().Version.Should().Be(3);
        acknowledgement.SetResult(true);
        (await pending).Outcome.Should().Be(ArchiveSeasonOutcome.Success);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Failed_confirmation_can_be_retried_without_saving_or_archiving_again(int retryVersion)
    {
        var season = BuildSeason(settled: true);
        var repository = Seasons(season);
        var locks = new FakeArchiveLocks { Confirmed = false };
        var handler = Handler(repository, User(GrottoWorksRoles.Parish, ParishNorth), locks);

        var pending = await handler.HandleAsync(Command(expectedVersion: 2));
        pending.Outcome.Should().Be(ArchiveSeasonOutcome.LockUnavailable);
        pending.Season!.Status.Should().Be(SeasonStatus.Archived);
        pending.Season.Version.Should().Be(3);

        locks.Confirmed = true;
        var retried = await handler.HandleAsync(Command(expectedVersion: retryVersion));
        retried.Outcome.Should().Be(ArchiveSeasonOutcome.Success);
        retried.Season!.Version.Should().Be(3);
        repository.SaveChangesCount.Should().Be(1);
        locks.Calls.Should().HaveCount(2);
        locks.Calls.Should().OnlyContain(snapshot => snapshot.Version == 3 && snapshot.ParishId == ParishNorth);
    }

    [Fact]
    public async Task Archived_replay_still_rejects_an_unrelated_version()
    {
        var season = BuildSeason(settled: true);
        season.Archive(DateTimeOffset.UtcNow);
        var repository = Seasons(season);
        var locks = new FakeArchiveLocks();

        var result = await Handler(repository, User(GrottoWorksRoles.Parish, ParishNorth), locks)
            .HandleAsync(Command(expectedVersion: 1));

        result.Outcome.Should().Be(ArchiveSeasonOutcome.VersionMismatch);
        repository.SaveChangesCount.Should().Be(0);
        locks.Calls.Should().BeEmpty();
    }

    private sealed class FakeArchiveLocks : ISeasonArchiveLockClient
    {
        public bool Confirmed { get; set; } = true;
        public Task<bool>? Pending { get; init; }
        public List<SeasonArchiveLock> Calls { get; } = [];
        public Task<bool> ConfirmAsync(SeasonArchiveLock season, CancellationToken cancellationToken = default)
        {
            Calls.Add(season);
            return Pending ?? Task.FromResult(Confirmed);
        }
    }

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
            Role = role,
            ParishId = parishId
        };

    private static Season BuildSeason(
        Guid? parishId = null,
        SeasonStatus status = SeasonStatus.Completed,
        bool settled = false)
    {
        var season = Season.Create(
            SeasonId,
            parishId ?? ParishNorth,
            Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd"),
            "Christmas 2026",
            2026,
            new DateOnly(2026, 10, 1),
            new DateOnly(2027, 1, 15),
            status,
            "Annual Christmas season",
            100_000_000m,
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

        if (settled && status is SeasonStatus.Completed)
        {
            season.Settle(
                Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd"),
                new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        }

        return season;
    }
}

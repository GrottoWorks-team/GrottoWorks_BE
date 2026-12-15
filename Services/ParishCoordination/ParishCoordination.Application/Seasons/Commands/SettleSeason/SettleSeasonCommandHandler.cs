using BuildingBlocks.Security;
using BuildingBlocks.Web.Exceptions;
using Microsoft.AspNetCore.Http;
using ParishCoordination.Domain.Enums;

namespace ParishCoordination.Application.Seasons.Commands.SettleSeason;

public enum SettleSeasonOutcome
{
    Success,
    NotFound,
    InvalidState,
    VersionMismatch
}

public sealed record SettleSeasonResult(SettleSeasonOutcome Outcome, SeasonDto? Season)
{
    public static SettleSeasonResult Success(SeasonDto season) => new(SettleSeasonOutcome.Success, season);

    public static SettleSeasonResult NotFound() => new(SettleSeasonOutcome.NotFound, null);

    public static SettleSeasonResult InvalidState() => new(SettleSeasonOutcome.InvalidState, null);

    public static SettleSeasonResult VersionMismatch() => new(SettleSeasonOutcome.VersionMismatch, null);
}

public sealed record SettleSeasonCommand(Guid SeasonId, long? ExpectedVersion);

/// <summary>
/// P1-2 (01/12/2026): the parish signs off the end-of-season settlement before the season is archived. Archiving makes
/// every service read-only, so returns, stocktakes and the money statement must be finished (or explicitly waived) first.
/// </summary>
public sealed class SettleSeasonCommandHandler(
    ISeasonRepository seasonRepository,
    ICurrentUser currentUser)
{
    public async Task<SettleSeasonResult> HandleAsync(
        SettleSeasonCommand command,
        CancellationToken cancellationToken = default)
    {
        var season = await seasonRepository.GetByIdForUpdateAsync(command.SeasonId, cancellationToken);
        if (season is null)
        {
            return SettleSeasonResult.NotFound();
        }

        ParishAccess.EnsureSameParish(currentUser, season.ParishId);
        ParishCoordination.Application.WorkAreas.WorkAreaAccess.EnsureSeasonManagement(currentUser);
        EnsureCanSettle();

        if (season.Status is not SeasonStatus.Completed)
        {
            return SettleSeasonResult.InvalidState();
        }

        if (command.ExpectedVersion.HasValue && command.ExpectedVersion.Value != season.Version)
        {
            return SettleSeasonResult.VersionMismatch();
        }

        try
        {
            season.Settle(currentUser.UserId, DateTimeOffset.UtcNow);
        }
        catch (InvalidOperationException)
        {
            return SettleSeasonResult.InvalidState();
        }

        try
        {
            await seasonRepository.SaveChangesAsync(cancellationToken);
        }
        catch (SeasonConcurrencyException)
        {
            return SettleSeasonResult.VersionMismatch();
        }

        return SettleSeasonResult.Success(SeasonDto.From(season));
    }

    private void EnsureCanSettle()
    {
        var isAdmin = string.Equals(currentUser.Role, GrottoWorksRoles.Admin, StringComparison.Ordinal);
        var isParishUser = string.Equals(currentUser.Role, GrottoWorksRoles.Parish, StringComparison.Ordinal);
        if (isAdmin || isParishUser)
        {
            return;
        }

        throw new DomainException(
            "SEASON_ACCESS_DENIED",
            "Only parish coordinators can settle a season.",
            StatusCodes.Status403Forbidden);
    }
}

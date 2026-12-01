using BuildingBlocks.Security;
using BuildingBlocks.Web.Exceptions;
using Microsoft.AspNetCore.Http;
using ParishCoordination.Application.Seasons;
using ParishCoordination.Domain.Enums;

namespace ParishCoordination.Application.WorkAreas.Commands.ConfirmNoWork;

public enum ConfirmNoWorkOutcome
{
    Success,
    WorkAreaNotFound,
    SeasonNotFound,
    SeasonInvalidState,
    InvalidState,
    VersionMismatch
}

public sealed record ConfirmNoWorkResult(ConfirmNoWorkOutcome Outcome, WorkAreaDto? WorkArea)
{
    public static ConfirmNoWorkResult Success(WorkAreaDto workArea) => new(ConfirmNoWorkOutcome.Success, workArea);

    public static ConfirmNoWorkResult WorkAreaNotFound() => new(ConfirmNoWorkOutcome.WorkAreaNotFound, null);

    public static ConfirmNoWorkResult SeasonNotFound() => new(ConfirmNoWorkOutcome.SeasonNotFound, null);

    public static ConfirmNoWorkResult SeasonInvalidState() => new(ConfirmNoWorkOutcome.SeasonInvalidState, null);

    public static ConfirmNoWorkResult InvalidState() => new(ConfirmNoWorkOutcome.InvalidState, null);

    public static ConfirmNoWorkResult VersionMismatch() => new(ConfirmNoWorkOutcome.VersionMismatch, null);
}

public sealed record ConfirmNoWorkCommand(Guid WorkAreaId, long? ExpectedVersion);

/// <summary>
/// P1-3 (01/12/2026): a work area that raises no task at all (donation-only decoration, a merged area…) could never
/// reach the readiness review, so the whole season could never become READY. The parish committee may confirm that the
/// area has no work; it then goes through its checklist like any other area.
/// </summary>
public sealed class ConfirmNoWorkCommandHandler(
    IWorkAreaRepository workAreaRepository,
    ISeasonRepository seasonRepository,
    ICurrentUser currentUser)
{
    public async Task<ConfirmNoWorkResult> HandleAsync(
        ConfirmNoWorkCommand command,
        CancellationToken cancellationToken = default)
    {
        var workArea = await workAreaRepository.GetByIdForUpdateAsync(command.WorkAreaId, cancellationToken);
        if (workArea is null)
        {
            return ConfirmNoWorkResult.WorkAreaNotFound();
        }

        var season = await seasonRepository.GetByIdAsync(workArea.SeasonId, cancellationToken);
        if (season is null)
        {
            return ConfirmNoWorkResult.SeasonNotFound();
        }

        ParishAccess.EnsureSameParish(currentUser, season.ParishId);
        EnsureCanConfirm();

        if (season.Status is SeasonStatus.Archived or SeasonStatus.Completed)
        {
            return ConfirmNoWorkResult.SeasonInvalidState();
        }

        if (command.ExpectedVersion.HasValue && command.ExpectedVersion.Value != workArea.Version)
        {
            return ConfirmNoWorkResult.VersionMismatch();
        }

        try
        {
            workArea.ConfirmNoWork(DateTimeOffset.UtcNow);
        }
        catch (InvalidOperationException)
        {
            return ConfirmNoWorkResult.InvalidState();
        }

        try
        {
            await workAreaRepository.SaveChangesAsync(cancellationToken);
        }
        catch (WorkAreaConcurrencyException)
        {
            return ConfirmNoWorkResult.VersionMismatch();
        }

        return ConfirmNoWorkResult.Success(WorkAreaDto.From(workArea));
    }

    private void EnsureCanConfirm()
    {
        var isAdmin = string.Equals(currentUser.Role, GrottoWorksRoles.Admin, StringComparison.Ordinal);
        var isParishUser = string.Equals(currentUser.Role, GrottoWorksRoles.Parish, StringComparison.Ordinal);
        if (isAdmin || isParishUser)
        {
            return;
        }

        throw new DomainException(
            "WORK_AREA_ACCESS_DENIED",
            "Only parish coordinators can confirm that a work area raises no work.",
            StatusCodes.Status403Forbidden);
    }
}

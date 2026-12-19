using BuildingBlocks.Security;
using BuildingBlocks.Web.Exceptions;
using Microsoft.AspNetCore.Http;
using ParishCoordination.Domain.Enums;

namespace ParishCoordination.Application.Seasons.Commands.CompleteSeason;

public sealed class CompleteSeasonCommandHandler(
    ISeasonRepository seasonRepository,
    ICurrentUser currentUser,
    ISeasonCloseoutClient closeoutClient)
{
    public async Task<CompleteSeasonResult> HandleAsync(
        CompleteSeasonCommand command,
        CancellationToken cancellationToken = default)
    {
        var season = await seasonRepository.GetByIdForUpdateAsync(
            command.SeasonId,
            cancellationToken);

        if (season is null)
        {
            return CompleteSeasonResult.NotFound();
        }

        ParishAccess.EnsureSameParish(currentUser, season.ParishId);
        ParishCoordination.Application.WorkAreas.WorkAreaAccess.EnsureSeasonManagement(currentUser);
        EnsureCanCompleteSeason();

        if (season.Status is not SeasonStatus.Ready)
        {
            return CompleteSeasonResult.InvalidState();
        }

        if (command.ExpectedVersion.HasValue &&
            command.ExpectedVersion.Value != season.Version)
        {
            return CompleteSeasonResult.VersionMismatch();
        }

        // 07/12/2026: chỉ chốt mùa khi mọi việc thu dọn/quyết toán đã xong.
        var closeout = await closeoutClient.GetAsync(season.Id, cancellationToken);
        if (closeout is null)
        {
            return CompleteSeasonResult.CloseoutUnavailable();
        }

        var blockers = BuildCloseoutBlockers(closeout);
        if (blockers.Count > 0)
        {
            return CompleteSeasonResult.CloseoutIncomplete(blockers);
        }

        season.Complete(DateTimeOffset.UtcNow);

        try
        {
            await seasonRepository.SaveChangesAsync(cancellationToken);
        }
        catch (SeasonConcurrencyException)
        {
            return CompleteSeasonResult.VersionMismatch();
        }

        return CompleteSeasonResult.Success(SeasonDto.From(season));
    }

    private static IReadOnlyList<string> BuildCloseoutBlockers(SeasonCloseoutStatus status)
    {
        var blockers = new List<string>();
        if (status.OpenTasks > 0)
            blockers.Add($"Còn {status.OpenTasks} nhiệm vụ chưa hoàn thành");
        if (status.AreasWithRemainingStock > 0)
            blockers.Add($"Vật tư còn ở {status.AreasWithRemainingStock} khu chưa trả về kho tổng");
        if (!status.ParishStocktakeApproved)
            blockers.Add("Kho tổng chưa kiểm kê cuối mùa (cần được duyệt)");
        if (status.BorrowedItemsOpen > 0)
            blockers.Add($"Còn {status.BorrowedItemsOpen} đồ mượn chưa trả cho người cho mượn");
        if (status.OpenSupportRequests > 0)
            blockers.Add($"Còn {status.OpenSupportRequests} yêu cầu hỗ trợ chưa hoàn thành/đóng");
        if (status.SelfPurchasesPending > 0)
            blockers.Add($"Còn {status.SelfPurchasesPending} phiếu hoàn tiền vật tư tự mua chờ duyệt chi");
        // 07/12/2026: TNV và mọi thành viên chỉ thấy được số tiền khi giáo xứ công bố quyết toán.
        if (!status.FinanceStatementPublished)
            blockers.Add("Chưa công bố quyết toán chi thu của mùa");
        return blockers;
    }

    private void EnsureCanCompleteSeason()
    {
        var isAdmin = string.Equals(
            currentUser.Role,
            GrottoWorksRoles.Admin,
            StringComparison.Ordinal);
        var isParishUser = string.Equals(
            currentUser.Role,
            GrottoWorksRoles.Parish,
            StringComparison.Ordinal);

        if (isAdmin || isParishUser)
        {
            return;
        }

        throw new DomainException(
            "SEASON_ACCESS_DENIED",
            "Only parish coordinators can complete a season.",
            StatusCodes.Status403Forbidden);
    }
}

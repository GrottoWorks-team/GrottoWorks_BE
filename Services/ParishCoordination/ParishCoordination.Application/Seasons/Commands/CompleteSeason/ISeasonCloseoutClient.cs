namespace ParishCoordination.Application.Seasons.Commands.CompleteSeason;

/// <summary>
/// 07/12/2026 — số liệu chốt mùa lấy từ Resource + TaskExecution + Reporting. Null = không gọi được (dịch vụ tắt/lỗi).
/// </summary>
public sealed record SeasonCloseoutStatus(
    int OpenTasks,
    int OpenSupportRequests,
    int BorrowedItemsOpen,
    int SelfPurchasesPending,
    bool ParishStocktakeApproved,
    int AreasWithRemainingStock,
    bool FinanceStatementPublished = true);

public interface ISeasonCloseoutClient
{
    Task<SeasonCloseoutStatus?> GetAsync(Guid seasonId, CancellationToken cancellationToken = default);
}

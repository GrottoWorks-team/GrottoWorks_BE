using BuildingBlocks.Web;
using Microsoft.EntityFrameworkCore;
using Resource.Api.Common;
using Resource.Application.Inventory;
using Resource.Application.Scope;
using Resource.Domain.Contributions;
using Resource.Domain.Inventory;
using Resource.Domain.Purchases;
using Resource.Infrastructure.Data;

namespace Resource.Api.Endpoints;

/// <summary>
/// 07/12/2026 — số liệu "chốt mùa" cho ParishCoordination: đồ mượn đã trả hết, vật tư các khu đã về kho tổng,
/// kho tổng đã kiểm kê cuối mùa, phiếu hoàn tiền vật tư tự mua đã được duyệt chi.
/// Nội bộ, gọi bằng <c>X-Internal-Api-Key</c>.
/// </summary>
public static class InternalCloseoutEndpoints
{
    public sealed record SeasonCloseoutDto(
        int BorrowedItemsOpen,
        int SelfPurchasesPending,
        bool ParishStocktakeApproved,
        int AreasWithRemainingStock);

    public static void MapInternalCloseoutEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/internal/seasons/{seasonId:guid}/closeout", GetAsync)
            .WithName("internalGetResourceSeasonCloseout")
            .AllowAnonymous()
            .AddEndpointFilter<InternalApiKeyFilter>()
            .ExcludeFromDescription();
    }

    private static async Task<IResult> GetAsync(
        Guid seasonId,
        HttpContext httpContext,
        ResourceDbContext db,
        IWorkAreaScopeStore scopeStore,
        InventoryReader inventory,
        CancellationToken cancellationToken)
    {
        var borrowedOpen = await db.BorrowedItems.CountAsync(
            item => item.SeasonId == seasonId &&
                    item.Status != BorrowedItemStatus.Returned &&
                    item.Status != BorrowedItemStatus.Rejected,
            cancellationToken);

        var selfPending = await db.SelfPurchaseReceipts.CountAsync(
            receipt => receipt.SeasonId == seasonId && receipt.Status == SelfPurchaseStatus.PendingApproval,
            cancellationToken);

        var stocktakeApproved = await db.Stocktakes.AnyAsync(
            stocktake => stocktake.SeasonId == seasonId &&
                         stocktake.Location == StocktakeLocation.ParishWarehouse &&
                         stocktake.Status == StocktakeStatus.Approved,
            cancellationToken);

        var scopes = await scopeStore.ListBySeasonAsync(seasonId, cancellationToken);
        var balances = await inventory.ReadAsync(scopes, null, cancellationToken);
        var areasWithStock = balances
            .Where(row => row.ConfirmedAvailable > 0)
            .Select(row => row.WorkAreaId)
            .Distinct()
            .Count();

        return Results.Ok(ApiResults.Ok(
            new SeasonCloseoutDto(borrowedOpen, selfPending, stocktakeApproved, areasWithStock),
            httpContext));
    }
}

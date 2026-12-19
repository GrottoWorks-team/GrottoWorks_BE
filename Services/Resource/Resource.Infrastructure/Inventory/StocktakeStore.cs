using Microsoft.EntityFrameworkCore;
using Resource.Application;
using Resource.Application.Inventory;
using Resource.Domain.Inventory;
using Resource.Infrastructure.Data;

namespace Resource.Infrastructure.Inventory;

/// <summary>Physical counts (F-RES-22) of a work area or the parish warehouse.</summary>
public sealed class StocktakeStore(ResourceDbContext dbContext) : IStocktakeStore
{
    public void Add(Stocktake stocktake) => dbContext.Stocktakes.Add(stocktake);

    public Task<Stocktake?> GetAsync(Guid stocktakeId, CancellationToken cancellationToken = default) =>
        dbContext.Stocktakes.Include(stocktake => stocktake.Items)
            .SingleOrDefaultAsync(stocktake => stocktake.StocktakeId == stocktakeId, cancellationToken);

    public Task<bool> HasOpenAsync(
        Guid parishId,
        Guid seasonId,
        Guid? workAreaId,
        CancellationToken cancellationToken = default) =>
        dbContext.Stocktakes.AnyAsync(
            stocktake => stocktake.ParishId == parishId &&
                         stocktake.SeasonId == seasonId &&
                         stocktake.WorkAreaId == workAreaId &&
                         (stocktake.Status == StocktakeStatus.Draft || stocktake.Status == StocktakeStatus.Submitted),
            cancellationToken);

    public async Task<PagedResult<Stocktake>> SearchAsync(
        StocktakeSearch search,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.Stocktakes.AsNoTracking().Include(stocktake => stocktake.Items).AsQueryable();
        if (search.ParishId is { } parishId)
        {
            query = query.Where(stocktake => stocktake.ParishId == parishId);
        }

        if (search.SeasonId is { } seasonId)
        {
            query = query.Where(stocktake => stocktake.SeasonId == seasonId);
        }

        if (search.WorkAreaIds is { Count: > 0 } areas)
        {
            query = query.Where(stocktake => stocktake.WorkAreaId != null && areas.Contains(stocktake.WorkAreaId.Value));
        }

        if (search.Status is { } status)
        {
            query = query.Where(stocktake => stocktake.Status == status);
        }

        var total = await query.LongCountAsync(cancellationToken);
        var rows = await query
            .OrderByDescending(stocktake => stocktake.CreatedAt)
            .ThenBy(stocktake => stocktake.StocktakeId)
            .Skip((search.Page - 1) * search.Size)
            .Take(search.Size)
            .ToListAsync(cancellationToken);
        return new PagedResult<Stocktake>(rows, total);
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) =>
        dbContext.SaveChangesAsync(cancellationToken);
}

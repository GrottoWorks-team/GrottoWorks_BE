using Microsoft.EntityFrameworkCore;
using Resource.Application;
using Resource.Application.Inventory;
using Resource.Domain.Inventory;
using Resource.Infrastructure.Data;

namespace Resource.Infrastructure.Inventory;

/// <summary>Returns of unused stock from a work area to the parish warehouse (F-RES-23).</summary>
public sealed class ParishReturnStore(ResourceDbContext dbContext) : IParishReturnStore
{
    public async Task<T> InTransactionAsync<T>(Func<Task<T>> operation, CancellationToken cancellationToken = default)
    {
        if (dbContext.Database.CurrentTransaction is not null)
        {
            return await operation();
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var result = await operation();
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public Task<ParishReturn?> GetAsync(Guid parishReturnId, CancellationToken cancellationToken = default, Guid? communityId = null) =>
        dbContext.ParishReturns
            .Include(parishReturn => parishReturn.Items)
            .FirstOrDefaultAsync(parishReturn => parishReturn.CommunityId == communityId && parishReturn.ParishReturnId == parishReturnId, cancellationToken);

    public async Task<PagedResult<ParishReturn>> SearchAsync(
        ParishReturnSearch search,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.ParishReturns.AsNoTracking()
            .Include(parishReturn => parishReturn.Items)
            .Where(parishReturn => parishReturn.CommunityId == search.CommunityId && parishReturn.ParishId == search.ParishId);
        if (search.SeasonId is { } seasonId)
        {
            query = query.Where(parishReturn => parishReturn.SeasonId == seasonId);
        }

        if (search.WorkAreaIds is { } workAreaIds)
        {
            query = query.Where(parishReturn => workAreaIds.Contains(parishReturn.SourceWorkAreaId));
        }

        if (search.Status is { } status)
        {
            query = query.Where(parishReturn => parishReturn.Status == status);
        }

        var total = await query.LongCountAsync(cancellationToken);
        var rows = await query
            .OrderByDescending(parishReturn => parishReturn.IssuedAt)
            .ThenBy(parishReturn => parishReturn.ParishReturnId)
            .Skip((search.Page - 1) * search.Size)
            .Take(search.Size)
            .ToListAsync(cancellationToken);
        return new PagedResult<ParishReturn>(rows, total);
    }

    public void Add(ParishReturn parishReturn) => dbContext.ParishReturns.Add(parishReturn);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) =>
        dbContext.SaveChangesAsync(cancellationToken);
}

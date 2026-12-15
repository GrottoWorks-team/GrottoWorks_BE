using Microsoft.EntityFrameworkCore;
using Resource.Application;
using Resource.Application.Inventory;
using Resource.Domain.Inventory;
using Resource.Infrastructure.Data;

namespace Resource.Infrastructure.Inventory;

public sealed class ParishDistributionStore(ResourceDbContext dbContext) : IParishDistributionStore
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

    public Task<ParishDistribution?> GetAsync(Guid distributionId, CancellationToken cancellationToken = default, Guid? communityId = null) =>
        dbContext.ParishDistributions
            .Include(distribution => distribution.Items)
            .FirstOrDefaultAsync(distribution => distribution.CommunityId == communityId && distribution.ParishDistributionId == distributionId, cancellationToken);

    public async Task<PagedResult<ParishDistribution>> SearchAsync(
        ParishDistributionSearch search,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.ParishDistributions.AsNoTracking()
            .Include(distribution => distribution.Items)
            .Where(distribution => distribution.CommunityId == search.CommunityId && distribution.ParishId == search.ParishId);
        if (search.SeasonId is { } seasonId)
        {
            query = query.Where(distribution => distribution.SeasonId == seasonId);
        }

        if (search.WorkAreaIds is { } workAreaIds)
        {
            query = query.Where(distribution => workAreaIds.Contains(distribution.TargetWorkAreaId));
        }

        if (search.Status is { } status)
        {
            query = query.Where(distribution => distribution.Status == status);
        }

        var total = await query.LongCountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(distribution => distribution.IssuedAt)
            .ThenBy(distribution => distribution.ParishDistributionId)
            .Skip((search.Page - 1) * search.Size)
            .Take(search.Size)
            .ToListAsync(cancellationToken);
        return new PagedResult<ParishDistribution>(items, total);
    }

    public void Add(ParishDistribution distribution) => dbContext.ParishDistributions.Add(distribution);

    public Task<bool> ExistsAsync(
        Guid targetWorkAreaId,
        Guid seasonId,
        ParishDistributionKind kind,
        CancellationToken cancellationToken = default, Guid? communityId = null) =>
        dbContext.ParishDistributions.AsNoTracking().AnyAsync(
            distribution => distribution.CommunityId == communityId && distribution.TargetWorkAreaId == targetWorkAreaId &&
                            distribution.SeasonId == seasonId &&
                            distribution.Kind == kind &&
                            distribution.Status != ParishDistributionStatus.Cancelled,
            cancellationToken);

    public async Task<IReadOnlyList<ParishQuantityByMaterial>> GetIssuedQuantitiesAsync(
        Guid targetWorkAreaId,
        Guid seasonId,
        ParishDistributionKind? kind,
        Guid? purchaseRequestId,
        CancellationToken cancellationToken = default, Guid? communityId = null)
    {
        var query = dbContext.ParishDistributions.AsNoTracking()
            .Where(distribution => distribution.CommunityId == communityId && distribution.TargetWorkAreaId == targetWorkAreaId &&
                                   distribution.SeasonId == seasonId &&
                                   distribution.Status != ParishDistributionStatus.Cancelled);
        if (kind is { } value)
        {
            query = query.Where(distribution => distribution.Kind == value);
        }

        if (purchaseRequestId is { } requestId)
        {
            query = query.Where(distribution => distribution.PurchaseRequestId == requestId);
        }

        return await query
            .SelectMany(distribution => distribution.Items)
            .GroupBy(item => item.MaterialId)
            .Select(group => new ParishQuantityByMaterial(group.Key, group.Sum(item => item.IssuedQuantity)))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ParishQuantityByMaterial>> GetReceivedUsableQuantitiesAsync(
        Guid purchaseRequestId,
        CancellationToken cancellationToken = default, Guid? communityId = null) =>
        await dbContext.ParishDistributions.AsNoTracking()
            .Where(distribution => distribution.CommunityId == communityId && distribution.PurchaseRequestId == purchaseRequestId &&
                                   distribution.Status != ParishDistributionStatus.Cancelled)
            .SelectMany(distribution => distribution.Items)
            .Where(item => item.ReceivedUsableQuantity != null)
            .GroupBy(item => item.MaterialId)
            .Select(group => new ParishQuantityByMaterial(group.Key, group.Sum(item => item.ReceivedUsableQuantity!.Value)))
            .ToListAsync(cancellationToken);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) =>
        dbContext.SaveChangesAsync(cancellationToken);
}

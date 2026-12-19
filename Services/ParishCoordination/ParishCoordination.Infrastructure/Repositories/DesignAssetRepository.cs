using Microsoft.EntityFrameworkCore;
using ParishCoordination.Application.DesignAssets;
using ParishCoordination.Domain.Entities;
using ParishCoordination.Infrastructure.Data;

namespace ParishCoordination.Infrastructure.Repositories;

/// <summary>02/12/2026 (3D giai đoạn C): đọc/ghi catalog mẫu model 3D.</summary>
public sealed class DesignAssetRepository(ParishCoordinationDbContext dbContext) : IDesignAssetRepository
{
    public Task<DesignAsset?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.DesignAssets.FirstOrDefaultAsync(asset => asset.Id == id, cancellationToken);

    public Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken = default) =>
        dbContext.DesignAssets.AnyAsync(asset => asset.Code == code, cancellationToken);

    public async Task<IReadOnlyList<DesignAsset>> ListAsync(
        DesignAssetStatus? status,
        string? category,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.DesignAssets.AsNoTracking();
        if (status.HasValue)
        {
            query = query.Where(asset => asset.Status == status.Value);
        }

        if (!string.IsNullOrWhiteSpace(category))
        {
            var value = category.Trim();
            query = query.Where(asset => asset.Category == value);
        }

        return await query
            .OrderBy(asset => asset.Category)
            .ThenBy(asset => asset.Name)
            .ToListAsync(cancellationToken);
    }

    public void Add(DesignAsset asset) => dbContext.DesignAssets.Add(asset);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) =>
        dbContext.SaveChangesAsync(cancellationToken);
}

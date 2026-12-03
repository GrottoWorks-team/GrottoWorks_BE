using Microsoft.EntityFrameworkCore;
using ParishCoordination.Application.SceneTemplates;
using ParishCoordination.Domain.Entities;
using ParishCoordination.Infrastructure.Data;

namespace ParishCoordination.Infrastructure.Repositories;

/// <summary>03/12/2026: đọc/ghi template công trình dùng chung.</summary>
public sealed class SceneTemplateRepository(ParishCoordinationDbContext dbContext) : ISceneTemplateRepository
{
    public Task<SceneTemplate?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.SceneTemplates.FirstOrDefaultAsync(template => template.Id == id, cancellationToken);

    public async Task<IReadOnlyList<SceneTemplate>> ListAsync(
        SceneTemplateStatus? status,
        Guid? createdByUserId,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.SceneTemplates.AsNoTracking().AsQueryable();
        if (status.HasValue)
        {
            query = query.Where(template => template.Status == status.Value);
        }

        if (createdByUserId.HasValue)
        {
            query = query.Where(template => template.CreatedByUserId == createdByUserId.Value);
        }

        return await query
            .OrderByDescending(template => template.PublishedAt ?? template.CreatedAt)
            .ThenBy(template => template.Name)
            .ToListAsync(cancellationToken);
    }

    public Task<bool> ContentHashExistsAsync(string contentHash, CancellationToken cancellationToken = default) =>
        dbContext.SceneTemplates.AnyAsync(template => template.ContentHash == contentHash, cancellationToken);

    public void Add(SceneTemplate template) => dbContext.SceneTemplates.Add(template);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) =>
        dbContext.SaveChangesAsync(cancellationToken);
}

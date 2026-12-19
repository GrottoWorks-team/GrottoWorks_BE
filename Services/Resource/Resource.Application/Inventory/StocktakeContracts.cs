using Resource.Domain.Catalog;
using Resource.Domain.Inventory;

namespace Resource.Application.Inventory;

/// <summary>One counted material of a stocktake, with the frozen system quantity and the material names for the UI.</summary>
public sealed record StocktakeItemDto(
    Guid Id,
    Guid MaterialId,
    string MaterialCode,
    string MaterialName,
    string Unit,
    decimal SystemQuantity,
    decimal? CountedUsable,
    decimal CountedDamaged,
    decimal CountedLost,
    decimal Variance,
    string? VarianceReason);

/// <summary><c>Stocktake</c>: a physical count (end-of-season snapshot) of a work area or the parish warehouse.</summary>
public sealed record StocktakeDto(
    Guid Id,
    Guid ParishId,
    Guid SeasonId,
    Guid? WorkAreaId,
    string? WorkAreaName,
    StocktakeLocation Location,
    StocktakeStatus Status,
    Guid CountedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset? SubmittedAt,
    Guid? ApprovedBy,
    DateTimeOffset? ApprovedAt,
    Guid? RejectedBy,
    DateTimeOffset? RejectedAt,
    string? RejectionReason,
    string? SelfApprovalReason,
    string? Note,
    IReadOnlyList<StocktakeItemDto> Items,
    long Version)
{
    public static StocktakeDto From(
        Stocktake stocktake,
        IReadOnlyDictionary<Guid, Material> materials,
        string? workAreaName) =>
        new(stocktake.StocktakeId,
            stocktake.ParishId,
            stocktake.SeasonId,
            stocktake.WorkAreaId,
            workAreaName,
            stocktake.Location,
            stocktake.Status,
            stocktake.CountedByUserId,
            stocktake.CreatedAt,
            stocktake.SubmittedAt,
            stocktake.ApprovedByUserId,
            stocktake.ApprovedAt,
            stocktake.RejectedByUserId,
            stocktake.RejectedAt,
            stocktake.RejectionReason,
            stocktake.SelfApprovalReason,
            stocktake.Note,
            stocktake.Items
                .OrderBy(item => materials.TryGetValue(item.MaterialId, out var material) ? material.Name : string.Empty,
                    StringComparer.CurrentCulture)
                .ThenBy(item => item.MaterialId)
                .Select(item => ToItem(item, materials))
                .ToList(),
            stocktake.Version);

    private static StocktakeItemDto ToItem(StocktakeItem item, IReadOnlyDictionary<Guid, Material> materials) =>
        materials.TryGetValue(item.MaterialId, out var material)
            ? new StocktakeItemDto(item.StocktakeItemId, item.MaterialId, material.Code, material.Name, material.Unit,
                item.SystemQuantity, item.CountedUsable, item.CountedDamaged, item.CountedLost, item.Variance, item.VarianceReason)
            : new StocktakeItemDto(item.StocktakeItemId, item.MaterialId, string.Empty, string.Empty, string.Empty,
                item.SystemQuantity, item.CountedUsable, item.CountedDamaged, item.CountedLost, item.Variance, item.VarianceReason);
}

/// <summary>What the query handlers need to page through stocktakes.</summary>
public sealed record StocktakeSearch(
    Guid? ParishId,
    Guid? SeasonId,
    IReadOnlyCollection<Guid>? WorkAreaIds,
    StocktakeStatus? Status,
    int Page,
    int Size);

/// <summary>Store for physical counts (F-RES-22).</summary>
public interface IStocktakeStore
{
    void Add(Stocktake stocktake);

    /// <summary>Tracked, items included.</summary>
    Task<Stocktake?> GetAsync(Guid stocktakeId, CancellationToken cancellationToken = default);

    /// <summary>True when a draft or submitted count already exists for the same location and season.</summary>
    Task<bool> HasOpenAsync(Guid parishId, Guid seasonId, Guid? workAreaId, CancellationToken cancellationToken = default);

    Task<PagedResult<Stocktake>> SearchAsync(StocktakeSearch search, CancellationToken cancellationToken = default);

    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}

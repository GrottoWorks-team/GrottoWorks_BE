using Resource.Domain.Catalog;
using Resource.Domain.Inventory;

namespace Resource.Application.Inventory;

public sealed record ParishReturnItemDto(
    Guid Id,
    Guid MaterialId,
    string MaterialCode,
    string MaterialName,
    string Unit,
    decimal ReturnedQuantity,
    decimal? ReceivedUsableQuantity,
    decimal? ReceivedUnusableQuantity);

/// <summary><c>ParishReturn</c>: unused stock sent from a work area back to the parish warehouse.</summary>
public sealed record ParishReturnDto(
    Guid Id,
    Guid ParishId,
    Guid SeasonId,
    Guid SourceWorkAreaId,
    string SourceWorkAreaName,
    ParishReturnStatus Status,
    Guid IssuedBy,
    DateTimeOffset IssuedAt,
    Guid? ReceivedConfirmedBy,
    DateTimeOffset? ReceivedConfirmedAt,
    string? Note,
    string? CancelReason,
    IReadOnlyList<ParishReturnItemDto> Items,
    long Version, Guid? CommunityId = null)
{
    public static ParishReturnDto From(
        ParishReturn parishReturn,
        IReadOnlyDictionary<Guid, Material> materials,
        string? workAreaName) =>
        new(parishReturn.ParishReturnId,
            parishReturn.ParishId,
            parishReturn.SeasonId,
            parishReturn.SourceWorkAreaId,
            workAreaName ?? string.Empty,
            parishReturn.Status,
            parishReturn.IssuedByUserId,
            parishReturn.IssuedAt,
            parishReturn.ReceivedConfirmedByUserId,
            parishReturn.ReceivedConfirmedAt,
            parishReturn.Note,
            parishReturn.CancelReason,
            parishReturn.Items.Select(item => materials.TryGetValue(item.MaterialId, out var material)
                ? new ParishReturnItemDto(item.ParishReturnItemId, item.MaterialId, material.Code, material.Name, material.Unit,
                    item.ReturnedQuantity, item.ReceivedUsableQuantity, item.ReceivedUnusableQuantity)
                : new ParishReturnItemDto(item.ParishReturnItemId, item.MaterialId, string.Empty, string.Empty, string.Empty,
                    item.ReturnedQuantity, item.ReceivedUsableQuantity, item.ReceivedUnusableQuantity)).ToList(),
            parishReturn.Version, parishReturn.CommunityId);
}

public sealed record ParishReturnSearch(
    Guid ParishId,
    Guid? SeasonId,
    IReadOnlyCollection<Guid>? WorkAreaIds,
    ParishReturnStatus? Status,
    int Page,
    int Size, Guid? CommunityId = null);

/// <summary>Store for returns of unused stock to the parish warehouse (F-RES-23).</summary>
public interface IParishReturnStore
{
    /// <summary>Runs the operation inside one transaction (status change + ledger rows commit together).</summary>
    Task<T> InTransactionAsync<T>(Func<Task<T>> operation, CancellationToken cancellationToken = default);

    /// <summary>Tracked, items included.</summary>
    Task<ParishReturn?> GetAsync(Guid parishReturnId, CancellationToken cancellationToken = default, Guid? communityId = null);

    Task<PagedResult<ParishReturn>> SearchAsync(ParishReturnSearch search, CancellationToken cancellationToken = default);

    void Add(ParishReturn parishReturn);

    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}

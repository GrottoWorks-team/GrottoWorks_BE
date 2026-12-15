using Resource.Application.Abstractions;
using Resource.Domain.Inventory;

namespace Resource.Application.Inventory;

public sealed record ParishQuantityByMaterial(Guid MaterialId, decimal Quantity);

/// <summary>One parish warehouse balance (confirmed available) per material and season.</summary>
public sealed record ParishInventoryBalanceDto(
    Guid MaterialId,
    string MaterialCode,
    string MaterialName,
    string Unit,
    decimal ConfirmedAvailable);

/// <summary>One parish warehouse ledger row as returned to clients.</summary>
public sealed record ParishInventoryTransactionDto(
    Guid Id,
    Guid MaterialId,
    TransactionType TransactionType,
    decimal Quantity,
    DateTimeOffset TransactionDate,
    TransactionReferenceType? ReferenceType,
    Guid? ReferenceId,
    Guid? CreatedByUserId,
    string? Note,
    Guid? CommunityId = null)
{
    public static ParishInventoryTransactionDto From(ParishMaterialTransaction transaction) =>
        new(transaction.ParishMaterialTransactionId, transaction.MaterialId, transaction.Type, transaction.Quantity,
            transaction.TransactionDate, transaction.ReferenceType, transaction.ReferenceId, transaction.CreatedByUserId, transaction.Note, transaction.CommunityId);
}

public sealed record ParishDistributionItemDto(
    Guid Id,
    Guid MaterialId,
    string MaterialCode,
    string MaterialName,
    string Unit,
    decimal IssuedQuantity,
    decimal? ReceivedUsableQuantity,
    decimal? ReceivedUnusableQuantity);

/// <summary><c>ParishDistribution</c>: a two-step hand-down from the parish warehouse to a work area.</summary>
public sealed record ParishDistributionDto(
    Guid Id,
    Guid ParishId,
    Guid SeasonId,
    Guid TargetWorkAreaId,
    string TargetWorkAreaName,
    ParishDistributionStatus Status,
    ParishDistributionOrigin Origin,
    ParishDistributionKind Kind,
    Guid? PurchaseRequestId,
    Guid IssuedBy,
    DateTimeOffset IssuedAt,
    Guid? ReceivedConfirmedBy,
    DateTimeOffset? ReceivedConfirmedAt,
    string? Note,
    string? CancelReason,
    IReadOnlyList<ParishDistributionItemDto> Items,
    long Version, Guid? CommunityId = null);

public sealed record ParishTransactionQuery(
    Guid ParishId,
    Guid SeasonId,
    Guid MaterialId,
    DateTimeOffset? From,
    DateTimeOffset? To,
    int Limit, Guid? CommunityId = null);

public sealed record ParishDistributionSearch(
    Guid ParishId,
    Guid? SeasonId,
    IReadOnlyCollection<Guid>? WorkAreaIds,
    ParishDistributionStatus? Status,
    int Page,
    int Size, Guid? CommunityId = null);

/// <summary>Append-only parish warehouse ledger store (F-RES-21).</summary>
public interface IParishInventoryStore
{
    void Append(ParishMaterialTransaction transaction);

    Task<bool> OpeningStockExistsAsync(Guid parishId, Guid seasonId, Guid materialId, CancellationToken cancellationToken = default, Guid? communityId = null);

    /// <summary>SUM(transaction_quantity) per material of one parish season.</summary>
    Task<IReadOnlyList<ParishQuantityByMaterial>> GetTotalsAsync(
        Guid parishId,
        Guid seasonId,
        Guid? materialId,
        CancellationToken cancellationToken = default, Guid? communityId = null);

    Task<IReadOnlyList<ParishMaterialTransaction>> ListTransactionsAsync(
        ParishTransactionQuery query,
        CancellationToken cancellationToken = default);

    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}

public interface IParishDistributionStore
{
    /// <summary>Runs the operation inside one transaction (status change + ledger rows commit together).</summary>
    Task<T> InTransactionAsync<T>(Func<Task<T>> operation, CancellationToken cancellationToken = default);

    /// <summary>Tracked, items included.</summary>
    Task<ParishDistribution?> GetAsync(Guid distributionId, CancellationToken cancellationToken = default, Guid? communityId = null);

    Task<PagedResult<ParishDistribution>> SearchAsync(ParishDistributionSearch search, CancellationToken cancellationToken = default);

    void Add(ParishDistribution distribution);

    /// <summary>True when a non-cancelled distribution of this kind already exists for the work area in the season.</summary>
    Task<bool> ExistsAsync(
        Guid targetWorkAreaId,
        Guid seasonId,
        ParishDistributionKind kind,
        CancellationToken cancellationToken = default, Guid? communityId = null);

    /// <summary>
    /// Issued quantity per material of the season's non-cancelled distributions, optionally scoped to one kind or one
    /// request — used to cap an initial issue by the estimate and a supplement by the request balance.
    /// </summary>
    Task<IReadOnlyList<ParishQuantityByMaterial>> GetIssuedQuantitiesAsync(
        Guid targetWorkAreaId,
        Guid seasonId,
        ParishDistributionKind? kind,
        Guid? purchaseRequestId,
        CancellationToken cancellationToken = default, Guid? communityId = null);

    /// <summary>Usable quantity the work area confirmed per material for every distribution of one request.</summary>
    Task<IReadOnlyList<ParishQuantityByMaterial>> GetReceivedUsableQuantitiesAsync(
        Guid purchaseRequestId,
        CancellationToken cancellationToken = default, Guid? communityId = null);

    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}

/// <summary>Serialises parish warehouse outflows of one season (advisory transaction lock).</summary>
public interface IParishStockLock
{
    Task<IStockLease> AcquireAsync(Guid parishId, Guid seasonId, CancellationToken cancellationToken = default, Guid? communityId = null);
}

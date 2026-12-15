using BuildingBlocks.Security;
using Resource.Application.Abstractions;
using Resource.Application.Catalog;
using Resource.Application.Scope;
using Resource.Contracts.Events;
using Resource.Domain;
using Resource.Domain.Catalog;
using Resource.Domain.Inventory;

namespace Resource.Application.Inventory;

public sealed record RecordCommunityOpeningStockCommand(
    Guid SeasonId,
    Guid MaterialId,
    decimal Quantity,
    DateTimeOffset? TransactionDate,
    string? Note);

public sealed record ListCommunityInventoryQuery(
    Guid SeasonId,
    Guid? MaterialId,
    int Page,
    int Size,
    Guid? ParishId = null, Guid? CommunityId = null);

public sealed record CommunityMaterialHistoryQuery(
    Guid SeasonId,
    Guid MaterialId,
    DateTimeOffset? From,
    DateTimeOffset? To,
    Guid? ParishId = null, Guid? CommunityId = null);

public sealed record CreateCommunityAdjustmentCommand(
    Guid SeasonId,
    Guid MaterialId,
    AdjustmentKind Kind,
    decimal Quantity,
    DateTimeOffset? TransactionDate,
    string? Reason);

public sealed class RecordCommunityOpeningStockCommandHandler(
    CommunityWarehouseAccess access,
    IMaterialCatalogStore catalog,
    IParishInventoryStore inventory,
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork)
{
    public const int MaxNoteLength = 2000;

    public Task<ParishInventoryTransactionDto> HandleAsync(
        RecordCommunityOpeningStockCommand command,
        CancellationToken cancellationToken = default) =>
        unitOfWork.ExecuteAsync(() => HandleInTransactionAsync(command, cancellationToken), cancellationToken);

    private async Task<ParishInventoryTransactionDto> HandleInTransactionAsync(
        RecordCommunityOpeningStockCommand command,
        CancellationToken cancellationToken)
    {
        var (_, parishId) = await access.RequireWritableSeasonAsync(command.SeasonId, cancellationToken);
        var material = await catalog.GetMaterialAsync(command.MaterialId, cancellationToken)
            ?? throw DomainRuleException.Validation("MATERIAL_UNKNOWN", "The material does not exist.");
        if (material.Status != CatalogStatus.Active)
        {
            throw DomainRuleException.Validation("MATERIAL_INACTIVE", "The material is inactive.");
        }

        var note = string.IsNullOrWhiteSpace(command.Note) ? null : command.Note.Trim();
        if (note is { Length: > MaxNoteLength })
        {
            throw DomainRuleException.Validation("PARISH_OPENING_STOCK_NOTE_TOO_LONG", $"Note must not exceed {MaxNoteLength} characters.");
        }

        var now = DateTimeOffset.UtcNow;
        var transactionDate = command.TransactionDate ?? now;
        if (transactionDate > now.AddMinutes(5))
        {
            throw DomainRuleException.Validation("TRANSACTION_DATE_IN_FUTURE", "Opening stock cannot be dated in the future.");
        }

        if (await inventory.OpeningStockExistsAsync(parishId, command.SeasonId, command.MaterialId, cancellationToken, access.CommunityId))
        {
            throw new DomainRuleException(
                "PARISH_OPENING_STOCK_ALREADY_RECORDED",
                "Opening stock was already recorded for this material in this season. Use a community inventory adjustment.");
        }

        var transaction = ParishMaterialTransaction.Post(
            parishId, command.SeasonId, command.MaterialId, TransactionType.OpeningStock, command.Quantity, transactionDate,
            currentUser.UserId, note, communityId: access.CommunityId);
        inventory.Append(transaction);
        await inventory.SaveChangesAsync(cancellationToken);
        return ParishInventoryTransactionDto.From(transaction);
    }


}

public sealed class ListCommunityInventoryQueryHandler(
    CommunityWarehouseAccess access,
    IParishInventoryStore inventory,
    IMaterialCatalogStore catalog)
{
    public async Task<PagedResult<ParishInventoryBalanceDto>> HandleAsync(
        ListCommunityInventoryQuery query,
        CancellationToken cancellationToken = default)
    {
        var parishId = access.RequireReadParish(query.ParishId);
        var communityId = await access.RequireReadCommunityAsync(query.CommunityId, cancellationToken);
        await access.RequireReadableSeasonAsync(query.SeasonId, parishId, cancellationToken);

        var totals = await inventory.GetTotalsAsync(parishId, query.SeasonId, query.MaterialId, cancellationToken, communityId);
        var materials = (await catalog.GetMaterialsAsync(totals.Select(row => row.MaterialId).Distinct().ToList(), cancellationToken))
            .ToDictionary(material => material.MaterialId);

        var rows = totals
            .Where(row => materials.ContainsKey(row.MaterialId))
            .Select(row =>
            {
                var material = materials[row.MaterialId];
                return new ParishInventoryBalanceDto(material.MaterialId, material.Code, material.Name, material.Unit,
                    Math.Max(0, row.Quantity));
            })
            .OrderBy(row => row.MaterialName, StringComparer.CurrentCulture)
            .ThenBy(row => row.MaterialId)
            .ToList();

        return new PagedResult<ParishInventoryBalanceDto>(
            rows.Skip((query.Page - 1) * query.Size).Take(query.Size).ToList(),
            rows.Count);
    }
}

public sealed class GetCommunityMaterialHistoryQueryHandler(
    CommunityWarehouseAccess access,
    IParishInventoryStore inventory,
    IMaterialCatalogStore catalog)
{
    public const int MaxRows = 500;

    public async Task<IReadOnlyList<ParishInventoryTransactionDto>> HandleAsync(
        CommunityMaterialHistoryQuery query,
        CancellationToken cancellationToken = default)
    {
        if (query.From is { } from && query.To is { } to && from > to)
        {
            throw new DomainRuleException("INVALID_DATE_RANGE", "'from' must not be after 'to'.", DomainErrorKind.BadRequest);
        }

        var parishId = access.RequireReadParish(query.ParishId);
        var communityId = await access.RequireReadCommunityAsync(query.CommunityId, cancellationToken);
        await access.RequireReadableSeasonAsync(query.SeasonId, parishId, cancellationToken);
        _ = await catalog.GetMaterialAsync(query.MaterialId, cancellationToken)
            ?? throw DomainRuleException.NotFound("MATERIAL_NOT_FOUND", "The material does not exist.");

        var transactions = await inventory.ListTransactionsAsync(
            new ParishTransactionQuery(parishId, query.SeasonId, query.MaterialId, query.From, query.To, MaxRows, communityId),
            cancellationToken);
        return transactions.Select(ParishInventoryTransactionDto.From).ToList();
    }
}

public sealed class CreateCommunityAdjustmentCommandHandler(
    CommunityWarehouseAccess access,
    IMaterialCatalogStore catalog,
    IParishInventoryStore inventory,
    IParishStockLock stockLock,
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork)
{
    public const int MaxReasonLength = 500;

    public Task<ParishInventoryTransactionDto> HandleAsync(
        CreateCommunityAdjustmentCommand command,
        CancellationToken cancellationToken = default) =>
        unitOfWork.ExecuteAsync(() => HandleInTransactionAsync(command, cancellationToken), cancellationToken);

    private async Task<ParishInventoryTransactionDto> HandleInTransactionAsync(
        CreateCommunityAdjustmentCommand command,
        CancellationToken cancellationToken)
    {
        var (_, parishId) = await access.RequireWritableSeasonAsync(command.SeasonId, cancellationToken);
        var material = await catalog.GetMaterialAsync(command.MaterialId, cancellationToken)
            ?? throw DomainRuleException.Validation("MATERIAL_UNKNOWN", "The material does not exist.");

        var reason = string.IsNullOrWhiteSpace(command.Reason) ? null : command.Reason.Trim();
        if (reason is null || reason.Length > MaxReasonLength)
        {
            throw DomainRuleException.Validation("ADJUSTMENT_REASON_REQUIRED", $"A reason of at most {MaxReasonLength} characters is required.");
        }

        var now = DateTimeOffset.UtcNow;
        var date = command.TransactionDate ?? now;
        if (date > now.AddMinutes(5))
        {
            throw DomainRuleException.Validation("TRANSACTION_DATE_IN_FUTURE", "An adjustment cannot be dated in the future.");
        }

        var transaction = ParishMaterialTransaction.Post(
            parishId, command.SeasonId, material.MaterialId, ToType(command.Kind), command.Quantity, date, currentUser.UserId, reason,
            TransactionReferenceType.InventoryAdjustment, Guid.NewGuid(), access.CommunityId);

        await using (var lease = await stockLock.AcquireAsync(parishId, command.SeasonId, cancellationToken, access.CommunityId))
        {
            var available = (await inventory.GetTotalsAsync(parishId, command.SeasonId, material.MaterialId, cancellationToken, access.CommunityId))
                .Sum(row => row.Quantity);
            if (command.Quantity > available)
            {
                throw new DomainRuleException(
                    "PARISH_STOCK_INSUFFICIENT",
                    $"Only {available} {material.Unit} of {material.Code} is available in the community warehouse; {command.Quantity} was requested.");
            }

            inventory.Append(transaction);
            await inventory.SaveChangesAsync(cancellationToken);
            await lease.CommitAsync(cancellationToken);
        }

        return ParishInventoryTransactionDto.From(transaction);
    }

    private static TransactionType ToType(AdjustmentKind kind) => kind switch
    {
        AdjustmentKind.Damaged => TransactionType.AdjustmentDamaged,
        AdjustmentKind.Lost => TransactionType.AdjustmentLost,
        _ => TransactionType.AdjustmentDisposed
    };
}

public sealed record RecordCommunityReceiptCommand(Guid SeasonId, Guid MaterialId, decimal Quantity, DateTimeOffset? TransactionDate, string? Note);

public sealed class RecordCommunityReceiptCommandHandler(
    CommunityWarehouseAccess access,
    IMaterialCatalogStore catalog,
    IParishInventoryStore inventory,
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork)
{
    public const int MaxNoteLength = 2000;

    public Task<ParishInventoryTransactionDto> HandleAsync(
        RecordCommunityReceiptCommand command,
        CancellationToken cancellationToken = default) =>
        unitOfWork.ExecuteAsync(() => HandleInTransactionAsync(command, cancellationToken), cancellationToken);

    private async Task<ParishInventoryTransactionDto> HandleInTransactionAsync(
        RecordCommunityReceiptCommand command,
        CancellationToken cancellationToken)
    {
        var (_, parishId) = await access.RequireWritableSeasonAsync(command.SeasonId, cancellationToken);
        var material = await catalog.GetMaterialAsync(command.MaterialId, cancellationToken)
            ?? throw DomainRuleException.Validation("MATERIAL_UNKNOWN", "The material does not exist.");
        if (material.Status != CatalogStatus.Active)
        {
            throw DomainRuleException.Validation("MATERIAL_INACTIVE", "The material is inactive.");
        }

        var note = string.IsNullOrWhiteSpace(command.Note) ? null : command.Note.Trim();
        if (note is { Length: > MaxNoteLength })
        {
            throw DomainRuleException.Validation("PARISH_OPENING_STOCK_NOTE_TOO_LONG", $"Note must not exceed {MaxNoteLength} characters.");
        }

        var now = DateTimeOffset.UtcNow;
        var transactionDate = command.TransactionDate ?? now;
        if (transactionDate > now.AddMinutes(5))
        {
            throw DomainRuleException.Validation("TRANSACTION_DATE_IN_FUTURE", "Opening stock cannot be dated in the future.");
        }

        var transaction = ParishMaterialTransaction.Post(
            parishId, command.SeasonId, command.MaterialId, TransactionType.DonationReceipt, command.Quantity, transactionDate,
            currentUser.UserId, note, TransactionReferenceType.InventoryAdjustment, Guid.NewGuid(), access.CommunityId);
        inventory.Append(transaction);
        await inventory.SaveChangesAsync(cancellationToken);
        return ParishInventoryTransactionDto.From(transaction);
    }


}


using Reporting.Domain.Finance;

namespace Reporting.Application.Finance;

/// <summary>One ledger row as the API and the UI show it.</summary>
public sealed record FundTransactionDto(
    Guid Id,
    Guid ParishId,
    Guid SeasonId,
    string Kind,
    string Category,
    decimal Amount,
    DateOnly OccurredOn,
    Guid PaidByUserId,
    string? CounterpartyName,
    string? ReceiptReference,
    string Description,
    Guid CreatedByUserId,
    DateTimeOffset CreatedAt,
    bool IsVoided,
    DateTimeOffset? VoidedAt,
    string? VoidReason,
    long Version)
{
    public static FundTransactionDto From(FundTransaction transaction) =>
        new(transaction.FundTransactionId,
            transaction.ParishId,
            transaction.SeasonId,
            transaction.Kind == FundTransactionKind.Income ? "INCOME" : "EXPENSE",
            transaction.Category.ToString().ToUpperInvariant(),
            transaction.Amount,
            transaction.OccurredOn,
            transaction.PaidByUserId,
            transaction.CounterpartyName,
            transaction.ReceiptReference,
            transaction.Description,
            transaction.CreatedByUserId,
            transaction.CreatedAt,
            transaction.IsVoided,
            transaction.VoidedAt,
            transaction.VoidReason,
            transaction.Version);
}

/// <summary>Opening/income/expense/balance of one season's fund — voided rows never count.</summary>
public sealed record FundLedgerSummaryDto(
    decimal Income,
    decimal Expense,
    decimal Balance,
    int Entries,
    int VoidedEntries);

/// <summary>Filter of the ledger list (dates are parish calendar days).</summary>
public sealed record FundLedgerQuery(
    Guid SeasonId,
    DateOnly? From = null,
    DateOnly? To = null,
    FundTransactionKind? Kind = null,
    int Page = 1,
    int Size = 20);

public interface IFundLedgerStore
{
    Task<(IReadOnlyList<FundTransaction> Items, int TotalItems)> ListAsync(
        Guid parishId,
        Guid seasonId,
        DateOnly? from,
        DateOnly? to,
        FundTransactionKind? kind,
        int page,
        int size,
        CancellationToken cancellationToken = default);

    Task<(decimal Income, decimal Expense, int Entries, int VoidedEntries)> SumAsync(
        Guid parishId,
        Guid seasonId,
        CancellationToken cancellationToken = default);

    Task<FundTransaction?> GetAsync(Guid fundTransactionId, CancellationToken cancellationToken = default);

    void Add(FundTransaction transaction);

    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}

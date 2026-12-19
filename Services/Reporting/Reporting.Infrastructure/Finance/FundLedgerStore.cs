using Microsoft.EntityFrameworkCore;
using Reporting.Application.Finance;
using Reporting.Domain.Finance;
using Reporting.Infrastructure.Data;

namespace Reporting.Infrastructure.Finance;

public sealed class FundLedgerStore(ReportingDbContext dbContext) : IFundLedgerStore
{
    public async Task<(IReadOnlyList<FundTransaction> Items, int TotalItems)> ListAsync(
        Guid parishId,
        Guid seasonId,
        DateOnly? from,
        DateOnly? to,
        FundTransactionKind? kind,
        int page,
        int size,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.FundTransactions
            .AsNoTracking()
            .Where(transaction => transaction.ParishId == parishId && transaction.SeasonId == seasonId);

        if (from is { } start)
        {
            query = query.Where(transaction => transaction.OccurredOn >= start);
        }

        if (to is { } end)
        {
            query = query.Where(transaction => transaction.OccurredOn <= end);
        }

        if (kind is { } wanted)
        {
            query = query.Where(transaction => transaction.Kind == wanted);
        }

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(transaction => transaction.OccurredOn)
            .ThenByDescending(transaction => transaction.CreatedAt)
            .Skip((page - 1) * size)
            .Take(size)
            .ToListAsync(cancellationToken);

        return (items, total);
    }

    public async Task<(decimal Income, decimal Expense, int Entries, int VoidedEntries)> SumAsync(
        Guid parishId,
        Guid seasonId,
        CancellationToken cancellationToken = default)
    {
        // Voided rows stay in the book (audit trail) but never count towards the balance.
        var rows = await dbContext.FundTransactions
            .AsNoTracking()
            .Where(transaction => transaction.ParishId == parishId && transaction.SeasonId == seasonId)
            .Select(transaction => new { transaction.Kind, transaction.Amount, transaction.VoidedAt })
            .ToListAsync(cancellationToken);

        var live = rows.Where(row => row.VoidedAt is null).ToList();
        var income = live.Where(row => row.Kind == FundTransactionKind.Income).Sum(row => row.Amount);
        var expense = live.Where(row => row.Kind == FundTransactionKind.Expense).Sum(row => row.Amount);
        return (income, expense, live.Count, rows.Count - live.Count);
    }

    public Task<FundTransaction?> GetAsync(Guid fundTransactionId, CancellationToken cancellationToken = default) =>
        dbContext.FundTransactions.SingleOrDefaultAsync(
            transaction => transaction.FundTransactionId == fundTransactionId,
            cancellationToken);

    public void Add(FundTransaction transaction) => dbContext.FundTransactions.Add(transaction);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) =>
        dbContext.SaveChangesAsync(cancellationToken);
}

using BuildingBlocks.Security;
using Reporting.Application.Recognition;
using Reporting.Application.Scope;
using Reporting.Domain;
using Reporting.Domain.Finance;
using Reporting.Domain.Scope;

namespace Reporting.Application.Finance;

public sealed record RecordFundTransactionCommand(
    Guid SeasonId,
    string Kind,
    string Category,
    decimal Amount,
    DateOnly OccurredOn,
    Guid PaidByUserId,
    string? CounterpartyName,
    string? ReceiptReference,
    string Description);

public sealed record VoidFundTransactionCommand(Guid SeasonId, Guid FundTransactionId, string Reason);

/// <summary>Common role/season checks for the fund ledger (P1-5).</summary>
internal static class FundLedgerAccess
{
    private static readonly string[] Readers =
        [GrottoWorksRoles.Parish, GrottoWorksRoles.Leader, GrottoWorksRoles.MaterialOfficer];

    /// <summary>Only the parish committee keeps the cash book; leaders and material officers may read it.</summary>
    public static void RequireWriter(ICurrentUser currentUser)
    {
        if (currentUser.Role != GrottoWorksRoles.Parish)
        {
            throw DomainRuleException.Forbidden(
                "FUND_LEDGER_DENIED",
                "Only the parish committee can record or void a fund transaction.");
        }
    }

    public static void RequireReader(ICurrentUser currentUser)
    {
        if (!Readers.Contains(currentUser.Role))
        {
            throw DomainRuleException.Forbidden(
                "FUND_LEDGER_DENIED",
                "Your role cannot read the parish fund ledger.");
        }
    }

    public static Guid RequireParish(ICurrentUser currentUser) =>
        currentUser.ParishId
        ?? throw DomainRuleException.Forbidden("PARISH_SCOPE_REQUIRED", "Your account is not attached to a parish.");

    /// <summary>
    /// A season must exist in scope, must not be archived (read-only everywhere) and must not have a published
    /// statement — publishing freezes the numbers, so the ledger cannot move afterwards.
    /// </summary>
    public static async Task<SeasonScope> RequireOpenSeasonAsync(
        IWorkAreaScopeStore scopes,
        IFinanceStatementStore statements,
        Guid parishId,
        Guid seasonId,
        CancellationToken cancellationToken)
    {
        var season = await scopes.GetSeasonAsync(seasonId, cancellationToken);
        if (season is null)
        {
            throw DomainRuleException.NotFound(
                "SEASON_NOT_FOUND",
                "The season does not exist or is outside your parish.");
        }

        if (season.Status == SeasonStatus.Archived)
        {
            throw new DomainRuleException(
                "SEASON_ARCHIVED",
                "The season is archived: the fund ledger is read-only.",
                DomainErrorKind.Conflict);
        }

        var statement = await statements.GetAsync(parishId, seasonId, cancellationToken);
        if (statement?.Status == FinanceStatementStatus.Published)
        {
            throw new DomainRuleException(
                "FINANCE_STATEMENT_PUBLISHED",
                "The money statement is published: the fund ledger is frozen.",
                DomainErrorKind.Conflict);
        }

        return season;
    }
}

/// <summary>P1-5 <c>recordFundTransaction</c> (PARISH): add one income/expense to the cash book.</summary>
public sealed class RecordFundTransactionCommandHandler(
    IFundLedgerStore ledger,
    IFinanceStatementStore statements,
    IWorkAreaScopeStore scopes,
    ICurrentUser currentUser)
{
    public async Task<FundTransactionDto> HandleAsync(
        RecordFundTransactionCommand command,
        CancellationToken cancellationToken = default)
    {
        FundLedgerAccess.RequireWriter(currentUser);
        var parishId = FundLedgerAccess.RequireParish(currentUser);
        await FundLedgerAccess.RequireOpenSeasonAsync(scopes, statements, parishId, command.SeasonId, cancellationToken);

        var kind = ParseKind(command.Kind);
        var category = ParseCategory(command.Category);
        var now = DateTimeOffset.UtcNow;

        FundTransaction transaction;
        try
        {
            transaction = FundTransaction.Create(
                parishId,
                command.SeasonId,
                kind,
                category,
                command.Amount,
                command.OccurredOn,
                command.PaidByUserId,
                command.CounterpartyName,
                command.ReceiptReference,
                command.Description,
                currentUser.UserId,
                now,
                ParishClock.Today(now));
        }
        catch (InvalidOperationException exception)
        {
            throw DomainRuleException.Validation("FUND_TRANSACTION_INVALID", exception.Message);
        }

        ledger.Add(transaction);
        await ledger.SaveChangesAsync(cancellationToken);
        return FundTransactionDto.From(transaction);
    }

    private static FundTransactionKind ParseKind(string value)
    {
        var normalized = value?.Trim().ToUpperInvariant();
        if (normalized == "INCOME")
        {
            return FundTransactionKind.Income;
        }

        if (normalized == "EXPENSE")
        {
            return FundTransactionKind.Expense;
        }

        throw DomainRuleException.Validation(
            "FUND_TRANSACTION_KIND_INVALID",
            "kind must be INCOME or EXPENSE.");
    }

    private static FundTransactionCategory ParseCategory(string value)
    {
        var normalized = value?.Trim().ToUpperInvariant();
        return normalized switch
        {
            "DONATION" => FundTransactionCategory.Donation,
            "PURCHASE" => FundTransactionCategory.Purchase,
            "REFUND" => FundTransactionCategory.Refund,
            "OTHER" => FundTransactionCategory.Other,
            _ => throw DomainRuleException.Validation(
                "FUND_TRANSACTION_CATEGORY_INVALID",
                "category must be DONATION, PURCHASE, REFUND or OTHER.")
        };
    }
}

/// <summary>P1-5 <c>voidFundTransaction</c> (PARISH): strike a wrong row out with a reason (never delete).</summary>
public sealed class VoidFundTransactionCommandHandler(
    IFundLedgerStore ledger,
    IFinanceStatementStore statements,
    IWorkAreaScopeStore scopes,
    ICurrentUser currentUser)
{
    public async Task<FundTransactionDto> HandleAsync(
        VoidFundTransactionCommand command,
        CancellationToken cancellationToken = default)
    {
        FundLedgerAccess.RequireWriter(currentUser);
        var parishId = FundLedgerAccess.RequireParish(currentUser);
        await FundLedgerAccess.RequireOpenSeasonAsync(scopes, statements, parishId, command.SeasonId, cancellationToken);

        var transaction = await ledger.GetAsync(command.FundTransactionId, cancellationToken);
        if (transaction is null ||
            transaction.SeasonId != command.SeasonId ||
            transaction.ParishId != parishId)
        {
            throw DomainRuleException.NotFound(
                "FUND_TRANSACTION_NOT_FOUND",
                "The fund transaction does not exist in this season.");
        }

        try
        {
            transaction.Void(currentUser.UserId, command.Reason, DateTimeOffset.UtcNow);
        }
        catch (InvalidOperationException exception)
        {
            throw new DomainRuleException("FUND_TRANSACTION_NOT_VOIDABLE", exception.Message, DomainErrorKind.Conflict);
        }

        await ledger.SaveChangesAsync(cancellationToken);
        return FundTransactionDto.From(transaction);
    }
}

/// <summary>P1-5 <c>listFundTransactions</c>: one page of the season cash book (newest first).</summary>
public sealed class ListFundLedgerQueryHandler(IFundLedgerStore ledger, ICurrentUser currentUser)
{
    public async Task<(IReadOnlyList<FundTransactionDto> Items, int TotalItems)> HandleAsync(
        FundLedgerQuery query,
        CancellationToken cancellationToken = default)
    {
        FundLedgerAccess.RequireReader(currentUser);
        var parishId = FundLedgerAccess.RequireParish(currentUser);
        var (items, total) = await ledger.ListAsync(
            parishId, query.SeasonId, query.From, query.To, query.Kind,
            query.Page, query.Size, cancellationToken);
        return (items.Select(FundTransactionDto.From).ToList(), total);
    }
}

/// <summary>P1-5 <c>getFundLedgerSummary</c>: income − expense = balance of the season fund.</summary>
public sealed class GetFundLedgerSummaryQueryHandler(IFundLedgerStore ledger, ICurrentUser currentUser)
{
    public async Task<FundLedgerSummaryDto> HandleAsync(Guid seasonId, CancellationToken cancellationToken = default)
    {
        FundLedgerAccess.RequireReader(currentUser);
        var parishId = FundLedgerAccess.RequireParish(currentUser);
        var (income, expense, entries, voided) = await ledger.SumAsync(parishId, seasonId, cancellationToken);
        return new FundLedgerSummaryDto(income, expense, income - expense, entries, voided);
    }
}

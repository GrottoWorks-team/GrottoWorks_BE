namespace Reporting.Domain.Finance;

/// <summary><c>season_finance_statement.statement_status</c>: a draft can still change; a published one is frozen.</summary>
public enum FinanceStatementStatus
{
    Draft,
    Published
}

/// <summary>
/// <c>season_finance_statement</c> (F-RPT-07, decision 26/11 "công bố chi thu"): the parish's money statement of one
/// season — what was received (donations) and what was spent (approved purchases, self-purchases, parish purchases) at
/// the moment the committee froze it. Publishing keeps the figures forever, so later corrections to donations or
/// purchases never rewrite a statement the parish already announced.
/// </summary>
public sealed class SeasonFinanceStatement
{
    public const int MaxNoteLength = 1000;

    private SeasonFinanceStatement()
    {
    }

    public static SeasonFinanceStatement Create(
        Guid parishId,
        Guid seasonId,
        decimal moneyIn,
        decimal purchaseCost,
        decimal selfPurchaseCost,
        decimal parishPurchaseCost,
        decimal fundIncome,
        decimal fundExpense,
        string linesJson,
        string? note,
        Guid createdByUserId,
        DateTimeOffset now)
    {
        if (parishId == Guid.Empty || seasonId == Guid.Empty)
        {
            throw new InvalidOperationException("Parish and season are required for a finance statement.");
        }

        var statement = new SeasonFinanceStatement
        {
            SeasonFinanceStatementId = Guid.NewGuid(),
            ParishId = parishId,
            SeasonId = seasonId,
            Status = FinanceStatementStatus.Draft,
            CreatedByUserId = createdByUserId,
            CreatedAt = now.ToUniversalTime()
        };
        statement.SetFigures(moneyIn, purchaseCost, selfPurchaseCost, parishPurchaseCost, fundIncome, fundExpense, linesJson, note, createdByUserId, now);
        return statement;
    }

    public Guid SeasonFinanceStatementId { get; private set; }

    public Guid ParishId { get; private set; }

    public Guid SeasonId { get; private set; }

    public FinanceStatementStatus Status { get; private set; }

    public decimal MoneyIn { get; private set; }

    public decimal PurchaseCost { get; private set; }

    public decimal SelfPurchaseCost { get; private set; }

    public decimal ParishPurchaseCost { get; private set; }

    public decimal NetAmount { get; private set; }

    /// <summary>P1-5: money actually paid into the fund (from the cash book), frozen with the statement.</summary>
    public decimal FundIncome { get; private set; }

    /// <summary>P1-5: money actually paid out of the fund (from the cash book), frozen with the statement.</summary>
    public decimal FundExpense { get; private set; }

    /// <summary>P1-5: what the parish really has left (fund income − fund expense), not the delivery-based net.</summary>
    public decimal FundBalance { get; private set; }

    /// <summary>Snapshot of the statement lines (JSON array of key/amount/note) as announced.</summary>
    public string LinesJson { get; private set; } = "[]";

    public string? Note { get; private set; }

    public Guid CreatedByUserId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? UpdatedByUserId { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public Guid? PublishedByUserId { get; private set; }

    public DateTimeOffset? PublishedAt { get; private set; }

    /// <summary>Optimistic concurrency token mapped to PostgreSQL <c>xmin</c>.</summary>
    public uint Version { get; private set; }

    /// <summary>Only a draft can be re-frozen; a published statement is immutable.</summary>
    public void UpdateDraft(
        decimal moneyIn,
        decimal purchaseCost,
        decimal selfPurchaseCost,
        decimal parishPurchaseCost,
        decimal fundIncome,
        decimal fundExpense,
        string linesJson,
        string? note,
        Guid updatedByUserId,
        DateTimeOffset now)
    {
        if (Status == FinanceStatementStatus.Published)
        {
            throw new InvalidOperationException("A published finance statement cannot be changed.");
        }

        SetFigures(moneyIn, purchaseCost, selfPurchaseCost, parishPurchaseCost, fundIncome, fundExpense, linesJson, note, updatedByUserId, now);
    }

    public void Publish(Guid publishedByUserId, DateTimeOffset now)
    {
        if (Status == FinanceStatementStatus.Published)
        {
            throw new InvalidOperationException("The finance statement was already published.");
        }

        Status = FinanceStatementStatus.Published;
        PublishedByUserId = publishedByUserId;
        PublishedAt = now.ToUniversalTime();
        UpdatedByUserId = publishedByUserId;
        UpdatedAt = now.ToUniversalTime();
    }

    private void SetFigures(
        decimal moneyIn,
        decimal purchaseCost,
        decimal selfPurchaseCost,
        decimal parishPurchaseCost,
        decimal fundIncome,
        decimal fundExpense,
        string linesJson,
        string? note,
        Guid userId,
        DateTimeOffset now)
    {
        MoneyIn = Amount(moneyIn, nameof(moneyIn));
        PurchaseCost = Amount(purchaseCost, nameof(purchaseCost));
        SelfPurchaseCost = Amount(selfPurchaseCost, nameof(selfPurchaseCost));
        ParishPurchaseCost = Amount(parishPurchaseCost, nameof(parishPurchaseCost));
        FundIncome = Amount(fundIncome, nameof(fundIncome));
        FundExpense = Amount(fundExpense, nameof(fundExpense));
        FundBalance = FundIncome - FundExpense;
        NetAmount = MoneyIn - PurchaseCost - SelfPurchaseCost - ParishPurchaseCost;

        LinesJson = string.IsNullOrWhiteSpace(linesJson) ? "[]" : linesJson;
        var cleaned = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (cleaned is { Length: > MaxNoteLength })
        {
            throw new InvalidOperationException($"The note must not exceed {MaxNoteLength} characters.");
        }

        Note = cleaned;
        UpdatedByUserId = userId;
        UpdatedAt = now.ToUniversalTime();
    }

    private static decimal Amount(decimal value, string name)
    {
        if (value < 0 || decimal.Round(value, 2) != value || value > 999_999_999_999.99m)
        {
            throw new InvalidOperationException($"'{name}' must be non-negative with at most 2 decimals.");
        }

        return value;
    }
}

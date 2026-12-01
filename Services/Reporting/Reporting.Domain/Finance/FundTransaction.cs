namespace Reporting.Domain.Finance;

/// <summary><c>fund_transaction.kind</c>: money coming into the parish fund or going out of it.</summary>
public enum FundTransactionKind
{
    Income,
    Expense
}

/// <summary>Free-form bucket used for the statement lines and the ledger filters.</summary>
public enum FundTransactionCategory
{
    Donation,
    Purchase,
    Refund,
    Other
}

/// <summary>
/// <c>fund_transaction</c> (P1-5, 01/12/2026): one movement of the parish fund with the paper trail the treasurer needs
/// — who paid/received, which voucher (số phiếu chi/thu), when, and why. The ledger is append-only: a wrong entry is
/// voided with a reason (never deleted), so the published statement can always be traced back to real vouchers.
/// </summary>
public sealed class FundTransaction
{
    public const decimal MaxAmount = 999_999_999_999.99m;
    public const int MaxDescriptionLength = 500;
    public const int MinDescriptionLength = 3;
    public const int MaxReceiptReferenceLength = 60;
    public const int MinReceiptReferenceLength = 3;
    public const int MaxCounterpartyLength = 200;
    public const int MinVoidReasonLength = 10;
    public const int MaxVoidReasonLength = 300;

    private FundTransaction()
    {
    }

    public static FundTransaction Create(
        Guid parishId,
        Guid seasonId,
        FundTransactionKind kind,
        FundTransactionCategory category,
        decimal amount,
        DateOnly occurredOn,
        Guid paidByUserId,
        string? counterpartyName,
        string? receiptReference,
        string description,
        Guid createdByUserId,
        DateTimeOffset now,
        DateOnly? today = null)
    {
        if (parishId == Guid.Empty || seasonId == Guid.Empty)
        {
            throw new InvalidOperationException("Parish and season are required for a fund transaction.");
        }

        if (paidByUserId == Guid.Empty)
        {
            throw new InvalidOperationException("The member who paid or received the money is required.");
        }

        var reference = Clean(receiptReference);
        if (kind == FundTransactionKind.Expense &&
            (reference is null || reference.Length < MinReceiptReferenceLength))
        {
            throw new InvalidOperationException(
                "An expense needs a voucher reference (số phiếu chi) of at least 3 characters.");
        }

        if (reference is { Length: > MaxReceiptReferenceLength })
        {
            throw new InvalidOperationException($"The voucher reference is longer than {MaxReceiptReferenceLength} characters.");
        }

        var text = Clean(description);
        if (text is null || text.Length < MinDescriptionLength)
        {
            throw new InvalidOperationException(
                $"Describe the transaction in at least {MinDescriptionLength} characters.");
        }

        if (today is { } day && occurredOn > day)
        {
            throw new InvalidOperationException("A fund transaction cannot happen in the future.");
        }

        var counterparty = Clean(counterpartyName);
        if (counterparty is { Length: > MaxCounterpartyLength })
        {
            throw new InvalidOperationException($"The payer/payee name is longer than {MaxCounterpartyLength} characters.");
        }

        return new FundTransaction
        {
            FundTransactionId = Guid.NewGuid(),
            ParishId = parishId,
            SeasonId = seasonId,
            Kind = kind,
            Category = category,
            Amount = Positive(amount),
            OccurredOn = occurredOn,
            PaidByUserId = paidByUserId,
            CounterpartyName = counterparty,
            ReceiptReference = reference,
            Description = text.Length > MaxDescriptionLength ? text[..MaxDescriptionLength] : text,
            CreatedByUserId = createdByUserId,
            CreatedAt = now.ToUniversalTime()
        };
    }

    public Guid FundTransactionId { get; private set; }

    public Guid ParishId { get; private set; }

    public Guid SeasonId { get; private set; }

    public FundTransactionKind Kind { get; private set; }

    public FundTransactionCategory Category { get; private set; }

    public decimal Amount { get; private set; }

    public DateOnly OccurredOn { get; private set; }

    /// <summary>The committee member who actually paid (expense) or received (income) the money.</summary>
    public Guid PaidByUserId { get; private set; }

    /// <summary>Outside person/company (donor, shop, supplier) when the money did not come from/through a member.</summary>
    public string? CounterpartyName { get; private set; }

    /// <summary>Voucher number (số phiếu thu/chi); mandatory for expenses.</summary>
    public string? ReceiptReference { get; private set; }

    public string Description { get; private set; } = string.Empty;

    public Guid CreatedByUserId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? VoidedByUserId { get; private set; }

    public DateTimeOffset? VoidedAt { get; private set; }

    public string? VoidReason { get; private set; }

    public bool IsVoided => VoidedAt is not null;

    /// <summary>Optimistic concurrency token mapped to PostgreSQL <c>xmin</c>.</summary>
    public uint Version { get; private set; }

    /// <summary>Append-only ledger: a wrong row is voided with a reason instead of being deleted.</summary>
    public void Void(Guid voidedByUserId, string reason, DateTimeOffset now)
    {
        if (IsVoided)
        {
            throw new InvalidOperationException("This fund transaction was already voided.");
        }

        var text = Clean(reason);
        if (text is null || text.Length < MinVoidReasonLength)
        {
            throw new InvalidOperationException($"Explain why the entry is voided in at least {MinVoidReasonLength} characters.");
        }

        VoidedByUserId = voidedByUserId;
        VoidedAt = now.ToUniversalTime();
        VoidReason = text.Length > MaxVoidReasonLength ? text[..MaxVoidReasonLength] : text;
    }

    private static decimal Positive(decimal amount)
    {
        if (amount <= 0m)
        {
            throw new InvalidOperationException("The amount must be greater than zero (use the kind for in/out).");
        }

        if (amount > MaxAmount)
        {
            throw new InvalidOperationException("The amount is larger than the ledger allows.");
        }

        return decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
    }

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

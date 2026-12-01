using System.ComponentModel.DataAnnotations;

namespace Reporting.Api.Requests;

/// <summary>P1-5 <c>recordFundTransaction</c>: one movement of the parish cash book.</summary>
public sealed class RecordFundTransactionRequest
{
    /// <summary>INCOME or EXPENSE.</summary>
    [Required(ErrorMessage = "kind is required.")]
    [StringLength(20)]
    public string Kind { get; init; } = string.Empty;

    /// <summary>DONATION, PURCHASE, REFUND or OTHER.</summary>
    [Required(ErrorMessage = "category is required.")]
    [StringLength(20)]
    public string Category { get; init; } = string.Empty;

    [Range(0.01, 999_999_999_999.99, ErrorMessage = "Amount must be greater than zero.")]
    public decimal Amount { get; init; }

    public DateOnly OccurredOn { get; init; }

    public Guid PaidByUserId { get; init; }

    [StringLength(200, ErrorMessage = "Counterparty name must not exceed 200 characters.")]
    public string? CounterpartyName { get; init; }

    /// <summary>Voucher number (số phiếu thu/chi) — mandatory for expenses.</summary>
    [StringLength(60, ErrorMessage = "Voucher reference must not exceed 60 characters.")]
    public string? ReceiptReference { get; init; }

    [Required(ErrorMessage = "description is required.")]
    [StringLength(500, MinimumLength = 3, ErrorMessage = "Description must be 3–500 characters.")]
    public string Description { get; init; } = string.Empty;
}

/// <summary>P1-5 <c>voidFundTransaction</c>: why a wrong ledger row is struck out.</summary>
public sealed class VoidFundTransactionRequest
{
    [Required(ErrorMessage = "reason is required.")]
    [StringLength(300, MinimumLength = 10, ErrorMessage = "Reason must be 10–300 characters.")]
    public string Reason { get; init; } = string.Empty;
}

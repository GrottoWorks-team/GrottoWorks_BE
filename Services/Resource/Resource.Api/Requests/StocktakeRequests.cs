using System.ComponentModel.DataAnnotations;

namespace Resource.Api.Requests;

/// <summary>One counted line: physical quantities (all optional at draft time) and the reason for a variance.</summary>
public sealed class StocktakeCountLineRequest
{
    [Required(ErrorMessage = "Item is required.")]
    public Guid? ItemId { get; init; }

    [Range(0, 9_999_999_999.99, ErrorMessage = "Counted usable quantity cannot be negative.")]
    public decimal? CountedUsable { get; init; }

    [Range(0, 9_999_999_999.99, ErrorMessage = "Counted damaged quantity cannot be negative.")]
    public decimal? CountedDamaged { get; init; }

    [Range(0, 9_999_999_999.99, ErrorMessage = "Counted lost quantity cannot be negative.")]
    public decimal? CountedLost { get; init; }

    [StringLength(500, ErrorMessage = "The variance reason must not exceed 500 characters.")]
    public string? VarianceReason { get; init; }
}

/// <summary>
/// <c>openStocktake</c> (F-RES-22): freezes the ledger balance of a work area (workAreaId) or the parish warehouse
/// (no workAreaId) and starts the physical count.
/// </summary>
public sealed class OpenStocktakeRequest
{
    [Required(ErrorMessage = "Season is required.")]
    public Guid? SeasonId { get; init; }

    public Guid? WorkAreaId { get; init; }

    [StringLength(2000, ErrorMessage = "Note must not exceed 2000 characters.")]
    public string? Note { get; init; }
}

/// <summary><c>updateStocktake</c>: record every counted line of a draft stocktake.</summary>
public sealed class UpdateStocktakeRequest
{
    public long? Version { get; init; }

    [Required(ErrorMessage = "Every counted line is required.")]
    public List<StocktakeCountLineRequest>? Items { get; init; }
}

/// <summary>
/// <c>approveStocktake</c>: when the approver is also the counter (a parish with one committee account), a reason is
/// mandatory and recorded on the statement.
/// </summary>
public sealed class ApproveStocktakeRequest
{
    public long? Version { get; init; }

    [StringLength(500, ErrorMessage = "The self-approval reason must not exceed 500 characters.")]
    public string? SelfApprovalReason { get; init; }
}

/// <summary>P2-4 <c>addStocktakeItem</c>: a material the ledger does not hold (system quantity 0) that physically exists.</summary>
public sealed class AddStocktakeItemRequest
{
    public long? Version { get; init; }

    [Required(ErrorMessage = "Material is required.")]
    public Guid? MaterialId { get; init; }
}

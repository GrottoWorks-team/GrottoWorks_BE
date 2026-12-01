using System.ComponentModel.DataAnnotations;

namespace Resource.Api.Requests;

public sealed class ParishReturnLineRequest
{
    [Required(ErrorMessage = "Material is required.")]
    public Guid? MaterialId { get; init; }

    [Range(0.01, 9_999_999_999.99, ErrorMessage = "Quantity must be greater than zero.")]
    public decimal Quantity { get; init; }
}

/// <summary>
/// <c>createParishReturn</c> (F-RES-23): the material officer of a work area sends unused stock back to the parish
/// warehouse at the end of the season.
/// </summary>
public sealed class CreateParishReturnRequest
{
    [Required(ErrorMessage = "Season is required.")]
    public Guid? SeasonId { get; init; }

    [Required(ErrorMessage = "Source work area is required.")]
    public Guid? SourceWorkAreaId { get; init; }

    [Required(ErrorMessage = "At least one material line is required.")]
    public List<ParishReturnLineRequest>? Items { get; init; }

    [StringLength(2000, ErrorMessage = "Note must not exceed 2000 characters.")]
    public string? Note { get; init; }
}

public sealed class ParishReturnReceiptLineRequest
{
    [Required(ErrorMessage = "Item is required.")]
    public Guid? ItemId { get; init; }

    [Range(0, 9_999_999_999.99, ErrorMessage = "Usable quantity cannot be negative.")]
    public decimal? UsableQuantity { get; init; }

    [Range(0, 9_999_999_999.99, ErrorMessage = "Unusable quantity cannot be negative.")]
    public decimal? UnusableQuantity { get; init; }
}

/// <summary><c>confirmParishReturnReceipt</c>: what the parish warehouse actually received.</summary>
public sealed class ConfirmParishReturnRequest
{
    public long? Version { get; init; }

    [Required(ErrorMessage = "Every returned line is required.")]
    public List<ParishReturnReceiptLineRequest>? Items { get; init; }

    [StringLength(2000, ErrorMessage = "Note must not exceed 2000 characters.")]
    public string? Note { get; init; }
}

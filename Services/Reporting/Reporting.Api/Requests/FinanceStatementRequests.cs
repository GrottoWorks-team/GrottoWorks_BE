using System.ComponentModel.DataAnnotations;

namespace Reporting.Api.Requests;

/// <summary><c>saveFinanceStatementDraft</c>: optional note shown with the announced figures.</summary>
public sealed class SaveFinanceStatementRequest
{
    [StringLength(1000, ErrorMessage = "Note must not exceed 1000 characters.")]
    public string? Note { get; init; }
}

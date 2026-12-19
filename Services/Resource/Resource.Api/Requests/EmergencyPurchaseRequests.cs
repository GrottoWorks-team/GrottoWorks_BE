using System.ComponentModel.DataAnnotations;

namespace Resource.Api.Requests;

/// <summary>One line of a task purchase or reimbursement.</summary>
public sealed class EmergencyPurchaseLineRequest
{
    [Required(ErrorMessage = "Material is required.")]
    public Guid? MaterialId { get; init; }

    [Range(0.01, 999999.99, ErrorMessage = "Quantity must be greater than zero.")]
    public decimal Quantity { get; init; }

    [Range(0, 999999999999.99, ErrorMessage = "Unit price cannot be negative.")]
    public decimal UnitPrice { get; init; }
}

/// <summary>
/// <c>RecordEmergencyPurchase</c>: task purchase details with an invoice; task-scoped total must stay under 500,000 VND.
/// </summary>
public sealed class RecordEmergencyPurchaseRequest
{
    [Required(ErrorMessage = "Name of the person who paid is required.")]
    [StringLength(150, MinimumLength = 1)]
    public string? BuyerName { get; init; }

    [StringLength(150)]
    public string? SupplierName { get; init; }

    public DateOnly? PurchaseDate { get; init; }

    [Required(ErrorMessage = "At least one material line is required.")]
    public List<EmergencyPurchaseLineRequest>? Items { get; init; }

    [Required(ErrorMessage = "Attach at least one invoice photo.")]
    public List<FileReferenceRequest>? Invoices { get; init; }

    [StringLength(500)]
    public string? Note { get; init; }

    /// <summary>
    /// 08/12/2026: người nhận tiền hoàn (trưởng nhóm nhiệm vụ hoặc TNV đã bỏ tiền mua). Chỉ dùng cho
    /// <c>POST /tasks/{taskId}/reimbursements</c> (MO nhập hộ); bỏ trống thì hoàn cho trưởng nhóm của việc.
    /// </summary>
    public Guid? PayeeUserId { get; init; }
}

/// <summary>
/// <c>approveSelfPurchaseReceipt</c> / <c>rejectSelfPurchaseReceipt</c> (02/12/2026, PARISH): quyết định chi cho phiếu
/// mà MO đã nhập từ hoá đơn. Từ chối bắt buộc có lý do.
/// </summary>
public sealed class DecideSelfPurchaseRequest
{
    [StringLength(300)]
    public string? Note { get; init; }
}

using BuildingBlocks.Security;
using Resource.Application.Abstractions;
using Resource.Application.Catalog;
using Resource.Application.Contributions;
using Resource.Application.Files;
using Resource.Application.Scope;
using Resource.Application.Shortages;
using Resource.Contracts.Events;
using Resource.Domain;
using Resource.Domain.Catalog;
using Resource.Domain.Inventory;
using Resource.Domain.Purchases;
using Resource.Domain.Scope;

namespace Resource.Application.Inventory;

public sealed record SelfPurchaseLineDto(
    Guid MaterialId, string MaterialCode, string MaterialName, string Unit, decimal Quantity, decimal UnitPrice, decimal TotalPrice);

/// <summary><c>SelfPurchaseReceiptDto</c>: what the officer recorded, with material names for the UI.</summary>
public sealed record SelfPurchaseReceiptDto(
    Guid Id,
    Guid WorkAreaId,
    Guid SeasonId,
    Guid? TaskId,
    string Source,
    string BuyerName,
    string? SupplierName,
    DateOnly PurchaseDate,
    decimal TotalCost,
    Guid[] InvoiceFileIds,
    string? Note,
    Guid RecordedBy,
    DateTimeOffset CreatedAt,
    IReadOnlyList<SelfPurchaseLineDto> Items,
    SelfPurchaseStatus Status = SelfPurchaseStatus.PendingApproval,
    Guid? PayeeUserId = null,
    Guid? ApprovedBy = null,
    DateTimeOffset? DecidedAt = null,
    string? DecisionNote = null)
{
    public static SelfPurchaseReceiptDto From(SelfPurchaseReceipt receipt, IReadOnlyDictionary<Guid, Material> materials) =>
        new(receipt.SelfPurchaseReceiptId, receipt.WorkAreaId, receipt.SeasonId, receipt.TaskId, receipt.Source,
            receipt.BuyerName, receipt.SupplierName,
            receipt.PurchaseDate, receipt.TotalCost, receipt.InvoiceFileIds, receipt.Note, receipt.RecordedByUserId,
            receipt.CreatedAt,
            receipt.Items.Select(item => materials.TryGetValue(item.MaterialId, out var material)
                ? new SelfPurchaseLineDto(material.MaterialId, material.Code, material.Name, material.Unit, item.Quantity, item.UnitPrice, item.TotalPrice)
                : new SelfPurchaseLineDto(item.MaterialId, string.Empty, string.Empty, string.Empty, item.Quantity, item.UnitPrice, item.TotalPrice)).ToList(),
            receipt.Status, receipt.PayeeUserId, receipt.ApprovedByUserId, receipt.DecidedAt, receipt.DecisionNote);
}

public sealed record CreateSelfPurchaseReceiptCommand(
    Guid WorkAreaId,
    string? BuyerName,
    string? SupplierName,
    DateOnly? PurchaseDate,
    IReadOnlyCollection<SelfPurchaseLineInput> Lines,
    IReadOnlyCollection<Guid> InvoiceFileIds,
    string? Note);

/// <summary>
/// "Vật tư người khác tự mua" (26/11/2026): the material officer of the work area records goods bought outside the
/// purchase-request flow. Invoice photos are mandatory (money control), the total is computed server-side, and each line
/// posts a <c>PURCHASE_DELIVERY</c> ledger row referenced by the self-purchase item so stock and cost stay linked.
/// </summary>
public sealed class CreateSelfPurchaseReceiptCommandHandler(
    WorkAreaAccess access,
    IMaterialCatalogStore catalog,
    ISelfPurchaseStore store,
    IInventoryStore inventory,
    ShortageTracker shortages,
    IFileVerifier files,
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork)
{
    public Task<SelfPurchaseReceiptDto> HandleAsync(CreateSelfPurchaseReceiptCommand command, CancellationToken cancellationToken = default) =>
        unitOfWork.ExecuteAsync(() => HandleInTransactionAsync(command, cancellationToken), cancellationToken);

    private async Task<SelfPurchaseReceiptDto> HandleInTransactionAsync(
        CreateSelfPurchaseReceiptCommand command, CancellationToken cancellationToken)
    {
        var scope = await access.ForMaterialOfficerWriteAsync(command.WorkAreaId, cancellationToken);

        var materials = (await catalog.GetMaterialsAsync(command.Lines.Select(line => line.MaterialId).Distinct().ToList(), cancellationToken))
            .ToDictionary(material => material.MaterialId);
        var missing = command.Lines.FirstOrDefault(line => !materials.ContainsKey(line.MaterialId));
        if (missing is not null)
        {
            throw DomainRuleException.Validation("MATERIAL_UNKNOWN", "The material does not exist.");
        }

        var now = DateTimeOffset.UtcNow;
        var today = ParishClock.Today(now);
        var receipt = SelfPurchaseReceipt.Record(
            scope.WorkAreaId, scope.ParishId, scope.SeasonId, currentUser.UserId,
            command.BuyerName, command.SupplierName, command.PurchaseDate ?? today,
            command.Lines, command.InvoiceFileIds, command.Note, today, now);

        await using var reservation = await files.ReserveAsync(
            receipt.InvoiceFileIds, FilePurposes.PurchaseReceipt, currentUser.UserId, receipt.SelfPurchaseReceiptId, cancellationToken);

        var before = new List<ShortageTracker.Snapshot>();
        foreach (var item in receipt.Items)
        {
            before.Add(await shortages.CaptureAsync(scope, item.MaterialId, cancellationToken));
            inventory.Append(MaterialTransaction.Post(
                scope.WorkAreaId, item.MaterialId, TransactionType.PurchaseDelivery, item.Quantity, now, currentUser.UserId,
                $"Tự mua: {receipt.BuyerName}", TransactionReferenceType.SelfPurchaseItem, item.SelfPurchaseItemId));
        }

        store.Add(receipt);
        await store.SaveChangesAsync(cancellationToken);

        foreach (var snapshot in before)
        {
            await shortages.PublishIfChangedAsync(snapshot, cancellationToken);
        }

        return SelfPurchaseReceiptDto.From(receipt, materials);
    }
}

public sealed record ListSelfPurchaseReceiptsQuery(Guid? WorkAreaId, Guid? SeasonId, Guid? ParishId = null, int Limit = 200);

/// <summary>Reads self-purchase receipts of one work area or one season (PARISH, LEADER, MO of the area).</summary>
public sealed class ListSelfPurchaseReceiptsQueryHandler(
    WorkAreaAccess access,
    ISelfPurchaseStore store,
    IMaterialCatalogStore catalog,
    ICurrentUser currentUser)
{
    public async Task<IReadOnlyList<SelfPurchaseReceiptDto>> HandleAsync(ListSelfPurchaseReceiptsQuery query, CancellationToken cancellationToken = default)
    {
        if (query.WorkAreaId is { } workAreaId)
        {
            await access.ForReadAsync(workAreaId, cancellationToken);
        }
        else if (currentUser.Role is not (BuildingBlocks.Security.GrottoWorksRoles.Parish or BuildingBlocks.Security.GrottoWorksRoles.Admin))
        {
            // Season-wide totals are for the parish committee/admin; a leader or officer only reads their own area.
            throw DomainRuleException.Forbidden("SELF_PURCHASE_SCOPE_REQUIRED", "Pass a work area, or use a parish-level account for season totals.");
        }

        var parishId = access.RequireParish(query.ParishId);
        var limit = Math.Clamp(query.Limit, 1, 500);
        var receipts = await store.ListAsync(parishId, query.WorkAreaId, query.SeasonId, limit, cancellationToken);
        var materials = (await catalog.GetMaterialsAsync(
                receipts.SelectMany(receipt => receipt.Items.Select(item => item.MaterialId)).Distinct().ToList(), cancellationToken))
            .ToDictionary(material => material.MaterialId);
        return receipts.Select(receipt => SelfPurchaseReceiptDto.From(receipt, materials)).ToList();
    }
}

/// <summary>
/// Emergency purchase during a task (26/11/2026, rule change): a volunteer with an ACCEPTED assignment on a running task
/// may buy materials themselves ONLY when the goods cost less than <see cref="SelfPurchaseReceipt.EmergencyPurchaseLimit"/>.
/// The invoice photo is mandatory, the stock enters the work-area ledger immediately, and the receipt is flagged
/// <c>VOLUNTEER_EMERGENCY</c> so the material officer/parish can review it later. Larger shortages never take this path —
/// the material officer raises a supplementary supply request to the parish.
/// </summary>
public sealed record RecordEmergencyPurchaseCommand(
    Guid TaskId,
    string? BuyerName,
    string? SupplierName,
    DateOnly? PurchaseDate,
    IReadOnlyCollection<SelfPurchaseLineInput> Lines,
    IReadOnlyCollection<Guid> InvoiceFileIds,
    string? Note);

public sealed class RecordEmergencyPurchaseCommandHandler(
    WorkAreaAccess access,
    ITaskProjectionStore tasks,
    IMaterialCatalogStore catalog,
    ISelfPurchaseStore store,
    IInventoryStore inventory,
    ShortageTracker shortages,
    IFileVerifier files,
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork)
{
    public Task<SelfPurchaseReceiptDto> HandleAsync(RecordEmergencyPurchaseCommand command, CancellationToken cancellationToken = default) =>
        unitOfWork.ExecuteAsync(() => HandleInTransactionAsync(command, leaderReimbursement: false, cancellationToken), cancellationToken);

    /// <summary>
    /// 02/12/2026: trưởng nhóm nhiệm vụ tự bỏ tiền mua vật tư thiếu, mang hoá đơn về cho MO nhập — cùng bảng nhưng source
    /// <see cref="SelfPurchaseReceipt.SourceTaskLeaderReimbursement"/> và người nhận hoàn tiền là người gửi.
    /// </summary>
    public Task<SelfPurchaseReceiptDto> HandleLeaderReimbursementAsync(
        RecordEmergencyPurchaseCommand command,
        CancellationToken cancellationToken = default) =>
        unitOfWork.ExecuteAsync(() => HandleInTransactionAsync(command, leaderReimbursement: true, cancellationToken), cancellationToken);

    private async Task<SelfPurchaseReceiptDto> HandleInTransactionAsync(
        RecordEmergencyPurchaseCommand command, bool leaderReimbursement, CancellationToken cancellationToken)
    {
        var task = await tasks.GetAsync(command.TaskId, cancellationToken)
            ?? throw DomainRuleException.NotFound("TASK_NOT_FOUND", "The task does not exist.");
        var isAssignee = task.AssigneeUserIds.Contains(currentUser.UserId);
        // 02/12/2026: trưởng nhóm nhiệm vụ (người lập việc) cũng được gửi hoá đơn hoàn tiền, không bắt buộc là người nhận việc.
        var isTaskLeader = leaderReimbursement && task.CreatedByUserId == currentUser.UserId;
        if (!isAssignee && !isTaskLeader)
        {
            throw DomainRuleException.Forbidden("EMERGENCY_PURCHASE_NOT_ASSIGNEE",
                "Only a volunteer assigned to this task or its leader can record this purchase.");
        }

        if (task.Status != ProjectedTaskStatus.InProgress)
        {
            throw new DomainRuleException("TASK_INVALID_STATE",
                "An emergency purchase can only be recorded while the task is in progress.");
        }

        var scope = await access.ForReadAsync(task.WorkAreaId, cancellationToken);
        WorkAreaAccess.EnsureWritable(scope);

        var materials = (await catalog.GetMaterialsAsync(command.Lines.Select(line => line.MaterialId).Distinct().ToList(), cancellationToken))
            .ToDictionary(material => material.MaterialId);
        if (command.Lines.FirstOrDefault(line => !materials.ContainsKey(line.MaterialId)) is not null)
        {
            throw DomainRuleException.Validation("MATERIAL_UNKNOWN", "The material does not exist.");
        }

        var draftTotal = command.Lines.Sum(line => line.Quantity * line.UnitPrice);
        if (draftTotal >= SelfPurchaseReceipt.EmergencyPurchaseLimit)
        {
            throw DomainRuleException.Validation("EMERGENCY_PURCHASE_LIMIT",
                $"An emergency purchase during a task must stay under {SelfPurchaseReceipt.EmergencyPurchaseLimit:N0} VND; " +
                "ask the material officer for a supplementary supply instead.");
        }

        var now = DateTimeOffset.UtcNow;
        var today = ParishClock.Today(now);
        var receipt = SelfPurchaseReceipt.Record(
            scope.WorkAreaId, scope.ParishId, scope.SeasonId, currentUser.UserId,
            command.BuyerName, command.SupplierName, command.PurchaseDate ?? today,
            command.Lines, command.InvoiceFileIds, command.Note, today, now,
            task.TaskId, leaderReimbursement ? SelfPurchaseReceipt.SourceTaskLeaderReimbursement : SelfPurchaseReceipt.SourceVolunteerEmergency,
            currentUser.UserId);

        await using var reservation = await files.ReserveAsync(
            receipt.InvoiceFileIds, FilePurposes.PurchaseReceipt, currentUser.UserId, receipt.SelfPurchaseReceiptId, cancellationToken);

        var before = new List<ShortageTracker.Snapshot>();
        foreach (var item in receipt.Items)
        {
            before.Add(await shortages.CaptureAsync(scope, item.MaterialId, cancellationToken));
            inventory.Append(MaterialTransaction.Post(
                scope.WorkAreaId, item.MaterialId, TransactionType.PurchaseDelivery, item.Quantity, now, currentUser.UserId,
                $"Mua khẩn cấp trong task {task.Name}", TransactionReferenceType.SelfPurchaseItem, item.SelfPurchaseItemId));
        }

        store.Add(receipt);
        await store.SaveChangesAsync(cancellationToken);

        foreach (var snapshot in before)
        {
            await shortages.PublishIfChangedAsync(snapshot, cancellationToken);
        }

        return SelfPurchaseReceiptDto.From(receipt, materials);
    }
}

/// <summary>PARISH duyệt/từ chối chi một phiếu hoàn tiền (02/12/2026).</summary>
public sealed record DecideSelfPurchaseCommand(Guid SelfPurchaseReceiptId, bool Approve, string? Note);

/// <summary>
/// <c>approveSelfPurchaseReceipt</c> / <c>rejectSelfPurchaseReceipt</c> (PARISH): duyệt chi thì phát
/// <c>self_purchase.approved</c> để Reporting ghi bút toán Chi vào sổ quỹ; từ chối thì không có bút toán nào và lý do là
/// bắt buộc. Cùng một người duyệt lại là no-op (idempotent) để client retry an toàn.
/// </summary>
public sealed class DecideSelfPurchaseCommandHandler(
    ParishWarehouseAccess parishAccess,
    ISelfPurchaseStore store,
    IMaterialCatalogStore catalog,
    IIntegrationEventPublisher publisher,
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork)
{
    public Task<SelfPurchaseReceiptDto> HandleAsync(DecideSelfPurchaseCommand command, CancellationToken cancellationToken = default) =>
        unitOfWork.ExecuteAsync(() => HandleInTransactionAsync(command, cancellationToken), cancellationToken);

    private async Task<SelfPurchaseReceiptDto> HandleInTransactionAsync(
        DecideSelfPurchaseCommand command, CancellationToken cancellationToken)
    {
        var parishId = parishAccess.RequireWriteParish();
        var receipt = await store.GetAsync(command.SelfPurchaseReceiptId, cancellationToken)
            ?? throw NotFound();
        if (receipt.ParishId != parishId)
        {
            throw NotFound();
        }

        var now = DateTimeOffset.UtcNow;
        var approvedNow = false;
        if (command.Approve)
        {
            approvedNow = receipt.Approve(currentUser.UserId, command.Note, now);
        }
        else
        {
            receipt.Reject(currentUser.UserId, command.Note, now);
        }

        await store.SaveChangesAsync(cancellationToken);

        if (approvedNow)
        {
            await publisher.PublishAsync(
                SelfPurchaseApproved.EventType,
                SelfPurchaseApproved.Version,
                new SelfPurchaseApproved(
                    receipt.SelfPurchaseReceiptId, receipt.ParishId, receipt.SeasonId, receipt.WorkAreaId, receipt.TaskId,
                    receipt.PayeeUserId ?? receipt.RecordedByUserId, receipt.BuyerName, receipt.TotalCost, "VND",
                    $"SP-{receipt.SelfPurchaseReceiptId.ToString("N")[..10].ToUpperInvariant()}",
                    $"Hoàn tiền vật tư cho {receipt.BuyerName}", currentUser.UserId, receipt.DecidedAt ?? now),
                "self_purchase_receipt",
                receipt.SelfPurchaseReceiptId,
                cancellationToken: cancellationToken);
        }

        var materials = (await catalog.GetMaterialsAsync(
                receipt.Items.Select(item => item.MaterialId).Distinct().ToList(), cancellationToken))
            .ToDictionary(material => material.MaterialId);
        return SelfPurchaseReceiptDto.From(receipt, materials);
    }

    private static DomainRuleException NotFound() =>
        DomainRuleException.NotFound("SELF_PURCHASE_NOT_FOUND", "The self-purchase receipt does not exist.");
}

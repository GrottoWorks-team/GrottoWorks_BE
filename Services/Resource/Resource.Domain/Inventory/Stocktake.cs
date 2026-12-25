namespace Resource.Domain.Inventory;

/// <summary>
/// <c>stocktake.stocktake_status</c> (BA 8.2, v1.3.0 §8.6): a physical count of one location in one season.
/// <c>DRAFT</c> → <c>SUBMITTED</c> → <c>APPROVED</c> | <c>REJECTED</c>. Only an approved stocktake posts
/// ledger adjustments (BR-114).
/// </summary>
public enum StocktakeStatus
{
    Draft,
    Submitted,
    Approved,
    Rejected
}

/// <summary>Where the physical count happens: a work area or the parish central warehouse.</summary>
public enum StocktakeLocation
{
    WorkArea,
    ParishWarehouse
}

/// <summary>One counted line sent by the officer (all quantities in the material's unit).</summary>
public sealed record StocktakeCountInput(
    Guid ItemId,
    decimal? CountedUsable,
    decimal? CountedDamaged,
    decimal? CountedLost,
    string? VarianceReason);

/// <summary>
/// <c>stocktake</c> + <c>stocktake_item</c> (F-RES-22, decision 22/11 "snapshot T0 + đếm, không khoá giao dịch"):
/// the system quantity of every material is frozen when the count opens, so the variance an officer sees is the
/// variance against the ledger of that moment. Approving posts one <c>ADJUSTMENT_SURPLUS</c> (counted more than the
/// ledger) or <c>ADJUSTMENT_LOST</c> (counted less) row per material, referencing the counted item, so the same
/// stocktake can never post twice (ledger unique index).
/// </summary>
public sealed class Stocktake
{
    public const int MaxNoteLength = 2000;
    public const int MaxReasonLength = 500;
    public const int MaxItems = 500;
    public const int MinSelfApprovalReasonLength = 10;

    private readonly List<StocktakeItem> _items = [];

    private Stocktake()
    {
    }

    public static Stocktake Open(
        Guid parishId,
        Guid seasonId,
        Guid? workAreaId,
        StocktakeLocation location,
        IReadOnlyCollection<(Guid MaterialId, decimal SystemQuantity)> snapshot,
        string? note,
        Guid countedByUserId,
        DateTimeOffset now)
    {
        if (parishId == Guid.Empty || seasonId == Guid.Empty)
        {
            throw DomainRuleException.Validation("STOCKTAKE_INVALID", "Parish and season are required.");
        }

        if (location == StocktakeLocation.WorkArea && workAreaId is null)
        {
            throw DomainRuleException.Validation("STOCKTAKE_WORK_AREA_REQUIRED", "A work-area stocktake needs its work area.");
        }

        if (location == StocktakeLocation.ParishWarehouse && workAreaId is not null)
        {
            throw DomainRuleException.Validation("STOCKTAKE_LOCATION_INVALID", "A parish warehouse stocktake has no work area.");
        }

        // An empty parish warehouse still needs an explicit approved count for season closeout.
        if (snapshot.Count == 0 && location != StocktakeLocation.ParishWarehouse)
        {
            throw DomainRuleException.Validation(
                "STOCKTAKE_NOTHING_TO_COUNT",
                "There is no stock recorded for this season, so there is nothing to count.");
        }

        if (snapshot.Count > MaxItems)
        {
            throw DomainRuleException.Validation("STOCKTAKE_TOO_MANY_ITEMS", $"A stocktake holds at most {MaxItems} materials.");
        }

        if (snapshot.Select(line => line.MaterialId).Distinct().Count() != snapshot.Count)
        {
            throw DomainRuleException.Validation("STOCKTAKE_DUPLICATE_MATERIAL", "Each material can appear only once in a stocktake.");
        }

        var cleanedNote = Clean(note, MaxNoteLength, "STOCKTAKE_NOTE_TOO_LONG");
        var stocktake = new Stocktake
        {
            StocktakeId = Guid.NewGuid(),
            ParishId = parishId,
            SeasonId = seasonId,
            WorkAreaId = workAreaId,
            Location = location,
            Status = StocktakeStatus.Draft,
            CountedByUserId = countedByUserId,
            Note = cleanedNote,
            CreatedAt = now.ToUniversalTime()
        };

        foreach (var line in snapshot)
        {
            stocktake._items.Add(StocktakeItem.Open(stocktake.StocktakeId, line.MaterialId, line.SystemQuantity));
        }

        return stocktake;
    }

    public Guid StocktakeId { get; private set; }

    public Guid ParishId { get; private set; }

    public Guid SeasonId { get; private set; }

    /// <summary>Null for the parish warehouse.</summary>
    public Guid? WorkAreaId { get; private set; }

    public StocktakeLocation Location { get; private set; }

    public StocktakeStatus Status { get; private set; }

    public Guid CountedByUserId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? SubmittedAt { get; private set; }

    public Guid? ApprovedByUserId { get; private set; }

    public DateTimeOffset? ApprovedAt { get; private set; }

    public Guid? RejectedByUserId { get; private set; }

    public DateTimeOffset? RejectedAt { get; private set; }

    public string? RejectionReason { get; private set; }

    /// <summary>Why the counter approved their own count (only set when no second committee account could approve).</summary>
    public string? SelfApprovalReason { get; private set; }

    public string? Note { get; private set; }

    /// <summary>Optimistic concurrency token mapped to PostgreSQL <c>xmin</c>.</summary>
    public uint Version { get; private set; }

    public IReadOnlyList<StocktakeItem> Items => _items;

    public void EnsureVersion(long? expected)
    {
        if (expected is { } value && value != Version)
        {
            throw new DomainRuleException(
                "STOCKTAKE_VERSION_MISMATCH",
                "The stocktake was changed by someone else. Reload it and try again.",
                DomainErrorKind.PreconditionFailed);
        }
    }

    /// <summary>Records every counted line; only a draft stocktake can be corrected.</summary>
    public void RecordCounts(IReadOnlyCollection<StocktakeCountInput> counts, DateTimeOffset now)
    {
        EnsureDraft("Only a draft stocktake can record counts.");

        if (counts.Count != _items.Count || counts.Select(line => line.ItemId).Distinct().Count() != _items.Count)
        {
            throw DomainRuleException.Validation(
                "STOCKTAKE_COUNT_ITEMS_MISMATCH",
                "Send every counted line of the stocktake exactly once.");
        }

        foreach (var line in counts)
        {
            var item = _items.FirstOrDefault(candidate => candidate.StocktakeItemId == line.ItemId)
                ?? throw DomainRuleException.Validation(
                    "STOCKTAKE_COUNT_ITEMS_MISMATCH",
                    $"Line {line.ItemId} is not part of this stocktake.");
            item.SetCounts(line.CountedUsable, line.CountedDamaged ?? 0, line.CountedLost ?? 0, line.VarianceReason);
        }

        _ = now;
    }

    /// <summary>
    /// P2-4 (01/12/2026): add a material the ledger does not hold (system quantity 0) so the counter can record stock
    /// that physically exists — the exact “kê khống” case a count must be able to expose. Only while the count is a draft.
    /// </summary>
    public void AddOffBookItem(Guid materialId, DateTimeOffset now)
    {
        EnsureDraft("Only a draft stocktake can add a material.");

        if (materialId == Guid.Empty)
        {
            throw DomainRuleException.Validation("STOCKTAKE_INVALID", "A material is required.");
        }

        if (_items.Any(item => item.MaterialId == materialId))
        {
            throw new DomainRuleException(
                "STOCKTAKE_DUPLICATE_MATERIAL",
                "This material is already part of the stocktake — count it on its existing line.");
        }

        if (_items.Count >= MaxItems)
        {
            throw DomainRuleException.Validation("STOCKTAKE_TOO_MANY_ITEMS", $"A stocktake holds at most {MaxItems} materials.");
        }

        _items.Add(StocktakeItem.Open(StocktakeId, materialId, 0));
        _ = now;
    }

    /// <summary>Sends the count for approval; every line must be counted and every variance explained.</summary>
    public void Submit(DateTimeOffset now)
    {
        EnsureDraft("Only a draft stocktake can be submitted.");
        EnsureCountComplete("submitting");
        Status = StocktakeStatus.Submitted;
        SubmittedAt = now.ToUniversalTime();
    }

    /// <summary>
    /// 07/12/2026 — kho tổng không còn bước "duyệt" của người thứ hai: ban hành giáo **lưu nháp** trong lúc đếm
    /// rồi bấm **lưu thật** (finalize) khi số liệu đã đúng. Finalize khoá số và ghi điều chỉnh sổ kho ngay,
    /// với cùng điều kiện đầy đủ như <see cref="Submit"/>.
    /// </summary>
    public void Finalize(Guid finalizedByUserId, DateTimeOffset now)
    {
        EnsureDraft("Only a draft stocktake can be finalized.");
        EnsureCountComplete("finalizing");
        Status = StocktakeStatus.Approved;
        ApprovedByUserId = finalizedByUserId;
        ApprovedAt = now.ToUniversalTime();
    }

    /// <summary>Mọi dòng phải có số đếm và mọi chênh lệch/hỏng/mất phải có lý do trước khi khoá phiên.</summary>
    private void EnsureCountComplete(string action)
    {
        if (_items.Any(item => item.CountedUsable is null))
        {
            throw DomainRuleException.Validation("STOCKTAKE_COUNT_INCOMPLETE", $"Count every material before {action}.");
        }

        var unexplained = _items.FirstOrDefault(item => item.NeedsReason && string.IsNullOrWhiteSpace(item.VarianceReason));
        if (unexplained is not null)
        {
            throw DomainRuleException.Validation(
                "STOCKTAKE_VARIANCE_REASON_REQUIRED",
                $"Every variance (or damaged/lost quantity) needs a reason before {action}.");
        }
    }

    /// <summary>
    /// PARISH approval. A different person is preferred (segregation of duties), but a parish with only one committee
    /// account may self-approve when an explicit reason is recorded (P1-1 audit, 01/12/2026).
    /// </summary>
    public void Approve(Guid approvedByUserId, string? selfApprovalReason, DateTimeOffset now)
    {
        if (Status != StocktakeStatus.Submitted)
        {
            throw new DomainRuleException("STOCKTAKE_INVALID_STATE", "Only a submitted stocktake can be approved.");
        }

        if (approvedByUserId == CountedByUserId)
        {
            var reason = string.IsNullOrWhiteSpace(selfApprovalReason) ? null : selfApprovalReason.Trim();
            if (reason is null || reason.Length < MinSelfApprovalReasonLength || reason.Length > MaxReasonLength)
            {
                throw new DomainRuleException(
                    "STOCKTAKE_SELF_APPROVAL_REASON_REQUIRED",
                    $"Self-approval needs a reason of {MinSelfApprovalReasonLength}-{MaxReasonLength} characters " +
                    "(record why no second committee member could approve).");
            }

            SelfApprovalReason = reason;
        }

        Status = StocktakeStatus.Approved;
        ApprovedByUserId = approvedByUserId;
        ApprovedAt = now.ToUniversalTime();
    }

    /// <summary>PARISH rejects a submitted count with a reason; a new stocktake has to be opened to correct it.</summary>
    public void Reject(Guid rejectedByUserId, string? reason, DateTimeOffset now)
    {
        if (Status != StocktakeStatus.Submitted)
        {
            throw new DomainRuleException("STOCKTAKE_INVALID_STATE", "Only a submitted stocktake can be rejected.");
        }

        var cleaned = Clean(reason, MaxReasonLength, "STOCKTAKE_REJECTION_REASON_REQUIRED");
        if (cleaned is null)
        {
            throw DomainRuleException.Validation("STOCKTAKE_REJECTION_REASON_REQUIRED", "A rejection reason is required.");
        }

        Status = StocktakeStatus.Rejected;
        RejectedByUserId = rejectedByUserId;
        RejectedAt = now.ToUniversalTime();
        RejectionReason = cleaned;
    }

    private void EnsureDraft(string message)
    {
        if (Status != StocktakeStatus.Draft)
        {
            throw new DomainRuleException("STOCKTAKE_INVALID_STATE", message);
        }
    }

    private static string? Clean(string? value, int maxLength, string code)
    {
        var cleaned = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        if (cleaned is { Length: > 0 } && cleaned.Length > maxLength)
        {
            throw DomainRuleException.Validation(code, $"Text must not exceed {maxLength} characters.");
        }

        return cleaned;
    }
}

/// <summary><c>stocktake_item</c>: the frozen system quantity and the counted quantities of one material.</summary>
public sealed class StocktakeItem
{
    public const int MaxReasonLength = 500;

    private StocktakeItem()
    {
    }

    public static StocktakeItem Open(Guid stocktakeId, Guid materialId, decimal systemQuantity)
    {
        if (materialId == Guid.Empty)
        {
            throw DomainRuleException.Validation("STOCKTAKE_MATERIAL_REQUIRED", "Material is required.");
        }

        if (systemQuantity > Quantity.Max || systemQuantity < -Quantity.Max || decimal.Round(systemQuantity, 2) != systemQuantity)
        {
            throw DomainRuleException.Validation(
                "STOCKTAKE_SYSTEM_QUANTITY_INVALID",
                "The system quantity must have at most 2 decimals.");
        }

        return new StocktakeItem
        {
            StocktakeItemId = Guid.NewGuid(),
            StocktakeId = stocktakeId,
            MaterialId = materialId,
            SystemQuantity = systemQuantity
        };
    }

    public Guid StocktakeItemId { get; private set; }

    public Guid StocktakeId { get; private set; }

    public Guid MaterialId { get; private set; }

    /// <summary>Ledger balance when the stocktake opened (the "ảnh chụp số hệ thống").</summary>
    public decimal SystemQuantity { get; private set; }

    public decimal? CountedUsable { get; private set; }

    public decimal CountedDamaged { get; private set; }

    public decimal CountedLost { get; private set; }

    public string? VarianceReason { get; private set; }

    /// <summary>Counted usable minus the frozen system quantity; zero while the line is not counted yet.</summary>
    public decimal Variance => CountedUsable is { } counted ? counted - SystemQuantity : 0;

    /// <summary>A line needs an explanation when it is short/surplus or when damaged/lost units were counted.</summary>
    public bool NeedsReason => Variance != 0 || CountedDamaged != 0 || CountedLost != 0;

    public void SetCounts(decimal? countedUsable, decimal countedDamaged, decimal countedLost, string? varianceReason)
    {
        CountedUsable = countedUsable is { } usable ? NonNegative(usable, "STOCKTAKE_COUNTED_USABLE_INVALID", "Counted usable quantity") : null;
        CountedDamaged = NonNegative(countedDamaged, "STOCKTAKE_COUNTED_DAMAGED_INVALID", "Counted damaged quantity");
        CountedLost = NonNegative(countedLost, "STOCKTAKE_COUNTED_LOST_INVALID", "Counted lost quantity");

        var cleaned = string.IsNullOrWhiteSpace(varianceReason) ? null : varianceReason.Trim();
        if (cleaned is { Length: > MaxReasonLength })
        {
            throw DomainRuleException.Validation(
                "STOCKTAKE_VARIANCE_REASON_TOO_LONG",
                $"The variance reason must not exceed {MaxReasonLength} characters.");
        }

        VarianceReason = cleaned;
    }

    private static decimal NonNegative(decimal value, string code, string field)
    {
        if (value < 0 || value > Quantity.Max || decimal.Round(value, 2) != value)
        {
            throw DomainRuleException.Validation(code, $"{field} must be between 0 and {Quantity.Max} with at most 2 decimals.");
        }

        return value;
    }
}

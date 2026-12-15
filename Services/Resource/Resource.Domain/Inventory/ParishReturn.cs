namespace Resource.Domain.Inventory;

/// <summary>
/// <c>parish_return.return_status</c> (F-RES-23, BA 8.6 step 2): unused stock of a work area goes back to the parish
/// warehouse. The material officer sends it (stock leaves the area ledger), the parish committee confirms what arrived
/// (usable stock enters the parish ledger). Cancelling before the receipt restores the area stock.
/// </summary>
public enum ParishReturnStatus
{
    InTransit,
    Received,
    Cancelled
}

public sealed record ParishReturnLineInput(Guid MaterialId, decimal Quantity);

public sealed record ParishReturnReceiptLineInput(Guid ItemId, decimal UsableQuantity, decimal UnusableQuantity);

/// <summary>
/// <c>parish_return</c> + <c>parish_return_item</c>: the reverse of a distribution, used at the end of a season to bring
/// unused materials back to the central warehouse instead of leaving them in an area that will be archived.
/// </summary>
public sealed class ParishReturn
{
    public const int MaxItems = 100;
    public const int MaxNoteLength = 2000;
    public const int MaxReasonLength = 500;

    private readonly List<ParishReturnItem> _items = [];

    private ParishReturn()
    {
    }

    public static ParishReturn Issue(
        Guid parishId,
        Guid seasonId,
        Guid sourceWorkAreaId,
        IReadOnlyCollection<ParishReturnLineInput> lines,
        string? note,
        Guid issuedByUserId,
        DateTimeOffset now,
        Guid? communityId = null)
    {
        if (parishId == Guid.Empty || seasonId == Guid.Empty || sourceWorkAreaId == Guid.Empty)
        {
            throw DomainRuleException.Validation("PARISH_RETURN_INVALID", "Parish, season and source work area are required.");
        }

        if (lines.Count == 0)
        {
            throw DomainRuleException.Validation("PARISH_RETURN_ITEMS_REQUIRED", "Return at least one material.");
        }

        if (lines.Count > MaxItems)
        {
            throw DomainRuleException.Validation("PARISH_RETURN_TOO_MANY_ITEMS", $"A return holds at most {MaxItems} materials.");
        }

        if (lines.Select(line => line.MaterialId).Distinct().Count() != lines.Count)
        {
            throw DomainRuleException.Validation("PARISH_RETURN_DUPLICATE_MATERIAL", "Each material can appear only once in a return.");
        }

        var cleaned = Clean(note, MaxNoteLength, "PARISH_RETURN_NOTE_TOO_LONG");
        var parishReturn = new ParishReturn
        {
            ParishReturnId = Guid.NewGuid(),
            ParishId = parishId,
            CommunityId = communityId,
            SeasonId = seasonId,
            SourceWorkAreaId = sourceWorkAreaId,
            Status = ParishReturnStatus.InTransit,
            IssuedByUserId = issuedByUserId,
            IssuedAt = now.ToUniversalTime(),
            Note = cleaned
        };
        foreach (var line in lines)
        {
            parishReturn._items.Add(ParishReturnItem.Create(parishReturn.ParishReturnId, line));
        }

        return parishReturn;
    }

    public Guid ParishReturnId { get; private set; }

    public Guid ParishId { get; private set; }

    public Guid? CommunityId { get; private set; }

    public Guid SeasonId { get; private set; }

    public Guid SourceWorkAreaId { get; private set; }

    public ParishReturnStatus Status { get; private set; }

    public Guid IssuedByUserId { get; private set; }

    public DateTimeOffset IssuedAt { get; private set; }

    public Guid? ReceivedConfirmedByUserId { get; private set; }

    public DateTimeOffset? ReceivedConfirmedAt { get; private set; }

    public string? Note { get; private set; }

    public string? CancelReason { get; private set; }

    /// <summary>Optimistic concurrency token mapped to PostgreSQL <c>xmin</c>.</summary>
    public uint Version { get; private set; }

    public IReadOnlyList<ParishReturnItem> Items => _items;

    public void EnsureVersion(long? expected)
    {
        if (expected is { } value && value != Version)
        {
            throw new DomainRuleException(
                "PARISH_RETURN_VERSION_MISMATCH",
                "The return was changed by someone else. Reload it and try again.",
                DomainErrorKind.PreconditionFailed);
        }
    }

    /// <summary>The parish committee confirms every returned line once: usable quantity enters the warehouse.</summary>
    public void ConfirmReceipt(
        IReadOnlyCollection<ParishReturnReceiptLineInput> lines,
        string? note,
        Guid confirmedByUserId,
        DateTimeOffset now)
    {
        EnsureInTransit("Only an in-transit return can be confirmed.");

        if (lines.Count != _items.Count || lines.Select(line => line.ItemId).Distinct().Count() != _items.Count)
        {
            throw DomainRuleException.Validation("PARISH_RETURN_RECEIPT_ITEMS_MISMATCH", "Confirm every returned line exactly once.");
        }

        foreach (var line in lines)
        {
            var item = _items.FirstOrDefault(candidate => candidate.ParishReturnItemId == line.ItemId)
                ?? throw DomainRuleException.Validation(
                    "PARISH_RETURN_RECEIPT_ITEMS_MISMATCH",
                    $"Line {line.ItemId} is not part of this return.");
            item.SetReceived(line.UsableQuantity, line.UnusableQuantity);
        }

        var cleaned = Clean(note, MaxNoteLength, "PARISH_RETURN_NOTE_TOO_LONG");
        Status = ParishReturnStatus.Received;
        ReceivedConfirmedByUserId = confirmedByUserId;
        ReceivedConfirmedAt = now.ToUniversalTime();
        if (cleaned is not null)
        {
            Note = cleaned;
        }
    }

    /// <summary>Withdraws a return that was not received yet; the caller restores the work-area stock.</summary>
    public void Cancel(string? reason, DateTimeOffset now)
    {
        EnsureInTransit("Only an in-transit return can be cancelled.");
        var cleaned = Clean(reason, MaxReasonLength, "PARISH_RETURN_CANCEL_REASON_REQUIRED");
        if (cleaned is null)
        {
            throw DomainRuleException.Validation("PARISH_RETURN_CANCEL_REASON_REQUIRED", "A cancellation reason is required.");
        }

        Status = ParishReturnStatus.Cancelled;
        CancelReason = cleaned;
        ReceivedConfirmedAt = now.ToUniversalTime();
    }

    private void EnsureInTransit(string message)
    {
        if (Status != ParishReturnStatus.InTransit)
        {
            throw new DomainRuleException("PARISH_RETURN_INVALID_STATE", message);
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

/// <summary><c>parish_return_item</c>: the quantity sent back and what the parish actually received.</summary>
public sealed class ParishReturnItem
{
    private ParishReturnItem()
    {
    }

    public static ParishReturnItem Create(Guid returnId, ParishReturnLineInput line)
    {
        if (line.MaterialId == Guid.Empty)
        {
            throw DomainRuleException.Validation("PARISH_RETURN_MATERIAL_REQUIRED", "Material is required.");
        }

        var quantity = Quantity.Positive(line.Quantity, "PARISH_RETURN_QUANTITY_INVALID");
        return new ParishReturnItem
        {
            ParishReturnItemId = Guid.NewGuid(),
            ParishReturnId = returnId,
            MaterialId = line.MaterialId,
            ReturnedQuantity = quantity
        };
    }

    public Guid ParishReturnItemId { get; private set; }

    public Guid ParishReturnId { get; private set; }

    public Guid MaterialId { get; private set; }

    public decimal ReturnedQuantity { get; private set; }

    public decimal? ReceivedUsableQuantity { get; private set; }

    public decimal? ReceivedUnusableQuantity { get; private set; }

    public void SetReceived(decimal usableQuantity, decimal unusableQuantity)
    {
        if (usableQuantity < 0 || unusableQuantity < 0 ||
            decimal.Round(usableQuantity, 2) != usableQuantity || decimal.Round(unusableQuantity, 2) != unusableQuantity ||
            usableQuantity > Quantity.Max || unusableQuantity > Quantity.Max)
        {
            throw DomainRuleException.Validation(
                "PARISH_RETURN_RECEIPT_QUANTITY_INVALID",
                "Received quantities must be non-negative with at most 2 decimals.");
        }

        if (usableQuantity + unusableQuantity > ReturnedQuantity)
        {
            throw DomainRuleException.Validation(
                "PARISH_RETURN_RECEIPT_EXCEEDS_SENT",
                $"Received {usableQuantity + unusableQuantity} exceeds the {ReturnedQuantity} that were sent back.");
        }

        ReceivedUsableQuantity = usableQuantity;
        ReceivedUnusableQuantity = unusableQuantity;
    }
}

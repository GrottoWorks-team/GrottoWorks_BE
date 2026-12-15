namespace Resource.Domain.Inventory;

/// <summary><c>task_material_report.report_status</c> (ERD v3.6.2, BA 9.9).</summary>
public enum MaterialReportStatus
{
    Submitted,
    Verified,
    RevisionRequired
}

/// <summary>Identifies one material source that must be reconciled after a task.</summary>
public readonly record struct MaterialReportSourceId(Guid? MaterialAllocationItemId, Guid? SelfPurchaseItemId);

/// <summary>What the task leader reports for one allocated or task-purchased material line.</summary>
public sealed record ReportedLineInput(
    Guid? MaterialAllocationItemId,
    decimal Remaining,
    decimal Damaged,
    decimal Lost,
    string? Note,
    Guid? SelfPurchaseItemId = null)
{
    public MaterialReportSourceId SourceId => new(MaterialAllocationItemId, SelfPurchaseItemId);
}

/// <summary>What the officer verifies for one report item.</summary>
public sealed record VerifiedLineInput(Guid ReportItemId, decimal Remaining, decimal Damaged, decimal Lost);

/// <summary>
/// <c>task_material_report</c> (ERD v3.6.2, F-RES-17): after task completion the task leader or assigned volunteer
/// reports, per allocated or task-purchased item, what remains, what was damaged and what was lost. Only the
/// officer's verified values change stock; purchased goods do not enter stock when the receipt is recorded.
/// One report per task; a report sent back for revision is resubmitted in place.
/// </summary>
public sealed class TaskMaterialReport
{
    public const int MaxNoteLength = 2000;
    public const int MaxReasonLength = 500;

    private readonly List<TaskMaterialReportItem> _items = [];

    private TaskMaterialReport()
    {
    }

    public Guid TaskMaterialReportId { get; private set; }

    public Guid TaskId { get; private set; }

    public Guid ReportedBy { get; private set; }

    public Guid? VerifiedBy { get; private set; }

    public MaterialReportStatus Status { get; private set; }

    public string? Note { get; private set; }

    /// <summary>Why the officer sent it back (not in ERD v3.6.2 — extension column, see Resource README).</summary>
    public string? RevisionReason { get; private set; }

    public DateTimeOffset ReportedAt { get; private set; }

    public DateTimeOffset? VerifiedAt { get; private set; }

    /// <summary>Optimistic concurrency token mapped to PostgreSQL <c>xmin</c>.</summary>
    public uint Version { get; private set; }

    public IReadOnlyList<TaskMaterialReportItem> Items => _items;

    /// <param name="allocated">Task materials with their allocated or purchased quantity.</param>
    /// <param name="allowEmpty">
    /// 03/12/2026: a DISMANTLE task with nothing allocated still has to confirm “no recovered materials”; the
    /// TaskExecution approval requires a material report even when the report has zero lines.
    /// </param>
    public static TaskMaterialReport Submit(
        Guid taskId,
        Guid volunteerUserId,
        IReadOnlyDictionary<MaterialReportSourceId, decimal> allocated,
        IReadOnlyCollection<ReportedLineInput> lines,
        string? note,
        DateTimeOffset now,
        bool allowEmpty = false)
    {
        var report = new TaskMaterialReport
        {
            TaskMaterialReportId = Guid.NewGuid(),
            TaskId = taskId,
            Status = MaterialReportStatus.Submitted
        };
        report.Fill(volunteerUserId, allocated, lines, note, now, allowEmpty);
        return report;
    }

    public void EnsureVersion(long? expected)
    {
        if (expected is { } value && value != Version)
        {
            throw new DomainRuleException(
                "MATERIAL_REPORT_VERSION_MISMATCH",
                "The material report was changed by someone else. Reload it and try again.",
                DomainErrorKind.PreconditionFailed);
        }
    }

    /// <summary>Resubmission after REVISION_REQUIRED: the lines are replaced, the report waits for verification again.</summary>
    public void Resubmit(
        Guid volunteerUserId,
        IReadOnlyDictionary<MaterialReportSourceId, decimal> allocated,
        IReadOnlyCollection<ReportedLineInput> lines,
        string? note,
        DateTimeOffset now,
        bool allowEmpty = false)
    {
        if (Status != MaterialReportStatus.RevisionRequired)
        {
            throw new DomainRuleException("MATERIAL_REPORT_ALREADY_SUBMITTED", "This task already has a material report waiting or verified.");
        }

        Status = MaterialReportStatus.Submitted;
        Fill(volunteerUserId, allocated, lines, note, now, allowEmpty);
    }

    /// <summary>The officer enters verified values for every item (BR-47, BR-48).</summary>
    public void Verify(Guid officerUserId, IReadOnlyCollection<VerifiedLineInput> lines, DateTimeOffset now)
    {
        EnsureSubmitted();
        if (lines.Count != _items.Count || lines.Select(line => line.ReportItemId).Distinct().Count() != _items.Count)
        {
            throw DomainRuleException.Validation("MATERIAL_REPORT_ITEMS_MISMATCH", "Verify every item of the report exactly once.");
        }

        foreach (var line in lines)
        {
            var item = _items.FirstOrDefault(candidate => candidate.TaskMaterialReportItemId == line.ReportItemId)
                ?? throw DomainRuleException.Validation("MATERIAL_REPORT_ITEMS_MISMATCH", $"Item {line.ReportItemId} is not part of this report.");
            item.SetVerified(line.Remaining, line.Damaged, line.Lost);
        }

        Status = MaterialReportStatus.Verified;
        VerifiedBy = officerUserId;
        VerifiedAt = now.ToUniversalTime();
        RevisionReason = null;
    }

    public void RequestRevision(string? reason)
    {
        EnsureSubmitted();
        var cleaned = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (cleaned is null || cleaned.Length > MaxReasonLength)
        {
            throw DomainRuleException.Validation("MATERIAL_REPORT_REASON_REQUIRED", $"A reason of at most {MaxReasonLength} characters is required.");
        }

        Status = MaterialReportStatus.RevisionRequired;
        RevisionReason = cleaned;
    }

    private void EnsureSubmitted()
    {
        if (Status != MaterialReportStatus.Submitted)
        {
            throw new DomainRuleException("MATERIAL_REPORT_INVALID_STATE", "Only a submitted material report can be verified or sent back.");
        }
    }

    private void Fill(
        Guid volunteerUserId,
        IReadOnlyDictionary<MaterialReportSourceId, decimal> allocated,
        IReadOnlyCollection<ReportedLineInput> lines,
        string? note,
        DateTimeOffset now,
        bool allowEmpty = false)
    {
        if (allocated.Count == 0 && !allowEmpty)
        {
            throw new DomainRuleException("TASK_HAS_NO_ALLOCATION", "Nothing was allocated to this task, so there is nothing to report.");
        }

        if (lines.Count != allocated.Count ||
            lines.Any(line =>
                (line.MaterialAllocationItemId is null) == (line.SelfPurchaseItemId is null) ||
                line.MaterialAllocationItemId == Guid.Empty || line.SelfPurchaseItemId == Guid.Empty) ||
            lines.Select(line => line.SourceId).Distinct().Count() != allocated.Count ||
            lines.Any(line => !allocated.ContainsKey(line.SourceId)))
        {
            throw DomainRuleException.Validation(
                "MATERIAL_REPORT_ITEMS_MISMATCH",
                "Report every allocated and task-purchased material exactly once, and nothing else.");
        }

        var cleaned = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (cleaned is { Length: > MaxNoteLength })
        {
            throw DomainRuleException.Validation("MATERIAL_REPORT_NOTE_TOO_LONG", $"Note must not exceed {MaxNoteLength} characters.");
        }

        var items = lines.Select(line => TaskMaterialReportItem.Create(TaskMaterialReportId, line, allocated[line.SourceId])).ToList();
        _items.Clear();
        _items.AddRange(items);
        ReportedBy = volunteerUserId;
        ReportedAt = now.ToUniversalTime();
        Note = cleaned;
    }
}

/// <summary><c>task_material_report_item</c> (ERD v3.6.2): reported and verified figures of one allocation item.</summary>
public sealed class TaskMaterialReportItem
{
    private TaskMaterialReportItem()
    {
    }

    public Guid TaskMaterialReportItemId { get; private set; }

    public Guid TaskMaterialReportId { get; private set; }

    public Guid? MaterialAllocationItemId { get; private set; }

    public Guid? SelfPurchaseItemId { get; private set; }

    public MaterialReportSourceId SourceId => new(MaterialAllocationItemId, SelfPurchaseItemId);

    /// <summary>Allocated or task-purchased quantity, kept to validate verified values (not a column).</summary>
    public decimal AllocatedQuantity { get; private set; }

    public decimal ReportedRemaining { get; private set; }

    public decimal ReportedDamaged { get; private set; }

    public decimal ReportedLost { get; private set; }

    public decimal? VerifiedRemaining { get; private set; }

    public decimal? VerifiedDamaged { get; private set; }

    public decimal? VerifiedLost { get; private set; }

    public string? Note { get; private set; }

    internal static TaskMaterialReportItem Create(Guid reportId, ReportedLineInput line, decimal allocated)
    {
        if ((line.MaterialAllocationItemId is null) == (line.SelfPurchaseItemId is null) ||
            line.MaterialAllocationItemId == Guid.Empty || line.SelfPurchaseItemId == Guid.Empty)
        {
            throw DomainRuleException.Validation(
                "MATERIAL_REPORT_SOURCE_INVALID",
                "Each report line must identify exactly one allocated or task-purchased material.");
        }

        Check(line.Remaining, line.Damaged, line.Lost, allocated, "MATERIAL_REPORT_QUANTITY_INVALID");
        return new TaskMaterialReportItem
        {
            TaskMaterialReportItemId = Guid.NewGuid(),
            TaskMaterialReportId = reportId,
            MaterialAllocationItemId = line.MaterialAllocationItemId,
            SelfPurchaseItemId = line.SelfPurchaseItemId,
            AllocatedQuantity = allocated,
            ReportedRemaining = line.Remaining,
            ReportedDamaged = line.Damaged,
            ReportedLost = line.Lost,
            Note = string.IsNullOrWhiteSpace(line.Note) ? null : line.Note.Trim()
        };
    }

    /// <summary>The source quantity is needed again after loading from the database.</summary>
    public void AttachAllocated(decimal allocated) => AllocatedQuantity = allocated;

    internal void SetVerified(decimal remaining, decimal damaged, decimal lost)
    {
        Check(remaining, damaged, lost, AllocatedQuantity, "MATERIAL_REPORT_VERIFIED_QUANTITY_INVALID");
        VerifiedRemaining = remaining;
        VerifiedDamaged = damaged;
        VerifiedLost = lost;
    }

    /// <summary>
    /// Remaining + damaged + lost never exceed what is still on site for the task; each 0 or more with 2 decimals.
    /// 09/12/2026: "available" không chỉ là số đã cấp — với việc thu dọn nó đã trừ phần dư mà nhiệm vụ xây dựng trả về.
    /// </summary>
    private static void Check(decimal remaining, decimal damaged, decimal lost, decimal available, string code)
    {
        if (new[] { remaining, damaged, lost }.Any(value => value < 0 || decimal.Round(value, 2) != value) ||
            remaining + damaged + lost > available)
        {
            throw DomainRuleException.Validation(code,
                $"Remaining, damaged and lost must be 0 or more and together at most the {available} still on site for this task.");
        }
    }
}

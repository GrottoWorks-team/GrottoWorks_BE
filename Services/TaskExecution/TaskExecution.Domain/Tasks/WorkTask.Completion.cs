namespace TaskExecution.Domain.Tasks;

public sealed partial class WorkTask
{
    public void SetSpecialType(TaskType type, Guid? purchaseRequestId = null)
    {
        if (Version != 1 || Status != TaskStatus.Open || type == TaskType.Work ||
            (type == TaskType.Purchase && (!purchaseRequestId.HasValue || purchaseRequestId == Guid.Empty)) ||
            (type == TaskType.Corrective && purchaseRequestId.HasValue) ||
            (type == TaskType.Dismantle && purchaseRequestId.HasValue))
            throw DomainRuleException.Validation("TASK_TYPE_INVALID", "Special type and purchase link must be valid at creation.");
        Type=type; PurchaseRequestId=purchaseRequestId;
    }
    public void EnsureVersion(int? version)
    {
        if (version is <= 0) throw DomainRuleException.Validation("VALIDATION_FAILED", "Version must be positive.");
        if (version.HasValue && version != Version)
            throw new DomainRuleException("TASK_VERSION_MISMATCH", "The task changed.", DomainErrorKind.PreconditionFailed);
    }
    public void EnsureProgressAllowed(bool submission, bool resubmit, int? version)
    {
        EnsureVersion(version);
        if (Type == TaskType.Purchase) throw new DomainRuleException("TASK_TYPE_INVALID", "Purchase completion is driven by delivery confirmation.");
        if (Status == TaskStatus.NotStarted)
            throw new DomainRuleException("TASK_INVALID_STATE", "The Leader must start the task before recording progress.");
        if (Status != (submission && resubmit ? TaskStatus.RevisionRequired : TaskStatus.InProgress))
            throw new DomainRuleException("TASK_INVALID_STATE", "The task cannot receive progress or submission in its current state.");
    }

    public void RecordProgress(bool submission, bool resubmit, int? version, DateTimeOffset now)
    {
        EnsureProgressAllowed(submission, resubmit, version);
        if (submission) Status = TaskStatus.Submitted;
        UpdatedAt=now.ToUniversalTime(); Version++;
    }
    /// <summary>Idempotent: Resource's <c>material-report.submitted</c> may be redelivered.</summary>
    public void MarkMaterialReportReceived()
    {
        MaterialReportReceived = true;
    }

    /// <summary>03/12/2026: the officer sent the report back for revision — a dismantle task must file a fresh one.</summary>
    public void UnmarkMaterialReportReceived()
    {
        MaterialReportReceived = false;
    }

    public void ReviewCompletion(bool approve, int? version, DateTimeOffset now)
    {
        EnsureVersion(version);
        if (Type == TaskType.Purchase || Status != TaskStatus.Submitted)
            throw new DomainRuleException("TASK_INVALID_STATE", "Only submitted work or corrective tasks can be reviewed.");
        // P2-10 (01/12/2026): a dismantling task removes structures and returns tools/materials — closing it without a
        // material report is how material quietly disappears, so the report must be filed first.
        if (approve && Type == TaskType.Dismantle && !MaterialReportReceived)
            throw new DomainRuleException("TASK_MATERIAL_REPORT_REQUIRED",
                "Thu dọn phải có báo cáo vật tư (kể cả vật tư thu hồi) trước khi nghiệm thu hoàn thành.");
        Status=approve ? TaskStatus.Completed : TaskStatus.RevisionRequired;
        UpdatedAt=now.ToUniversalTime(); Version++;
    }
    public bool CompletePurchase(DateTimeOffset now)
    {
        if (Type != TaskType.Purchase) throw new DomainRuleException("TASK_TYPE_INVALID", "Delivery must target a purchase task.");
        if (Status == TaskStatus.Completed) return false;
        if (Status == TaskStatus.Cancelled) throw new DomainRuleException("TASK_INVALID_STATE", "A cancelled task cannot complete.");
        Status=TaskStatus.Completed; UpdatedAt=now.ToUniversalTime(); Version++; return true;
    }
}

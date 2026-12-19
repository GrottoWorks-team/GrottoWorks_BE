namespace TaskExecution.Domain.Assignments;

public enum AssignmentType { Direct, Application, Support }
public enum AssignmentStatus { Pending, Accepted, Declined, InProgress, Completed, Cancelled, NoShow }

public sealed class TaskAssignment
{
    public static TaskAssignment FromSupportResponse(Guid taskId,Guid volunteerId,Guid leaderId,DateTimeOffset requestedAt,DateTimeOffset now,bool requiresConfirmation)
    {
        if(taskId==Guid.Empty || volunteerId==Guid.Empty || leaderId==Guid.Empty)
            throw DomainRuleException.Validation("ASSIGNMENT_IDENTITY_INVALID","Task, volunteer and leader are required.");
        return new TaskAssignment
        {
            Id=Guid.NewGuid(),TaskId=taskId,VolunteerId=volunteerId,AssignedBy=leaderId,Type=AssignmentType.Support,
            Status=requiresConfirmation ? AssignmentStatus.Pending : AssignmentStatus.Accepted,RequestedAt=requestedAt.ToUniversalTime(),
            AssignedAt=now.ToUniversalTime(),ApprovedAt=requiresConfirmation ? null : now.ToUniversalTime()
        };
    }
    private TaskAssignment() { }
    public Guid Id { get; private set; }
    public Guid TaskId { get; private set; }
    public Guid VolunteerId { get; private set; }
    public AssignmentType Type { get; private set; }
    public AssignmentStatus Status { get; private set; }
    public DateTimeOffset? RequestedAt { get; private set; }
    public DateTimeOffset? AssignedAt { get; private set; }
    public DateTimeOffset? ApprovedAt { get; private set; }
    public DateTimeOffset? RejectedAt { get; private set; }
    public string? Note { get; private set; }
    public string? ResponseReason { get; private set; }
    public bool OverrideCapacity { get; private set; }
    public bool OverrideSkillMismatch { get; private set; }
    public string? OverrideReason { get; private set; }
    public Guid? AssignedBy { get; private set; }
    public int Version { get; private set; } = 1;

    public bool ReservesCapacity => Status is AssignmentStatus.Accepted or AssignmentStatus.InProgress or AssignmentStatus.Completed ||
        (Status == AssignmentStatus.Pending && Type is AssignmentType.Direct or AssignmentType.Support);

    public static TaskAssignment Assign(Guid taskId, Guid volunteerId, Guid leaderId, string? note,
        bool overrideCapacity, bool overrideSkills, string? overrideReason, DateTimeOffset now)
    {
        if (taskId == Guid.Empty || volunteerId == Guid.Empty || leaderId == Guid.Empty)
            throw DomainRuleException.Validation("ASSIGNMENT_IDENTITY_INVALID", "Task, volunteer and leader are required.");
        var reason = overrideReason?.Trim();
        if ((overrideCapacity || overrideSkills) && (string.IsNullOrWhiteSpace(reason) || reason.Length > 500))
            throw DomainRuleException.Validation("ASSIGNMENT_OVERRIDE_REASON_REQUIRED", "Override requires a reason of 1–500 characters.");
        if (note?.Length > 2000)
            throw DomainRuleException.Validation("ASSIGNMENT_NOTE_INVALID", "Note must not exceed 2000 characters.");
        return new TaskAssignment
        {
            Id = Guid.NewGuid(), TaskId = taskId, VolunteerId = volunteerId,
            Type = AssignmentType.Direct, Status = AssignmentStatus.Pending,
            AssignedAt = now.ToUniversalTime(), AssignedBy = leaderId,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            OverrideCapacity = overrideCapacity, OverrideSkillMismatch = overrideSkills,
            OverrideReason = overrideCapacity || overrideSkills ? reason : null
        };
    }

    public void EnsureVersion(int? expectedVersion)
    {
        if (expectedVersion.HasValue && expectedVersion.Value != Version)
            throw new DomainRuleException("TASK_ASSIGNMENT_VERSION_MISMATCH", "The assignment changed.", DomainErrorKind.PreconditionFailed);
    }

    public static TaskAssignment Apply(Guid taskId, Guid volunteerId, string? note, DateTimeOffset now)
    {
        if (taskId == Guid.Empty || volunteerId == Guid.Empty)
            throw DomainRuleException.Validation("ASSIGNMENT_IDENTITY_INVALID", "Task and volunteer are required.");
        if (note?.Length > 2000)
            throw DomainRuleException.Validation("ASSIGNMENT_NOTE_INVALID", "Note must not exceed 2000 characters.");
        return new TaskAssignment
        {
            Id = Guid.NewGuid(), TaskId = taskId, VolunteerId = volunteerId,
            Type = AssignmentType.Application, Status = AssignmentStatus.Pending,
            RequestedAt = now.ToUniversalTime(), Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim()
        };
    }

    public void Accept(int? expectedVersion, DateTimeOffset now)
    {
        EnsureVersion(expectedVersion);
        if (Type is not (AssignmentType.Direct or AssignmentType.Support) || Status != AssignmentStatus.Pending)
            throw new DomainRuleException("TASK_ASSIGNMENT_INVALID_STATE", "Only a pending direct assignment can be accepted.");
        Status = AssignmentStatus.Accepted;
        ApprovedAt = now.ToUniversalTime();
        Version++;
    }

    public void ReviewApplication(bool approve, Guid reviewerId, string? reason, int? expectedVersion, DateTimeOffset now)
    {
        EnsureVersion(expectedVersion);
        if (Type != AssignmentType.Application || Status != AssignmentStatus.Pending)
            throw new DomainRuleException("TASK_APPLICATION_INVALID_STATE", "Only a pending application can be reviewed.");
        var normalized = reason?.Trim();
        if (!approve && (string.IsNullOrWhiteSpace(normalized) || normalized.Length > 500))
            throw DomainRuleException.Validation("ASSIGNMENT_REASON_REQUIRED", "Rejection requires a reason of 1–500 characters.");
        AssignedBy = reviewerId;
        ResponseReason = approve ? null : normalized;
        Status = approve ? AssignmentStatus.Accepted : AssignmentStatus.Declined;
        if (approve) ApprovedAt = AssignedAt = now.ToUniversalTime();
        else RejectedAt = now.ToUniversalTime();
        Version++;
    }

    public void Decline(string reason, int? expectedVersion, DateTimeOffset now)
    {
        EnsureVersion(expectedVersion);
        if (Type is not (AssignmentType.Direct or AssignmentType.Support) || Status != AssignmentStatus.Pending)
            throw new DomainRuleException("TASK_ASSIGNMENT_INVALID_STATE", "Only a pending direct assignment can be declined.");
        var normalized = reason?.Trim();
        if (string.IsNullOrWhiteSpace(normalized) || normalized.Length > 500)
            throw DomainRuleException.Validation("ASSIGNMENT_REASON_REQUIRED", "Reason must contain 1–500 characters.");
        Status = AssignmentStatus.Declined;
        ResponseReason = normalized;
        RejectedAt = now.ToUniversalTime();
        Version++;
    }

    /// <summary>
    /// P2-2 (01/12/2026): the leader records that an accepted member never turned up. A no-show stops reserving a slot
    /// (<see cref="ReservesCapacity"/>), so a pending applicant can be approved for the free place instead of the task
    /// staying “full” with somebody who is not there.
    /// </summary>
    public void MarkNoShow(string reason, int? expectedVersion, DateTimeOffset now)
    {
        EnsureVersion(expectedVersion);
        if (Status is not (AssignmentStatus.Accepted or AssignmentStatus.InProgress))
            throw new DomainRuleException("TASK_ASSIGNMENT_INVALID_STATE", "Only an accepted assignment can be marked as a no-show.");
        var normalized = reason?.Trim();
        if (string.IsNullOrWhiteSpace(normalized) || normalized.Length > 500)
            throw DomainRuleException.Validation("ASSIGNMENT_REASON_REQUIRED", "Reason must contain 1–500 characters.");
        Status = AssignmentStatus.NoShow;
        ResponseReason = normalized;
        RejectedAt = now.ToUniversalTime();
        Version++;
    }

    public void CompleteForTask()
    {
        if (Status is not (AssignmentStatus.Accepted or AssignmentStatus.InProgress)) return;
        Status=AssignmentStatus.Completed; Version++;
    }

    public void CancelForTask(string reason)
    {
        if (Status is not (AssignmentStatus.Pending or AssignmentStatus.Accepted or AssignmentStatus.InProgress)) return;
        Status = AssignmentStatus.Cancelled;
        ResponseReason = reason;
        Version++;
    }
}

namespace TaskExecution.Domain.Tasks;

public enum TaskType
{
    Work,
    Purchase,
    Corrective,

    /// <summary>End-of-season clean-up / dismantling (F-TSK-24): after the event, does not count towards season completion.</summary>
    Dismantle
}

public enum TaskPriority
{
    Low,
    Medium,
    High,
    Critical
}

public enum TaskStatus
{
    Open,
    NotStarted,
    InProgress,
    Submitted,
    RevisionRequired,
    Completed,
    Cancelled
}

using BuildingBlocks.Security;
using TaskExecution.Application.Scopes;
using TaskExecution.Domain;
using TaskExecution.Domain.Scopes;
using TaskExecution.Domain.Tasks;

namespace TaskExecution.Application.Tasks;

public sealed record CreateTaskCommand(
    Guid WorkAreaId,
    string Name,
    string? Description,
    string? CompletionCriteria,
    TaskPriority Priority,
    int EstimatedMinutes,
    int RequiredVolunteers,
    DateTimeOffset? StartAt,
    DateTimeOffset Deadline,
    TaskType Type = TaskType.Work,
    string? WorkInstructions = null);

public sealed class CreateTaskCommandHandler(
    ITaskRepository tasks,
    TaskScopeAccess scopeAccess,
    ICurrentUser currentUser)
{
    public async Task<TaskDto> HandleAsync(
        CreateTaskCommand command,
        CancellationToken cancellationToken = default)
    {
        var (workArea, season) = await scopeAccess.GetWorkAreaForLeaderWriteAsync(
            command.WorkAreaId,
            cancellationToken);

        TaskScopeAccess.EnsureSeasonOpen(season);

        if (command.Type is not (TaskType.Work or TaskType.Dismantle))
        {
            throw DomainRuleException.Validation(
                "TASK_TYPE_INVALID",
                "Only a normal task or an end-of-season dismantling task can be created here.");
        }

        // A clean-up task runs after the celebration, so its deadline may fall outside the season/area window.
        TaskScheduleRules.EnsureFitsScope(
            command.StartAt, command.Deadline, workArea, season, allowAfterEnd: command.Type == TaskType.Dismantle);

        var task = WorkTask.CreateOpen(
            Guid.NewGuid(),
            command.WorkAreaId,
            currentUser.UserId,
            command.Name,
            command.Description,
            command.CompletionCriteria,
            command.Priority,
            command.EstimatedMinutes,
            command.RequiredVolunteers,
            command.StartAt,
            command.Deadline,
            DateTimeOffset.UtcNow,
            command.WorkInstructions);

        if (command.Type == TaskType.Dismantle)
        {
            task.SetSpecialType(TaskType.Dismantle);
        }

        tasks.Add(task);
        await tasks.SaveChangesAsync(cancellationToken);
        return TaskDto.From(task);
    }

}

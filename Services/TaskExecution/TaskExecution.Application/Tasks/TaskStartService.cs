using System.Text.Json;
using TaskExecution.Application.Assignments;
using TaskExecution.Application.Events;
using TaskExecution.Application.Scopes;
using TaskExecution.Application.Users;
using TaskExecution.Contracts.Events;
using TaskExecution.Domain;
using TaskExecution.Domain.Assignments;
using TaskExecution.Domain.Scopes;
using TaskExecution.Domain.Tasks;
using TaskState = TaskExecution.Domain.Tasks.TaskStatus;

namespace TaskExecution.Application.Tasks;

public sealed record TaskStartReason(string Code, string Detail);
public sealed record TaskMaterialShortage(Guid MaterialId, decimal RequiredQuantity, decimal AllocatedQuantity);
public sealed record TaskStartEligibility(Guid TaskId, TaskType TaskType, TaskState Status, DateTimeOffset? StartAt,
    int AcceptedMembers, int RequiredMembers, bool MaterialsKnown, IReadOnlyList<TaskMaterialShortage> MaterialShortages,
    bool CanStart, IReadOnlyList<TaskStartReason> Blockers, IReadOnlyList<TaskStartReason> Warnings);
public sealed record TaskStartResult(TaskDto Task, IReadOnlyList<TaskStartReason> Warnings);

public sealed class TaskStartService(ITaskRepository tasks, IAssignmentStore assignments, TaskScopeAccess access,
    IScopeProjectionStore scopes, ActiveUserAccess users, ITaskResourceGateway resource, TaskEventRecorder events,
    BuildingBlocks.Security.ICurrentUser user, TimeProvider clock)
{
    private const string MaterialsUnavailable = "TASK_START_MATERIALS_UNAVAILABLE";

    public async Task<TaskStartEligibility> GetEligibilityAsync(Guid taskId, CancellationToken ct)
    {
        var task = await tasks.GetByIdAsync(taskId, ct) ?? throw MissingTask();
        var (area, season) = await LoadEligibilityScopeAsync(task, ct);
        await users.EnsureCallerAsync(area.ParishId, ct);
        var accepted = await CountAcceptedAsync(taskId, ct);
        var shortages = await GetShortagesAsync(task, ct);
        return Evaluate(task, season, accepted, shortages, clock.GetUtcNow());
    }

    /// <summary>
    /// 26/11/2026: app TNV hiển thị điều kiện bắt đầu của nhiệm vụ mình nhận, nên người đang có assignment
    /// (PENDING/ACCEPTED/IN_PROGRESS/COMPLETED) được **đọc** điều kiện. Chỉ trưởng khu mới được gọi
    /// <see cref="StartAsync"/> — trước đây TNV bị 403 ngay ở endpoint nên app khoá luôn nút vào ca.
    /// </summary>
    private async Task<(WorkAreaScope Area, SeasonScope Season)> LoadEligibilityScopeAsync(WorkTask task, CancellationToken ct)
    {
        if (user.Role == BuildingBlocks.Security.GrottoWorksRoles.Leader) return await LoadScopeAsync(task, ct);
        if (user.Role != BuildingBlocks.Security.GrottoWorksRoles.Volunteer) throw EligibilityForbidden();
        var rows = await assignments.ListAsync(task.Id, ct);
        if (!rows.Any(row => row.VolunteerId == user.UserId && row.Status is AssignmentStatus.Pending or
                AssignmentStatus.Accepted or AssignmentStatus.InProgress or AssignmentStatus.Completed))
            throw EligibilityForbidden();
        var area = await access.GetWorkAreaForReadAsync(task.WorkAreaId, ct);
        var season = await scopes.GetSeasonAsync(area.SeasonId, ct)
            ?? throw DomainRuleException.NotFound("SEASON_NOT_FOUND", "The owning season does not exist in TaskExecution.");
        return (area, season);
    }

    private static DomainRuleException EligibilityForbidden() =>
        DomainRuleException.Forbidden("WORK_AREA_ACCESS_DENIED", "Only the assigned leader or an assignee can read the start conditions.");

    public async Task<TaskStartResult> StartAsync(Guid taskId, int? version, CancellationToken ct)
    {
        var initial = await tasks.GetByIdAsync(taskId, ct) ?? throw MissingTask();
        var (initialArea, initialSeason) = await LoadScopeAsync(initial, ct);
        await users.EnsureCallerAsync(initialArea.ParishId, ct);
        var checkedVersion = initial.Version;
        var shortages = GetBlockers(initial, initialSeason).Count == 0 &&
                        (!version.HasValue || version == checkedVersion)
            ? await GetShortagesAsync(initial, ct)
            : null;

        return await assignments.InTaskTransactionAsync(taskId, async () =>
        {
            var task = await tasks.GetByIdForUpdateAsync(taskId, ct) ?? throw MissingTask();
            var (area, season) = await LoadScopeAsync(task, ct);
            if (task.Type != TaskType.Purchase && task.Status == TaskState.InProgress)
                return new TaskStartResult(TaskDto.From(task), []);

            if (task.Type != TaskType.Purchase)
                task.EnsureVersion(version);
            var blockers = GetBlockers(task, season);
            if (blockers.FirstOrDefault() is { } blocker)
                throw new DomainRuleException(blocker.Code, blocker.Detail);
            task.EnsureVersion(checkedVersion);

            var accepted = await CountAcceptedAsync(taskId, ct);
            var now = clock.GetUtcNow();
            var warnings = GetWarnings(task, accepted, task.Materials.Count == 0 ? [] : shortages, now);
            var previousStatus = task.Status;
            task.Start(user.UserId, now);
            events.Record(TaskEventTypes.StatusChanged, task, area, new
            {
                taskId, workAreaId = area.WorkAreaId,
                previousStatus = previousStatus == TaskState.Open ? "OPEN" : "NOT_STARTED", status = "IN_PROGRESS",
                startedByUserId = user.UserId, startedAt = now
            });
            await assignments.SaveAsync(ct);
            return new TaskStartResult(TaskDto.From(task), warnings);
        }, ct);
    }

    private async Task<(WorkAreaScope Area, SeasonScope Season)> LoadScopeAsync(WorkTask task, CancellationToken ct)
    {
        var area = await access.GetWorkAreaForLeaderReadAsync(task.WorkAreaId, ct);
        var season = await scopes.GetSeasonAsync(area.SeasonId, ct)
            ?? throw DomainRuleException.NotFound("SEASON_NOT_FOUND", "The owning season is missing.");
        return (area, season);
    }

    private async Task<int> CountAcceptedAsync(Guid taskId, CancellationToken ct) =>
        (await assignments.ListAsync(taskId, ct))
            .Where(row => row.Status is AssignmentStatus.Accepted or AssignmentStatus.InProgress)
            .Select(row => row.VolunteerId).Distinct().Count();

    private async Task<IReadOnlyList<TaskMaterialShortage>?> GetShortagesAsync(WorkTask task, CancellationToken ct)
    {
        if (task.Type == TaskType.Purchase || task.Materials.Count == 0) return [];

        JsonElement summary;
        try
        {
            summary = await resource.MaterialSummaryAsync(task.Id, ct);
        }
        catch (DomainRuleException exception) when (exception.Kind == DomainErrorKind.ServiceUnavailable)
        {
            return null;
        }

        if (summary.ValueKind != JsonValueKind.Object ||
            !TryReadId(summary, "taskId", out var taskId) || taskId != task.Id ||
            !TryReadId(summary, "workAreaId", out var areaId) || areaId != task.WorkAreaId ||
            !summary.TryGetProperty("requirementVersion", out var version) ||
            version.ValueKind != JsonValueKind.Number || !version.TryGetInt64(out var sourceVersion) || sourceVersion < 1 ||
            !summary.TryGetProperty("materials", out var rows) || rows.ValueKind != JsonValueKind.Array)
            return null;

        var materials = new Dictionary<Guid, TaskMaterialShortage>();
        foreach (var row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object || !TryReadId(row, "materialId", out var id) ||
                !TryReadQuantity(row, "requiredQuantity", out var required) ||
                !TryReadQuantity(row, "allocatedQuantity", out var allocated) ||
                !materials.TryAdd(id, new(id, required, allocated)))
                return null;
        }

        var shortages = new List<TaskMaterialShortage>();
        foreach (var requirement in task.Materials.OrderBy(row => row.MaterialId))
        {
            if (!materials.TryGetValue(requirement.MaterialId, out var line) ||
                line.RequiredQuantity != requirement.RequiredQuantity)
                return null;
            if (line.AllocatedQuantity < requirement.RequiredQuantity) shortages.Add(line);
        }

        if (materials.Values.Count(line => line.RequiredQuantity > 0) != task.Materials.Count) return null;
        return shortages;
    }

    private static bool TryReadId(JsonElement row, string name, out Guid id)
    {
        id = default;
        return row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String &&
            value.TryGetGuid(out id) && id != Guid.Empty;
    }

    private static bool TryReadQuantity(JsonElement row, string name, out decimal quantity)
    {
        quantity = default;
        return row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number &&
            value.TryGetDecimal(out quantity) && quantity >= 0;
    }

    private static TaskStartEligibility Evaluate(WorkTask task, SeasonScope season, int accepted,
        IReadOnlyList<TaskMaterialShortage>? shortages, DateTimeOffset now)
    {
        var blockers = GetBlockers(task, season);
        return new(task.Id, task.Type, task.Status, task.StartAt, accepted, Math.Max(1, task.RequiredVolunteerCount),
            shortages is not null, shortages ?? [], blockers.Count == 0, blockers, GetWarnings(task, accepted, shortages, now));
    }

    private static List<TaskStartReason> GetBlockers(WorkTask task, SeasonScope season)
    {
        var blockers = new List<TaskStartReason>();
        if (task.Type == TaskType.Purchase)
            blockers.Add(new("TASK_TYPE_INVALID", "Purchase tasks start through check-in approval."));
        if (task.Status is not (TaskState.Open or TaskState.NotStarted))
            blockers.Add(new("TASK_INVALID_STATE",
                "Only an open or ready task can be started."));
        // 03/12/2026: việc thu dọn chạy sau khi mùa đã sẵn sàng — cho bắt đầu cả khi mùa READY.
        var seasonAllowsStart = task.Type == TaskType.Dismantle
            ? season.Status is SeasonScopeStatus.Active or SeasonScopeStatus.Ready
            : season.Status == SeasonScopeStatus.Active;
        if (!seasonAllowsStart)
            blockers.Add(new("TASK_START_SEASON_NOT_ACTIVE",
                task.Type == TaskType.Dismantle
                    ? "The owning season must be ACTIVE or READY."
                    : "The owning season must be ACTIVE."));
        return blockers;
    }

    private static List<TaskStartReason> GetWarnings(WorkTask task, int accepted,
        IReadOnlyList<TaskMaterialShortage>? shortages, DateTimeOffset now)
    {
        var warnings = new List<TaskStartReason>();
        var required = Math.Max(1, task.RequiredVolunteerCount);
        if (task.StartAt > now)
            warnings.Add(new("TASK_START_NOT_DUE", "The scheduled start time has not arrived."));
        if (accepted < required)
            warnings.Add(new("TASK_NOT_ENOUGH_MEMBERS", $"The task needs {required} accepted volunteers and has {accepted}."));
        if (shortages is null)
            warnings.Add(new(MaterialsUnavailable, "Task material allocations could not be verified."));
        else if (shortages.Count != 0)
            warnings.Add(new("TASK_NOT_ENOUGH_MATERIALS", "Some required materials have not been fully allocated to the task."));
        return warnings;
    }

    private static DomainRuleException MissingTask() =>
        DomainRuleException.NotFound("TASK_NOT_FOUND", "The task does not exist.");
}

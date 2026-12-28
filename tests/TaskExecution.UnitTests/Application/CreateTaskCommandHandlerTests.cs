using BuildingBlocks.Security;
using FluentAssertions;
using TaskExecution.Application.Scopes;
using TaskExecution.Application.Tasks;
using TaskExecution.Domain;
using TaskExecution.Domain.Scopes;
using TaskExecution.Domain.Tasks;
using TaskState = TaskExecution.Domain.Tasks.TaskStatus;

namespace TaskExecution.UnitTests.Application;

public sealed class CreateTaskCommandHandlerTests
{
    [Theory]
    [InlineData(9, 30, 16, "TASK_DATE_OUT_OF_SEASON")]
    [InlineData(12, 23, 17, "TASK_START_DATE_INVALID")]
    [InlineData(12, 24, 0, "TASK_START_DATE_INVALID")]
    public async Task Start_date_is_inside_season_and_before_Christmas_Eve_in_Vietnam(
        int month, int day, int utcHour, string expectedCode)
    {
        var fixture = CreateFixture();
        var command = ValidCommand(fixture.WorkArea.WorkAreaId) with
        {
            Type = TaskType.Dismantle,
            StartAt = new DateTimeOffset(2026, month, day, utcHour, 0, 0, TimeSpan.Zero),
            Deadline = new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero)
        };
        var action = () => fixture.Handler.HandleAsync(command);
        (await action.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be(expectedCode);
        fixture.Tasks.SaveCalls.Should().Be(0);
    }

    [Fact]
    public async Task Dismantling_start_at_2359_on_December_23_Vietnam_is_allowed()
    {
        var fixture = CreateFixture();
        var result = await fixture.Handler.HandleAsync(ValidCommand(fixture.WorkArea.WorkAreaId) with
        {
            Type = TaskType.Dismantle,
            StartAt = new DateTimeOffset(2026, 12, 23, 16, 59, 0, TimeSpan.Zero),
            Deadline = new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero)
        });
        result.TaskType.Should().Be(TaskType.Dismantle);
    }

    [Fact]
    public async Task Assigned_leader_creates_work_task_in_draft()
    {
        var fixture = CreateFixture();

        var result = await fixture.Handler.HandleAsync(ValidCommand(fixture.WorkArea.WorkAreaId));

        result.Status.Should().Be(TaskState.Open);
        result.TaskType.Should().Be(TaskType.Work);
        result.RequiredVolunteers.Should().Be(2);
        fixture.Tasks.Items.Should().ContainSingle();
        fixture.Tasks.SaveCalls.Should().Be(1);
    }

    [Fact]
    public async Task Unassigned_leader_is_denied()
    {
        var fixture = CreateFixture(currentUserId: Guid.NewGuid(), assignedLeaderId: Guid.NewGuid());

        var act = () => fixture.Handler.HandleAsync(ValidCommand(fixture.WorkArea.WorkAreaId));

        (await act.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("WORK_AREA_ACCESS_DENIED");
    }

    [Fact]
    public async Task Archived_season_is_read_only()
    {
        var fixture = CreateFixture(seasonStatus: SeasonScopeStatus.Archived);

        var act = () => fixture.Handler.HandleAsync(ValidCommand(fixture.WorkArea.WorkAreaId));

        (await act.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("SEASON_READ_ONLY");
    }

    [Fact]
    public async Task Schedule_outside_work_area_is_rejected()
    {
        var fixture = CreateFixture();
        var command = ValidCommand(fixture.WorkArea.WorkAreaId) with
        {
            Deadline = new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero)
        };

        var act = () => fixture.Handler.HandleAsync(command);

        (await act.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("TASK_DATE_OUT_OF_WORK_AREA");
    }

    [Fact]
    public async Task A_dismantling_task_may_run_after_the_area_deadline()
    {
        var fixture = CreateFixture();

        var result = await fixture.Handler.HandleAsync(ValidCommand(fixture.WorkArea.WorkAreaId) with
        {
            Type = TaskType.Dismantle,
            StartAt = new DateTimeOffset(2026, 12, 21, 8, 0, 0, TimeSpan.Zero),
            Deadline = new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero)
        });

        result.TaskType.Should().Be(TaskType.Dismantle);
        result.Status.Should().Be(TaskState.Open);
        fixture.Tasks.Items.Should().ContainSingle().Which.Type.Should().Be(TaskType.Dismantle);
    }

    [Fact]
    public async Task Only_work_or_dismantling_tasks_can_be_created_through_this_command()
    {
        var fixture = CreateFixture();

        var act = () => fixture.Handler.HandleAsync(ValidCommand(fixture.WorkArea.WorkAreaId) with { Type = TaskType.Purchase });

        (await act.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("TASK_TYPE_INVALID");
        fixture.Tasks.Items.Should().BeEmpty();
    }

    private static Fixture CreateFixture(
        Guid? currentUserId = null,
        Guid? assignedLeaderId = null,
        SeasonScopeStatus seasonStatus = SeasonScopeStatus.Active)
    {
        var parishId = Guid.NewGuid();
        var userId = currentUserId ?? assignedLeaderId ?? Guid.NewGuid();
        var leaderId = assignedLeaderId ?? userId;
        var season = SeasonScope.Create(
            Guid.NewGuid(), parishId, new DateOnly(2026, 10, 1), new DateOnly(2027, 1, 15),
            seasonStatus, 1, DateTimeOffset.UtcNow);
        var workArea = WorkAreaScope.Create(
            Guid.NewGuid(), season.SeasonId, parishId, "Area", null, leaderId, null,
            new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 20),
            WorkAreaScopeStatus.InProgress, 1, DateTimeOffset.UtcNow);
        var scopes = new FakeScopeStore(season, workArea);
        var currentUser = new FakeCurrentUser(userId, parishId);
        var tasks = new FakeTaskRepository();
        var access = new TaskScopeAccess(scopes, currentUser);
        return new Fixture(new CreateTaskCommandHandler(tasks, access, currentUser), tasks, workArea);
    }

    private static CreateTaskCommand ValidCommand(Guid workAreaId) =>
        new(
            workAreaId, "Install lights", "Description", "All lights operate safely",
            TaskPriority.High, 360, 2,
            new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));

    private sealed record Fixture(
        CreateTaskCommandHandler Handler,
        FakeTaskRepository Tasks,
        WorkAreaScope WorkArea);

    private sealed class FakeCurrentUser(Guid userId, Guid parishId) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public Guid UserId => userId;
        public string Role => GrottoWorksRoles.Leader;
        public Guid? ParishId => parishId;
        public Guid? CommunityId => null;
    }

    private sealed class FakeScopeStore(SeasonScope season, WorkAreaScope workArea) : IScopeProjectionStore
    {
        public Task<SeasonScope?> GetSeasonAsync(Guid seasonId, CancellationToken cancellationToken = default) =>
            Task.FromResult(season.SeasonId == seasonId ? season : null);
        public Task<WorkAreaScope?> GetWorkAreaAsync(Guid workAreaId, CancellationToken cancellationToken = default) =>
            Task.FromResult(workArea.WorkAreaId == workAreaId ? workArea : null);
        public void Add(SeasonScope scope) => throw new NotSupportedException();
        public void Add(WorkAreaScope scope) => throw new NotSupportedException();
        public Task SaveChangesAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class FakeTaskRepository : ITaskRepository
    {
        public List<WorkTask> Items { get; } = [];
        public int SaveCalls { get; private set; }
        public Task<WorkTask?> GetByIdAsync(Guid taskId, CancellationToken cancellationToken = default) =>
            Task.FromResult<WorkTask?>(null);
        public Task<WorkTask?> GetByIdForUpdateAsync(Guid taskId, CancellationToken cancellationToken = default) =>
            Task.FromResult<WorkTask?>(null);
        public Task<(IReadOnlyList<WorkTask> Items, long TotalItems)> GetPagedByWorkAreaAsync(
            Guid workAreaId, TaskState? status, TaskType? taskType, int page, int size, string? sort,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<(IReadOnlyList<WorkTask>, long)>(([], 0));
        public void Add(WorkTask task) => Items.Add(task);
        public Task SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveCalls++;
            return Task.CompletedTask;
        }
    }
}

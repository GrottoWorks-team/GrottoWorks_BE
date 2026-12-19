using BuildingBlocks.Security;
using TaskExecution.Application.Assignments;
using TaskExecution.Application.Events;
using TaskExecution.Application.Scopes;
using TaskExecution.Application.Tasks;
using TaskExecution.Application.Users;
using TaskExecution.Contracts.Events;
using TaskExecution.Domain.Assignments;
using TaskExecution.Domain.Scopes;
using TaskExecution.Domain.Tasks;
using TaskState = TaskExecution.Domain.Tasks.TaskStatus;

namespace TaskExecution.UnitTests.Application;

internal sealed class AssignmentTestFixture
{
    public Guid VolunteerId { get; } = Guid.NewGuid();

    /// <summary>26/11/2026: a purchase task is given to a parish-committee user, never to a volunteer.</summary>
    public Guid BuyerId { get; } = Guid.NewGuid();

    public TestUser User { get; } = new();
    public WorkTask Task { get; }
    public WorkAreaScope Area { get; }
    public SeasonScope Season { get; }
    public TestAssignments Store { get; } = new();
    public TestUsers Identity { get; } = new();
    public TestEvents Events { get; } = new();
    public TestSupportLifecycle Support {get;}=new();
    public TestSupportTaskLink SupportLink { get; } = new();
    public AssignmentService Service { get; }

    public AssignmentTestFixture(Guid? areaCommunityId = null, Guid? volunteerCommunityId = null)
    {
        Season = SeasonScope.Create(Guid.NewGuid(), User.ParishId!.Value, new DateOnly(2026,10,1),
            new DateOnly(2027,1,15), SeasonScopeStatus.Planning,1,DateTimeOffset.UtcNow);
        Area = WorkAreaScope.Create(Guid.NewGuid(),Season.SeasonId,User.ParishId.Value,"Area",areaCommunityId,
            User.UserId,null,null,null,WorkAreaScopeStatus.Planned,1,DateTimeOffset.UtcNow);
        Task = WorkTask.CreateOpen(Guid.NewGuid(),Area.WorkAreaId,User.UserId,"Task",null,null,
            TaskPriority.Medium,60,1,null,new DateTimeOffset(2026,12,20,17,0,0,TimeSpan.Zero),DateTimeOffset.UtcNow);
        Identity.Items[User.UserId] = new(User.UserId,"Leader","ACTIVE","LEADER",User.ParishId,null,[]);
        Identity.Items[VolunteerId] = new(VolunteerId,"Volunteer","ACTIVE","VOLUNTEER",User.ParishId,volunteerCommunityId,[]);
        Identity.Items[BuyerId] = new(BuyerId,"Buyer","ACTIVE","PARISH",User.ParishId,null,[]);
        Service = new AssignmentService(Store,new TestTasks(Task),new TaskScopeAccess(new TestScopes(Season,Area),User),
            new ActiveUserAccess(Identity,User),User,new TaskEventRecorder(Events,User,new TestCorrelation()),Support,SupportLink);
    }

    /// <summary>Whoever receives the direct assignment — a volunteer by default, the parish buyer for purchase tasks.</summary>
    public Guid Invitee { get; set; }

    public AssignVolunteerCommand Command() => new(Task.Id,Invitee == Guid.Empty ? VolunteerId : Invitee,null,false,false,null);

    public TaskExecution.Application.Attendance.AttendanceService Attendance(TaskExecution.Application.Attendance.IAttendanceStore store) =>
        new(store,Store,new TestTasks(Task),new TaskScopeAccess(new TestScopes(Season,Area),User),
            new ActiveUserAccess(Identity,User),User,new TaskEventRecorder(Events,User,new TestCorrelation()));

    /// <summary>08/12/2026: the same person acts as the area's material officer (read-only assignment list).</summary>
    public void ServeAsMaterialOfficer()
    {
        Area.Apply(Area.SeasonId, Area.ParishId, Area.Name, Area.CommunityId, Area.LeaderUserId, User.UserId,
            Area.StartDate, Area.Deadline, Area.Status, Area.SourceVersion + 1, DateTimeOffset.UtcNow);
        User.Role = "MO";
    }

    public TaskExecution.Application.Attendance.AttendanceAlertProcessor Alerts(TaskExecution.Application.Attendance.ILongOpenAttendanceStore alerts,
        TaskExecution.Application.Attendance.IAttendanceStore store) => new(alerts,store,Store,new TestTasks(Task),new TestScopes(Season,Area),
            new TaskEventRecorder(Events,User,new TestCorrelation()),new());

    internal sealed class TestUser : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public Guid UserId { get; set; } = Guid.NewGuid();
        public string Role { get; set; } = "LEADER";
        public Guid? ParishId { get; set; } = Guid.NewGuid();
        public Guid? CommunityId => null;
    }
    internal sealed class TestAssignments : IAssignmentStore
    {
        private readonly SemaphoreSlim _gate = new(1,1);
        public List<TaskAssignment> Items { get; } = [];
        public bool ScheduleConflict { get; set; }
        public int Saves { get; private set; }
        public int FreshReads {get;private set;}
        public bool FreshReadInsideTransaction {get;private set;}
        private bool inTransaction;
        public async Task<T> InTaskTransactionAsync<T>(Guid id,Func<Task<T>> action,CancellationToken ct)
        {
            await _gate.WaitAsync(ct);
            inTransaction=true;
            try { return await action(); }
            finally { inTransaction=false;_gate.Release(); }
        }
        public Task<IReadOnlyList<TaskAssignment>> ListAsync(Guid id,CancellationToken ct) =>
            System.Threading.Tasks.Task.FromResult<IReadOnlyList<TaskAssignment>>(Items.Where(row=>row.TaskId==id).ToList());
        public Task<IReadOnlyList<TaskAssignment>> ListForVolunteerAsync(Guid volunteerId,CancellationToken ct) =>
            System.Threading.Tasks.Task.FromResult<IReadOnlyList<TaskAssignment>>(Items.Where(row=>row.VolunteerId==volunteerId).ToList());
        public Task<TaskAssignment?> GetAsync(Guid id,CancellationToken ct) =>
            System.Threading.Tasks.Task.FromResult(Items.SingleOrDefault(row=>row.Id==id));
        public Task<TaskAssignment?> GetForUpdateAsync(Guid id,CancellationToken ct)
        {FreshReads++;FreshReadInsideTransaction=inTransaction;return GetAsync(id,ct);}
        public Task<(IReadOnlyList<TaskAssignment> Items,long Total)> ApplicationsPageAsync(Guid id,int page,int size,bool descending,CancellationToken ct)
        {
            var rows = Items.Where(row => row.TaskId == id && row.Type == AssignmentType.Application).OrderBy(row=>row.RequestedAt).ThenBy(row=>row.Id).ToList();
            if (descending) rows.Reverse();
            return System.Threading.Tasks.Task.FromResult<(IReadOnlyList<TaskAssignment>,long)>((rows.Skip((page-1)*size).Take(size).ToList(),rows.Count));
        }
        public Task<bool> HasScheduleConflictAsync(Guid volunteer,Guid task,DateTimeOffset? start,DateTimeOffset end,CancellationToken ct) =>
            System.Threading.Tasks.Task.FromResult(ScheduleConflict);
        public void Add(TaskAssignment row) => Items.Add(row);
        public Task SaveAsync(CancellationToken ct) { Saves++; return System.Threading.Tasks.Task.CompletedTask; }
    }
    internal sealed class TestUsers : IIdentityUserLookup, IIdentityUserBatchLookup
    {
        public Dictionary<Guid,IdentityUser> Items { get; } = [];
        public Task<IdentityUser?> FindAsync(Guid id,CancellationToken ct=default) =>
            System.Threading.Tasks.Task.FromResult(Items.GetValueOrDefault(id));
        public Task<IReadOnlyDictionary<Guid,IdentityUser>> FindManyAsync(IReadOnlyCollection<Guid> ids,CancellationToken ct=default)=>
            System.Threading.Tasks.Task.FromResult<IReadOnlyDictionary<Guid,IdentityUser>>(Items.Where(item=>ids.Contains(item.Key)).ToDictionary());
    }
    internal sealed class TestEvents : ITaskEventOutbox
    {
        public List<TaskIntegrationEvent> Items { get; } = [];
        public void Add(TaskIntegrationEvent message) => Items.Add(message);
    }
    internal sealed class TestSupportLifecycle : TaskExecution.Application.Support.ISupportAssignmentLifecycle
    {        public List<TaskExecution.Domain.Support.SupportRequest> Rows {get;}=[];
        public Task CompleteAssignmentsAsync(IReadOnlyCollection<Guid> ids,DateTimeOffset now,CancellationToken ct)
        { foreach(var request in Rows) request.CompleteAssignments(ids,now);return System.Threading.Tasks.Task.CompletedTask; }
        public Task CancelAssignmentsAsync(IReadOnlyCollection<Guid> ids,DateTimeOffset now,CancellationToken ct)
        { foreach(var request in Rows) request.CancelAssignments(ids,now);return System.Threading.Tasks.Task.CompletedTask; }
        public Task RespondAsync(Guid id,bool accept,string? reason,DateTimeOffset now,CancellationToken ct)
        {Rows.Single(row=>row.Responses.Any(response=>response.Members.Any(member=>member.AssignmentId==id))).RespondToNomination(id,accept,reason,now);return System.Threading.Tasks.Task.CompletedTask;}
    }
    internal sealed class TestSupportTaskLink : TaskExecution.Application.Support.ISupportTaskLink
    {
        public bool HasOpen { get; set; }
        public bool HasOpenForArea { get; set; }
        public Task<bool> HasOpenStaffingPositionAsync(Guid taskId,CancellationToken cancellationToken) =>
            System.Threading.Tasks.Task.FromResult(HasOpen);
        public Task<bool> HasOpenStaffingForAreaAsync(Guid workAreaId,CancellationToken cancellationToken) =>
            System.Threading.Tasks.Task.FromResult(HasOpenForArea);
    }

    internal sealed class TestCorrelation : ITaskCorrelationContext { public string CorrelationId => "assignment-test"; }    internal sealed class TestScopes(SeasonScope season,WorkAreaScope area) : IScopeProjectionStore
    {
        public Task<SeasonScope?> GetSeasonAsync(Guid id,CancellationToken ct=default) => System.Threading.Tasks.Task.FromResult<SeasonScope?>(id == season.SeasonId ? season : null);
        public Task<WorkAreaScope?> GetWorkAreaAsync(Guid id,CancellationToken ct=default) => System.Threading.Tasks.Task.FromResult<WorkAreaScope?>(id == area.WorkAreaId ? area : null);
        public void Add(SeasonScope row) => throw new NotSupportedException();
        public void Add(WorkAreaScope row) => throw new NotSupportedException();
        public Task SaveChangesAsync(CancellationToken ct=default) => throw new NotSupportedException();
    }
    internal sealed class TestTasks(WorkTask task) : ITaskRepository
    {
        public int Saves { get; private set; }
        public List<WorkTask> Items { get; } = [task];
        public Task<WorkTask?> GetByIdAsync(Guid id,CancellationToken ct=default) =>
            System.Threading.Tasks.Task.FromResult(Items.SingleOrDefault(row => row.Id == id));
        public Task<WorkTask?> GetByIdForUpdateAsync(Guid id,CancellationToken ct=default) => GetByIdAsync(id,ct);
        public Task<(IReadOnlyList<WorkTask> Items,long TotalItems)> GetPagedByWorkAreaAsync(Guid area,TaskState? status,TaskType? type,int page,int size,string? sort,CancellationToken ct=default) => throw new NotSupportedException();
        public void Add(WorkTask row) => Items.Add(row);
        public Task SaveChangesAsync(CancellationToken ct=default)
        { Saves++; return System.Threading.Tasks.Task.CompletedTask; }
    }
}

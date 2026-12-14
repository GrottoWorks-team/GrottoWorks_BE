using Microsoft.EntityFrameworkCore;
using TaskExecution.Application.Attendance;
using TaskExecution.Domain.Attendance;

namespace TaskExecution.Infrastructure.Attendance;

public sealed partial class AttendanceStore
{
    public async Task<(IReadOnlyList<AttendanceRequestEntry> Items,long Total)> RequestsPageAsync(Guid areaId,AttendanceRequestStatus status,
        int page,int size,bool descending,CancellationToken ct)
    {
        var query=from request in db.AttendanceRequests.AsNoTracking()
                  join assignment in db.Assignments on request.AssignmentId equals assignment.Id
                  join task in db.Tasks on assignment.TaskId equals task.Id
                  where task.WorkAreaId==areaId && request.Status==status
                  select new { Request=request, TaskId=task.Id, TaskName=task.Name };
        var total=await query.LongCountAsync(ct);
        // EF không dịch được OrderBy trên record dựng bằng constructor (AttendanceRequestEntry),
        // nên sắp xếp trên anonymous type rồi map sang entry sau khi đã materialize.
        var sorted=descending ? query.OrderByDescending(r=>r.Request.RequestedAt).ThenBy(r=>r.Request.Id) : query.OrderBy(r=>r.Request.RequestedAt).ThenBy(r=>r.Request.Id);
        var rows=await sorted.Skip((page-1)*size).Take(size).ToListAsync(ct);
        return (rows.Select(r=>new AttendanceRequestEntry(r.Request,r.TaskId,r.TaskName)).ToList(),total);
    }

    public async Task<(IReadOnlyList<AttendanceRequestEntry> Items,long Total)> MyRequestsPageAsync(Guid volunteerId,AttendanceRequestStatus status,
        int page,int size,bool descending,CancellationToken ct)
    {
        var query=from request in db.AttendanceRequests.AsNoTracking()
                  join assignment in db.Assignments on request.AssignmentId equals assignment.Id
                  join task in db.Tasks on assignment.TaskId equals task.Id
                  where request.VolunteerId==volunteerId && request.Status==status
                  select new { Request=request, TaskId=task.Id, TaskName=task.Name };
        var total=await query.LongCountAsync(ct);
        var sorted=descending ? query.OrderByDescending(r=>r.Request.RequestedAt).ThenBy(r=>r.Request.Id) : query.OrderBy(r=>r.Request.RequestedAt).ThenBy(r=>r.Request.Id);
        var rows=await sorted.Skip((page-1)*size).Take(size).ToListAsync(ct);
        return (rows.Select(r=>new AttendanceRequestEntry(r.Request,r.TaskId,r.TaskName)).ToList(),total);
    }
}

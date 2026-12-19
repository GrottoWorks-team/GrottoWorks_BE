using BuildingBlocks.Security;
using BuildingBlocks.Web;
using Microsoft.AspNetCore.Mvc;
using TaskExecution.Api.Common;
using TaskExecution.Api.Requests;
using TaskExecution.Application.Attendance;

namespace TaskExecution.Api.Endpoints;

/// <summary>
/// 02/12/2026 — <c>closeAttendanceSession</c>: trưởng khu / ban hành giáo đóng phiên hộ khi TNV quên check-out.
/// </summary>
public static partial class AttendanceEndpoints
{
    public static void MapAttendanceCloseEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/attendance/{attendanceId:guid}/close", CloseAsync)
            .WithName("closeAttendanceSession").WithTags("Attendance")
            .RequireAuthorization(p => p.RequireRole(GrottoWorksRoles.Leader, GrottoWorksRoles.Parish))
            .Produces<ApiResponse<AttendanceDto>>().Produces<ProblemDetails>(400).Produces<ProblemDetails>(401)
            .Produces<ProblemDetails>(403).Produces<ProblemDetails>(404).Produces<ProblemDetails>(409)
            .Produces<ProblemDetails>(412).Produces<ProblemDetails>(422).Produces<ProblemDetails>(503);
    }

    private static async Task<IResult> CloseAsync(Guid attendanceId, ReasonCommandRequest request,
        [FromHeader(Name = "If-Match")] string? ifMatch, AttendanceService service, HttpContext context,
        CancellationToken ct)
    {
        var version = TaskVersionPrecondition.Resolve(request.Version, ifMatch, "ATTENDANCE_VERSION_MISMATCH");
        var result = await service.CloseSessionAsync(attendanceId, version, request.Reason!, ct);
        context.Response.Headers.ETag = $"\"{result.Version}\"";
        return Results.Ok(ApiResults.Ok(result, context));
    }
}

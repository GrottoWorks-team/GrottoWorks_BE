namespace TaskExecution.Api.Endpoints;

public static class TaskExecutionEndpoints
{
    public static void MapTaskExecutionEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapInternalTaskCountEndpoints();
        // 07/12/2026: kiểm tra đủ điều kiện chốt mùa (nhiệm vụ xong, yêu cầu hỗ trợ đóng).
        app.MapInternalCloseoutEndpoints();
        app.MapInternalSeasonArchiveLockEndpoints();
        // 03/12/2026: snapshot yêu cầu hỗ trợ cho Resource kiểm luật "quyên góp theo yêu cầu của MO".
        app.MapInternalSupportRequestEndpoints();
        app.MapTaskEndpoints();
        app.MapTaskReviewEndpoints();
        app.MapSpecialTaskEndpoints();
        app.MapTaskMaterialEndpoints();
        app.MapVolunteerMatchEndpoints();
        app.MapAssignmentEndpoints();
        app.MapTaskTeamLeaderEndpoints();
        app.MapApplicationEndpoints();
        app.MapMyTasksEndpoints();
        app.MapTaskLifecycleEndpoints();
        app.MapAttendanceEndpoints();
        app.MapAttendanceReviewEndpoints();
        app.MapCheckOutEndpoints();
        app.MapAttendanceCloseEndpoints();
        app.MapAttendanceQueryEndpoints();
        app.MapAttendanceCorrectionEndpoints();
        app.MapAttendanceCorrectionReviewEndpoints();
        app.MapLongOpenAttendanceEndpoints();
        app.MapSupportRequestEndpoints();
        app.MapSupportResponseEndpoints();
        app.MapSupportMemberReviewEndpoints();
        app.MapSupportMaterialReviewEndpoints();
        app.MapSupportClosureEndpoints();
        app.MapSupportSummaryEndpoints();
    }
}

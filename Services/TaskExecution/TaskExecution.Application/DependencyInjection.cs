using Microsoft.Extensions.DependencyInjection;
using TaskExecution.Application.Scopes;
using TaskExecution.Application.Tasks;

namespace TaskExecution.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<ApplySeasonScopeSnapshotHandler>();
        services.AddScoped<ApplyWorkAreaScopeSnapshotHandler>();
        services.AddScoped<TaskScopeAccess>();
        services.AddScoped<TaskExecution.Application.Users.ActiveUserAccess>();
        services.AddScoped<TaskExecution.Application.Assignments.AssignmentService>();
        services.AddScoped<TaskExecution.Application.Assignments.TaskTeamLeaderService>();
        services.AddScoped<TaskExecution.Application.Events.TaskEventRecorder>();
        services.AddScoped<GetTasksQueryHandler>();
        services.AddScoped<VolunteerTaskAreaGuard>();
        services.AddScoped<GetVolunteerMatchesHandler>();
        services.AddScoped<ReplaceTaskMaterialsHandler>();
        services.AddScoped<GetWorkAreaTaskCountsQueryHandler>();
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<MyTasksQueryHandler>();
        services.AddScoped<TaskExecution.Application.Attendance.AttendanceService>();
        services.AddScoped<TaskExecution.Application.Attendance.AttendanceQueries>();
        services.AddScoped<TaskExecution.Application.Attendance.LongOpenAttendanceQuery>();
        services.AddScoped<TaskExecution.Application.Attendance.AttendanceAlertProcessor>();
        services.AddScoped<TaskExecution.Application.Support.SupportRequestService>();
        services.AddScoped<TaskExecution.Application.Support.PublishSupportRequestHandler>();
        services.AddScoped<TaskExecution.Application.Support.SupportResponseHandler>();
        services.AddScoped<TaskExecution.Application.Support.ValidateSupportMaterialOffers>();
        services.AddScoped<TaskExecution.Application.Support.ListSupportResponsesHandler>();
        services.AddScoped<TaskExecution.Application.Support.ReviewSupportMemberHandler>();
        services.AddScoped<TaskExecution.Application.Support.ReviewSupportMaterialHandler>();
        services.AddScoped<TaskExecution.Application.Support.ApproveSupportMaterialSourceHandler>();
        services.AddScoped<TaskExecution.Application.Support.ReconcileSupportMaterialReceiptHandler>();
        services.AddScoped<TaskExecution.Application.Support.ListPendingSourceOffersHandler>();
        services.AddScoped<TaskExecution.Application.Support.SupportMaterialApprovalProcessor>();
        services.AddScoped<TaskExecution.Application.Support.SupportMaterialReviewEvents>();
        services.AddScoped<TaskExecution.Application.Support.SupportTransferSynchronization>();
        services.AddScoped<TaskExecution.Application.Support.SupportTransferReceiptIngestion>();
        services.AddScoped<TaskExecution.Application.Support.SupportDonationReceiptIngestion>();
        services.AddScoped<TaskExecution.Application.Support.SupportDirectAssignmentLink>();
        services.AddScoped<TaskExecution.Application.Support.CloseSupportRequestHandler>();
        services.AddScoped<TaskExecution.Application.Support.FulfillSupportRequestHandler>();
        services.AddScoped<TaskExecution.Application.Support.GetSupportSummaryHandler>();
        services.AddScoped<GetTaskQueryHandler>();
        services.AddScoped<CreateTaskCommandHandler>();
        services.AddScoped<TaskReviewService>();
        services.AddScoped<SpecialTaskService>();
        services.AddScoped<UpdateTaskCommandHandler>();
        services.AddScoped<ReplaceCompletionCriteriaCommandHandler>();
        services.AddScoped<ReplaceTaskSkillsCommandHandler>();
        services.AddScoped<ReadyTaskCommandHandler>();
        services.AddScoped<TaskStartService>();
        return services;
    }
}

using System.ComponentModel.DataAnnotations;
using BuildingBlocks.Security;
using BuildingBlocks.Web;
using Microsoft.AspNetCore.Mvc;
using TaskExecution.Application.Assignments;
using TaskExecution.Api.Common;
using TaskExecution.Api.Requests;

namespace TaskExecution.Api.Endpoints;

public sealed class CreateAssignmentRequest : IValidatableObject
{
    [Required] public Guid? VolunteerId { get; init; }
    [StringLength(2000)] public string? Note { get; init; }
    public bool OverrideCapacity { get; init; }
    public bool OverrideSkillMismatch { get; init; }
    [StringLength(500)] public string? OverrideReason { get; init; }
    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (VolunteerId == Guid.Empty) yield return new("Volunteer ID must not be empty.", [nameof(VolunteerId)]);
        if ((OverrideCapacity || OverrideSkillMismatch) && string.IsNullOrWhiteSpace(OverrideReason))
            yield return new("Override reason is required.", [nameof(OverrideReason)]);
    }
}

public static class AssignmentEndpoints
{
    public static void MapAssignmentEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1").WithTags("Tasks").RequireAuthorization();
        group.MapPost("/tasks/{taskId:guid}/assignments", AssignAsync).WithName("assignVolunteer")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Leader))
            .Produces<ApiResponse<AssignmentDto>>(201).Produces<ProblemDetails>(400).Produces<ProblemDetails>(401)
            .Produces<ProblemDetails>(403).Produces<ProblemDetails>(404).Produces<ProblemDetails>(409)
            .Produces<ProblemDetails>(412).Produces<ProblemDetails>(422).Produces<ProblemDetails>(503);
        group.MapGet("/tasks/{taskId:guid}/assignments", ListAsync).WithName("listTaskAssignments")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Leader, GrottoWorksRoles.MaterialOfficer))
            .Produces<ApiResponse<IReadOnlyList<AssignmentDto>>>().Produces<ProblemDetails>(400)
            .Produces<ProblemDetails>(401).Produces<ProblemDetails>(403).Produces<ProblemDetails>(404);
        group.MapGet("/users/me/assignments", MyAssignmentsAsync).WithName("listMyAssignments")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Volunteer, GrottoWorksRoles.Parish))
            .Produces<ApiResponse<IReadOnlyList<AssignmentDto>>>().Produces<ProblemDetails>(401);
        // 03/12/2026: đơn đăng ký của chính TNV (app mobile đọc trạng thái thật, bỏ cache cục bộ).
        group.MapGet("/users/me/applications", MyApplicationsAsync).WithName("listMyApplications")
            .WithDescription("Returns the volunteer's own task applications (APPLICATION assignments) with their status.")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Volunteer, GrottoWorksRoles.Parish))
            .Produces<ApiResponse<IReadOnlyList<TaskApplicationDto>>>().Produces<ProblemDetails>(401);
        group.MapPost("/task-assignments/{assignmentId:guid}/accept", AcceptAsync).WithName("acceptTaskAssignment")
            .RequireAuthorization(policy=>policy.RequireRole(GrottoWorksRoles.Volunteer, GrottoWorksRoles.Parish))
            .Produces<ApiResponse<AssignmentDto>>().Produces<ProblemDetails>(400).Produces<ProblemDetails>(401)
            .Produces<ProblemDetails>(403).Produces<ProblemDetails>(404).Produces<ProblemDetails>(409)
            .Produces<ProblemDetails>(412).Produces<ProblemDetails>(422).Produces<ProblemDetails>(503);
        group.MapPost("/task-assignments/{assignmentId:guid}/decline", DeclineAsync).WithName("declineTaskAssignment")
            .RequireAuthorization(policy=>policy.RequireRole(GrottoWorksRoles.Volunteer, GrottoWorksRoles.Parish))
            .Produces<ApiResponse<AssignmentDto>>().Produces<ProblemDetails>(400).Produces<ProblemDetails>(401)
            .Produces<ProblemDetails>(403).Produces<ProblemDetails>(404).Produces<ProblemDetails>(409)
            .Produces<ProblemDetails>(412).Produces<ProblemDetails>(422).Produces<ProblemDetails>(503);

        // P2-2 (01/12/2026): trưởng khu ghi nhận thành viên đã nhận việc nhưng không đến → trả lại suất cho người khác.
        group.MapPost("/task-assignments/{assignmentId:guid}/no-show", NoShowAsync).WithName("markTaskAssignmentNoShow")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Leader))
            .Accepts<ReasonCommandRequest>("application/json")
            .Produces<ApiResponse<AssignmentDto>>().Produces<ProblemDetails>(400).Produces<ProblemDetails>(401)
            .Produces<ProblemDetails>(403).Produces<ProblemDetails>(404).Produces<ProblemDetails>(409)
            .Produces<ProblemDetails>(412).Produces<ProblemDetails>(422);
    }

    private static async Task<IResult> NoShowAsync(Guid assignmentId, ReasonCommandRequest request,
        [FromHeader(Name="If-Match")] string? ifMatch, AssignmentService service, HttpContext context, CancellationToken cancellationToken)
    {
        var version = TaskVersionPrecondition.Resolve(request.Version,ifMatch,"TASK_ASSIGNMENT_VERSION_MISMATCH");
        var result = await service.MarkNoShowAsync(assignmentId, request.Reason!, version, cancellationToken);
        context.Response.Headers.ETag=$"\"{result.Version}\"";
        return Results.Ok(ApiResults.Ok(result,context));
    }

    private static async Task<IResult> AssignAsync(Guid taskId, CreateAssignmentRequest request,
        AssignmentService service, HttpContext context, CancellationToken cancellationToken)
    {
        var result = await service.AssignAsync(new AssignVolunteerCommand(taskId, request.VolunteerId!.Value,
            request.Note, request.OverrideCapacity, request.OverrideSkillMismatch, request.OverrideReason), cancellationToken);
        context.Response.Headers.ETag = $"\"{result.Version}\"";
        return Results.Json(ApiResults.Ok(result, context), statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> ListAsync(Guid taskId, AssignmentService service,
        HttpContext context, CancellationToken cancellationToken) =>
        Results.Ok(ApiResults.Ok(await service.ListAsync(taskId, cancellationToken), context));

    /// <summary>TNV xem phân công/đơn đăng ký của chính mình — kèm `id` + `version` để accept/decline.</summary>
    private static async Task<IResult> MyAssignmentsAsync(AssignmentService service,
        HttpContext context, CancellationToken cancellationToken) =>
        Results.Ok(ApiResults.Ok(await service.MyAssignmentsAsync(cancellationToken), context));

    /// <summary>03/12/2026: đơn đăng ký của chính TNV (chỉ APPLICATION) — app mobile hiển thị trạng thái thật.</summary>
    private static async Task<IResult> MyApplicationsAsync(AssignmentService service,
        HttpContext context, CancellationToken cancellationToken) =>
        Results.Ok(ApiResults.Ok(await service.MyApplicationsAsync(cancellationToken), context));

    private static async Task<IResult> AcceptAsync(Guid assignmentId,
        [FromBody(EmptyBodyBehavior=Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] VersionedCommandRequest? request,
        [FromHeader(Name="If-Match")] string? ifMatch, AssignmentService service, HttpContext context, CancellationToken cancellationToken)
    {
        var version = TaskVersionPrecondition.Resolve(request?.Version,ifMatch,"TASK_ASSIGNMENT_VERSION_MISMATCH");
        var result = await service.RespondAsync(assignmentId,true,null,version,cancellationToken);
        context.Response.Headers.ETag=$"\"{result.Version}\"";
        return Results.Ok(ApiResults.Ok(result,context));
    }

    private static async Task<IResult> DeclineAsync(Guid assignmentId, ReasonCommandRequest request,
        [FromHeader(Name="If-Match")] string? ifMatch, AssignmentService service, HttpContext context, CancellationToken cancellationToken)
    {
        var version = TaskVersionPrecondition.Resolve(request.Version,ifMatch,"TASK_ASSIGNMENT_VERSION_MISMATCH");
        var result = await service.RespondAsync(assignmentId,false,request.Reason,version,cancellationToken);
        context.Response.Headers.ETag=$"\"{result.Version}\"";
        return Results.Ok(ApiResults.Ok(result,context));
    }
}

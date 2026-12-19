using BuildingBlocks.Pagination;
using BuildingBlocks.Security;
using BuildingBlocks.Web;
using BuildingBlocks.Web.Exceptions;
using Microsoft.AspNetCore.Mvc;
using TaskExecution.Api.Common;
using TaskExecution.Api.Requests;
using TaskExecution.Application.Tasks;
using TaskExecution.Domain.Tasks;
using TaskState = TaskExecution.Domain.Tasks.TaskStatus;

namespace TaskExecution.Api.Endpoints;

public static class TaskEndpoints
{
    private static readonly string[] SortFields = ["name", "deadline", "status", "priority", "createdAt"];

    public static void MapTaskEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1").RequireAuthorization().WithTags("Tasks");

        group.MapGet("/work-areas/{workAreaId:guid}/tasks", ListTasksAsync)
            .WithName("listTasks")
            .Produces<PagedResponse<TaskDto>>()
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status403Forbidden)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound);

        group.MapGet("/tasks/{taskId:guid}", GetTaskAsync)
            .WithName("getTask")
            .Produces<ApiResponse<TaskDto>>()
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status403Forbidden)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound);

        group.MapPost("/work-areas/{workAreaId:guid}/tasks", CreateTaskAsync)
            .WithName("createTask")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Leader))
            .Produces<ApiResponse<TaskDto>>(StatusCodes.Status201Created)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status403Forbidden)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status409Conflict)
            .Produces<ProblemDetails>(StatusCodes.Status422UnprocessableEntity);

        group.MapPatch("/tasks/{taskId:guid}", UpdateTaskAsync)
            .WithName("updateTask")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Leader))
            .Produces<ApiResponse<TaskDto>>()
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status403Forbidden)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status409Conflict)
            .Produces<ProblemDetails>(StatusCodes.Status412PreconditionFailed)
            .Produces<ProblemDetails>(StatusCodes.Status422UnprocessableEntity);

        group.MapGet("/tasks/{taskId:guid}/start-eligibility", GetStartEligibilityAsync)
            .WithName("getTaskStartEligibility")
            .WithDescription("Checks whether a NOT_STARTED work or corrective task in an ACTIVE season can be started. Readable by the assigned Leader and by volunteers assigned to the task (advisory warnings). Staffing, materials and early start are advisory warnings.")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Leader, GrottoWorksRoles.Volunteer))
            .Produces<ApiResponse<TaskStartEligibility>>()
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(503);

        group.MapPost("/tasks/{taskId:guid}/start", StartTaskAsync)
            .WithName("startTask")
            .WithDescription("Starts the task and returns any advisory warnings. Repeating Start on an IN_PROGRESS work or corrective task returns the current task and ETag without another transition.")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Leader))
            .Produces<ApiResponse<TaskStartResult>>()
            .ProducesProblem(400).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404)
            .ProducesProblem(409).ProducesProblem(412).ProducesProblem(422).ProducesProblem(503);

        group.MapPut("/tasks/{taskId:guid}/completion-criteria", ReplaceCompletionCriteriaAsync)
            .WithName("replaceCompletionCriteria")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Leader))
            .Produces<ApiResponse<TaskDto>>()
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status403Forbidden)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status409Conflict)
            .Produces<ProblemDetails>(StatusCodes.Status412PreconditionFailed)
            .Produces<ProblemDetails>(StatusCodes.Status422UnprocessableEntity);

        group.MapPut("/tasks/{taskId:guid}/skills", ReplaceTaskSkillsAsync)
            .WithName("replaceTaskSkills")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Leader))
            .Produces<ApiResponse<TaskDto>>()
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status403Forbidden)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status409Conflict)
            .Produces<ProblemDetails>(StatusCodes.Status412PreconditionFailed)
            .Produces<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)
            .Produces<ProblemDetails>(StatusCodes.Status503ServiceUnavailable);

        group.MapPost("/tasks/{taskId:guid}/ready", ReadyTaskAsync)
            .WithName("markTaskReady")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Leader))
            .Produces<ApiResponse<TaskDto>>()
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status401Unauthorized)
            .Produces<ProblemDetails>(StatusCodes.Status403Forbidden)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status409Conflict)
            .Produces<ProblemDetails>(StatusCodes.Status412PreconditionFailed)
            .Produces<ProblemDetails>(StatusCodes.Status422UnprocessableEntity);
    }

    private static async Task<IResult> ListTasksAsync(
        Guid workAreaId,
        string? status,
        string? taskType,
        HttpContext httpContext,
        GetTasksQueryHandler handler,
        VolunteerTaskAreaGuard volunteerGuard,
        CancellationToken cancellationToken)
    {
        var pagination = PaginationRequest.FromQuery(httpContext.Request.Query, SortFields);
        var query = new GetTasksQuery(
            workAreaId,
            ParseEnum<TaskState>(status, "status"),
            ParseEnum<TaskType>(taskType, "taskType"),
            pagination.Page,
            pagination.Size,
            pagination.Sort);

        // 03/12/2026: TNV chỉ đọc việc của khu thuộc cộng đoàn mình (hoặc khu đang xin hỗ trợ nhân lực).
        await volunteerGuard.EnsureCanReadTasksAsync(workAreaId, cancellationToken);

        var (items, page) = await handler.HandleAsync(query, cancellationToken);
        return Results.Ok(ApiResults.Page(items, page.TotalItems, page.Page, page.Size, httpContext));
    }

    private static async Task<IResult> GetTaskAsync(
        Guid taskId,
        HttpContext httpContext,
        GetTaskQueryHandler handler,
        VolunteerTaskAreaGuard volunteerGuard,
        CancellationToken cancellationToken)
    {
        var task = await handler.HandleAsync(taskId, cancellationToken);
        // 03/12/2026: TNV không mở được chi tiết nhiệm vụ của khu khác cộng đoàn (trừ việc của chính mình).
        await volunteerGuard.EnsureCanReadTaskAsync(taskId, task.WorkAreaId, cancellationToken);
        httpContext.Response.Headers.ETag = $"\"{task.Version}\"";
        return Results.Ok(ApiResults.Ok(task, httpContext));
    }

    private static async Task<IResult> CreateTaskAsync(
        Guid workAreaId,
        CreateTaskRequest request,
        HttpContext httpContext,
        CreateTaskCommandHandler handler,
        CancellationToken cancellationToken)
    {
        var task = await handler.HandleAsync(
            new CreateTaskCommand(
                workAreaId,
                request.Name,
                request.Description,
                request.CompletionCriteria,
                request.Priority!.Value,
                request.EstimatedMinutes!.Value,
                request.RequiredVolunteers,
                request.StartAt,
                request.Deadline!.Value,
                request.TaskType ?? TaskType.Work,
                request.WorkInstructions),
            cancellationToken);

        httpContext.Response.Headers.ETag = $"\"{task.Version}\"";
        return Results.Created($"/api/v1/tasks/{task.Id}", ApiResults.Ok(task, httpContext));
    }

    private static async Task<IResult> UpdateTaskAsync(
        Guid taskId,
        UpdateTaskRequest request,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        HttpContext httpContext,
        UpdateTaskCommandHandler handler,
        CancellationToken cancellationToken)
    {
        if (!TaskVersionPrecondition.TryParse(ifMatch, out var expectedVersion))
        {
            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Invalid If-Match header",
                detail: "If-Match must contain a positive integer version.",
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = "INVALID_IF_MATCH",
                    ["correlationId"] = CorrelationIdMiddlewareExtensions.GetCorrelationId(httpContext),
                    ["traceId"] = httpContext.TraceIdentifier
                });
        }

        var task = await handler.HandleAsync(
            new UpdateTaskCommand(
                taskId,
                request.Name,
                request.Description,
                request.CompletionCriteria,
                request.Priority,
                request.EstimatedMinutes,
                request.RequiredVolunteers,
                request.StartAt,
                request.Deadline,
                expectedVersion,
                request.WorkInstructions),
            cancellationToken);

        httpContext.Response.Headers.ETag = $"\"{task.Version}\"";
        return Results.Ok(ApiResults.Ok(task, httpContext));
    }

    private static async Task<IResult> ReplaceCompletionCriteriaAsync(
        Guid taskId,
        ReplaceCompletionCriteriaRequest request,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        HttpContext httpContext,
        ReplaceCompletionCriteriaCommandHandler handler,
        CancellationToken cancellationToken)
    {
        if (!TaskVersionPrecondition.TryParse(ifMatch, out var expectedVersion))
        {
            return InvalidIfMatch(httpContext);
        }

        var task = await handler.HandleAsync(
            new ReplaceCompletionCriteriaCommand(
                taskId,
                request.CompletionCriteria,
                expectedVersion),
            cancellationToken);

        httpContext.Response.Headers.ETag = $"\"{task.Version}\"";
        return Results.Ok(ApiResults.Ok(task, httpContext));
    }

    private static async Task<IResult> ReplaceTaskSkillsAsync(
        Guid taskId,
        IReadOnlyList<TaskSkillRequest> request,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        HttpContext httpContext,
        ReplaceTaskSkillsCommandHandler handler,
        CancellationToken cancellationToken)
    {
        if (!TaskVersionPrecondition.TryParse(ifMatch, out var expectedVersion))
        {
            return InvalidIfMatch(httpContext);
        }

        var requirements = request
            .Select(item => new TaskSkillRequirement(
                item.SkillId,
                item.RequiredSkillLevel,
                item.RequiredVolunteerCount))
            .ToList();

        var task = await handler.HandleAsync(
            new ReplaceTaskSkillsCommand(taskId, requirements, expectedVersion),
            cancellationToken);

        httpContext.Response.Headers.ETag = $"\"{task.Version}\"";
        return Results.Ok(ApiResults.Ok(task, httpContext));
    }

    private static async Task<IResult> ReadyTaskAsync(
        Guid taskId,
        [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] VersionedCommandRequest? request,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        HttpContext httpContext,
        ReadyTaskCommandHandler handler,
        CancellationToken cancellationToken)
    {
        var expectedVersion = TaskVersionPrecondition.Resolve(request?.Version, ifMatch);
        var task = await handler.HandleAsync(
            new ReadyTaskCommand(taskId, expectedVersion),
            cancellationToken);

        httpContext.Response.Headers.ETag = $"\"{task.Version}\"";
        return Results.Ok(ApiResults.Ok(task, httpContext));
    }

    private static async Task<IResult> GetStartEligibilityAsync(
        Guid taskId, TaskStartService service, HttpContext context, CancellationToken ct) =>
        Results.Ok(ApiResults.Ok(await service.GetEligibilityAsync(taskId, ct), context));

    private static async Task<IResult> StartTaskAsync(
        Guid taskId,
        [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] VersionedCommandRequest? request,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        TaskStartService service, HttpContext context, CancellationToken ct)
    {
        var result = await service.StartAsync(taskId, TaskVersionPrecondition.Resolve(request?.Version, ifMatch), ct);
        context.Response.Headers.ETag = $"\"{result.Task.Version}\"";
        return Results.Ok(ApiResults.Ok(result, context));
    }

    private static IResult InvalidIfMatch(HttpContext httpContext) =>
        Results.Problem(
            statusCode: StatusCodes.Status400BadRequest,
            title: "Invalid If-Match header",
            detail: "If-Match must contain a positive integer version.",
            extensions: new Dictionary<string, object?>
            {
                ["code"] = "INVALID_IF_MATCH",
                ["correlationId"] = CorrelationIdMiddlewareExtensions.GetCorrelationId(httpContext),
                ["traceId"] = httpContext.TraceIdentifier
            });

    private static TEnum? ParseEnum<TEnum>(string? value, string field)
        where TEnum : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var normalized = value.Trim().Replace("_", string.Empty);
        if (Enum.TryParse<TEnum>(normalized, ignoreCase: true, out var parsed))
        {
            return parsed;
        }

        throw new DomainException(
            "INVALID_FILTER_VALUE",
            $"'{field}' has an unsupported value '{value}'.",
            StatusCodes.Status400BadRequest);
    }
}

using BuildingBlocks.Pagination;
using BuildingBlocks.Security;
using BuildingBlocks.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using ParishCoordination.Api.Requests;
using ParishCoordination.Application.WorkAreas.Commands.AssignMaterialOfficer;
using ParishCoordination.Application.WorkAreas.Commands.AssignWorkAreaCommunity;
using ParishCoordination.Application.WorkAreas.Commands.AssignWorkAreaLeader;
using ParishCoordination.Application.WorkAreas.Commands.ConfirmNoWork;
using ParishCoordination.Application.WorkAreas.Commands.CreateWorkArea;
using ParishCoordination.Application.WorkAreas.Commands.UpdateWorkArea;
using ParishCoordination.Application.WorkAreas;
using ParishCoordination.Application.WorkAreas.Queries.GetWorkArea;
using ParishCoordination.Application.WorkAreas.Queries.GetWorkAreaProgress;
using ParishCoordination.Application.WorkAreas.Queries.ListWorkAreas;

namespace ParishCoordination.Api.Endpoints;

public static class WorkAreaEndpoints
{
    public static void MapWorkAreaEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/seasons/{seasonId}/work-areas", ListWorkAreasAsync)
            .WithName("listWorkAreas")
            .WithTags("Parish")
            .RequireAuthorization()
            .Produces<PagedResponse<WorkAreaDto>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        app.MapGet("/api/v1/work-areas/{workAreaId}", GetWorkAreaAsync)
            .WithName("getWorkArea")
            .WithTags("Parish")
            .RequireAuthorization()
            .Produces<ApiResponse<WorkAreaDto>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        app.MapGet("/api/v1/work-areas/{workAreaId}/progress", GetWorkAreaProgressAsync)
            .WithName("getWorkAreaProgress")
            .WithTags("Parish")
            .RequireAuthorization(policy => policy.RequireRole(
                GrottoWorksRoles.Admin, GrottoWorksRoles.Parish, GrottoWorksRoles.Community,
                GrottoWorksRoles.Leader))
            .Produces<ApiResponse<WorkAreaProgressDto>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        app.MapPost("/api/v1/seasons/{seasonId}/work-areas", CreateWorkAreaAsync)
            .WithName("createWorkArea")
            .WithTags("Parish")
            .RequireAuthorization(policy => policy.RequireRole(
                GrottoWorksRoles.Admin,
                GrottoWorksRoles.Parish, GrottoWorksRoles.Community))
            .Produces<ApiResponse<WorkAreaDto>>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity);

        app.MapPatch("/api/v1/work-areas/{workAreaId}", UpdateWorkAreaAsync)
            .WithName("updateWorkArea")
            .WithTags("Parish")
            .RequireAuthorization(policy => policy.RequireRole(
                GrottoWorksRoles.Admin,
                GrottoWorksRoles.Parish, GrottoWorksRoles.Community,
                GrottoWorksRoles.Leader))
            .Accepts<UpdateWorkAreaRequest>("application/json")
            .Produces<ApiResponse<WorkAreaDto>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity);

        app.MapPut("/api/v1/work-areas/{workAreaId}/community", AssignWorkAreaCommunityAsync)
            .WithName("assignWorkAreaCommunity")
            .WithTags("Parish")
            .RequireAuthorization(policy => policy.RequireRole(GrottoWorksRoles.Admin))
            .Accepts<AssignWorkAreaCommunityRequest>("application/json")
            .Produces<ApiResponse<WorkAreaDto>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity);

        app.MapPut("/api/v1/work-areas/{workAreaId}/leader", AssignWorkAreaLeaderAsync)
            .WithName("assignWorkAreaLeader")
            .WithTags("Parish")
            .RequireAuthorization(policy => policy.RequireRole(
                GrottoWorksRoles.Admin,
                GrottoWorksRoles.Parish, GrottoWorksRoles.Community))
            .Accepts<AssignUserRequest>("application/json")
            .Produces<ApiResponse<WorkAreaDto>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        app.MapPut("/api/v1/work-areas/{workAreaId}/material-officer", AssignMaterialOfficerAsync)
            .WithName("assignMaterialOfficer")
            .WithTags("Parish")
            .RequireAuthorization(policy => policy.RequireRole(
                GrottoWorksRoles.Admin,
                GrottoWorksRoles.Parish, GrottoWorksRoles.Community))
            .Accepts<AssignUserRequest>("application/json")
            .Produces<ApiResponse<WorkAreaDto>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        // P1-3 (01/12/2026): a work area that raises no task can still enter the readiness review.
        app.MapPost("/api/v1/work-areas/{workAreaId}/confirm-no-work", ConfirmNoWorkAsync)
            .WithName("confirmWorkAreaNoWork")
            .WithTags("Parish")
            .RequireAuthorization(policy => policy.RequireRole(
                GrottoWorksRoles.Admin,
                GrottoWorksRoles.Parish, GrottoWorksRoles.Community))
            .Produces<ApiResponse<WorkAreaDto>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed);
    }

    private static async Task<IResult> ConfirmNoWorkAsync(
        Guid workAreaId,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        HttpContext httpContext,
        ConfirmNoWorkCommandHandler commandHandler,
        CancellationToken cancellationToken)
    {
        if (!TryParseExpectedVersion(ifMatch, out var expectedVersion))
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status400BadRequest,
                "Invalid If-Match header",
                "If-Match must contain a positive integer version.",
                "INVALID_IF_MATCH");
        }

        var result = await commandHandler.HandleAsync(
            new ConfirmNoWorkCommand(workAreaId, expectedVersion),
            cancellationToken);

        if (result.Outcome == ConfirmNoWorkOutcome.WorkAreaNotFound)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status404NotFound,
                "Work area not found",
                $"Work area with ID '{workAreaId}' was not found.",
                "WORK_AREA_NOT_FOUND");
        }

        if (result.Outcome == ConfirmNoWorkOutcome.SeasonNotFound)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status404NotFound,
                "Season not found",
                "The season that owns this work area was not found.",
                "SEASON_NOT_FOUND");
        }

        if (result.Outcome == ConfirmNoWorkOutcome.SeasonInvalidState)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status409Conflict,
                "Season cannot be changed",
                "Completed or archived seasons are read-only.",
                "SEASON_INVALID_STATE");
        }

        if (result.Outcome == ConfirmNoWorkOutcome.InvalidState)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status409Conflict,
                "Work area cannot be confirmed",
                "Only a planned or in-progress work area can be confirmed as having no work.",
                "WORK_AREA_INVALID_STATE");
        }

        if (result.Outcome == ConfirmNoWorkOutcome.VersionMismatch)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status412PreconditionFailed,
                "Version mismatch",
                "The work area changed; reload it and try again.",
                "VERSION_MISMATCH");
        }

        SetETag(httpContext, result.WorkArea!.Version);
        return Results.Ok(ApiResults.Ok(result.WorkArea, httpContext));
    }

    private static async Task<IResult> ListWorkAreasAsync(
        Guid seasonId,
        HttpContext httpContext,
        ListWorkAreasQueryHandler queryHandler,
        CancellationToken cancellationToken)
    {
        var pagination = PaginationRequest.FromQuery(
            httpContext.Request.Query,
            "name",
            "workAreaName",
            "status");

        var result = await queryHandler.HandleAsync(
            new ListWorkAreasQuery(
                seasonId,
                pagination.Page,
                pagination.Size,
                pagination.Sort ?? "workAreaName,asc"),
            cancellationToken);

        if (result is null)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status404NotFound,
                "Season not found",
                $"Season with ID '{seasonId}' was not found.",
                "SEASON_NOT_FOUND");
        }

        return Results.Ok(
            ApiResults.Page(
                result.Items,
                result.TotalItems,
                pagination.Page,
                pagination.Size,
                httpContext));
    }

    private static async Task<IResult> GetWorkAreaAsync(
        Guid workAreaId,
        HttpContext httpContext,
        GetWorkAreaQueryHandler queryHandler,
        CancellationToken cancellationToken)
    {
        var workArea = await queryHandler.HandleAsync(
            new GetWorkAreaQuery(workAreaId),
            cancellationToken);

        if (workArea is null)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status404NotFound,
                "Work area not found",
                $"Work area with ID '{workAreaId}' was not found.",
                "WORK_AREA_NOT_FOUND");
        }

        SetETag(httpContext, workArea.Version);

        return Results.Ok(ApiResults.Ok(workArea, httpContext));
    }

    private static async Task<IResult> GetWorkAreaProgressAsync(
        Guid workAreaId,
        HttpContext httpContext,
        GetWorkAreaProgressQueryHandler queryHandler,
        CancellationToken cancellationToken)
    {
        var result = await queryHandler.HandleAsync(
            new GetWorkAreaProgressQuery(workAreaId),
            cancellationToken);

        if (result.Outcome == GetWorkAreaProgressOutcome.WorkAreaNotFound)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status404NotFound,
                "Work area not found",
                $"Work area with ID '{workAreaId}' was not found.",
                "WORK_AREA_NOT_FOUND");
        }

        if (result.Outcome == GetWorkAreaProgressOutcome.SeasonNotFound)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status404NotFound,
                "Season not found",
                "The season that owns this work area was not found.",
                "SEASON_NOT_FOUND");
        }

        if (result.Outcome == GetWorkAreaProgressOutcome.TaskExecutionUnavailable)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status503ServiceUnavailable,
                "TaskExecution service unavailable",
                "Work area progress cannot be calculated because TaskExecution is unavailable.",
                "TASK_EXECUTION_SERVICE_UNAVAILABLE");
        }

        return Results.Ok(ApiResults.Ok(result.Progress!, httpContext));
    }

    private static async Task<IResult> CreateWorkAreaAsync(
        Guid seasonId,
        CreateWorkAreaRequest request,
        HttpContext httpContext,
        CreateWorkAreaCommandHandler commandHandler,
        CancellationToken cancellationToken)
    {
        var result = await commandHandler.HandleAsync(
            new CreateWorkAreaCommand(
                seasonId,
                request.Name!.Trim(),
                CleanOptionalText(request.Description),
                request.CategoryId,
                request.CommunityId,
                request.StartDate,
                request.Deadline,
                request.Latitude,
                request.Longitude,
                request.MapX,
                request.MapY),
            cancellationToken);

        if (result.Outcome == CreateWorkAreaOutcome.SeasonNotFound)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status404NotFound,
                "Season not found",
                $"Season with ID '{seasonId}' was not found.",
                "SEASON_NOT_FOUND");
        }

        if (result.Outcome == CreateWorkAreaOutcome.CommunityNotFound)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status404NotFound,
                "Community not found",
                $"Community with ID '{request.CommunityId}' was not found.",
                "COMMUNITY_NOT_FOUND");
        }

        if (result.Outcome == CreateWorkAreaOutcome.CategoryNotFound)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status404NotFound,
                "Work area category not found",
                $"Work area category with ID '{request.CategoryId}' was not found.",
                "WORK_AREA_CATEGORY_NOT_FOUND");
        }

        if (result.Outcome == CreateWorkAreaOutcome.CategoryInactive)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status409Conflict,
                "Work area category is inactive",
                "An inactive work area category cannot be assigned to a new work area.",
                "WORK_AREA_CATEGORY_INACTIVE");
        }

        if (result.Outcome == CreateWorkAreaOutcome.SeasonInvalidState)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status409Conflict,
                "Season state does not allow work areas",
                "Work areas can only be created for PLANNING seasons.",
                "SEASON_INVALID_STATE");
        }

        var workArea = result.WorkArea!;
        SetETag(httpContext, workArea.Version);

        return Results.Json(
            ApiResults.Ok(workArea, httpContext),
            statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> UpdateWorkAreaAsync(
        Guid workAreaId,
        UpdateWorkAreaRequest request,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        HttpContext httpContext,
        UpdateWorkAreaCommandHandler commandHandler,
        CancellationToken cancellationToken)
    {
        if (!TryParseExpectedVersion(ifMatch, out var expectedVersion))
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status400BadRequest,
                "Invalid If-Match header",
                "If-Match must contain a positive integer version.",
                "INVALID_IF_MATCH");
        }

        var command = new UpdateWorkAreaCommand(
            workAreaId,
            request.Name?.Trim(),
            request.Description is not null,
            CleanOptionalText(request.Description),
            request.CategoryId,
            request.StartDate,
            request.Deadline,
            expectedVersion,
            request.HasLatitude,
            request.Latitude,
            request.HasLongitude,
            request.Longitude,
            ShouldUpdateMapPin: request.HasMapX && request.HasMapY,
            MapX: request.MapX,
            MapY: request.MapY);

        var result = await commandHandler.HandleAsync(command, cancellationToken);

        if (result.Outcome == UpdateWorkAreaOutcome.NotFound)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status404NotFound,
                "Work area not found",
                $"Work area with ID '{workAreaId}' was not found.",
                "WORK_AREA_NOT_FOUND");
        }

        if (result.Outcome == UpdateWorkAreaOutcome.SeasonNotFound)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status404NotFound,
                "Season not found",
                "The season that owns this work area was not found.",
                "SEASON_NOT_FOUND");
        }

        if (result.Outcome == UpdateWorkAreaOutcome.SeasonInvalidState)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status409Conflict,
                "Season cannot be changed",
                "Work areas in an archived season are read-only.",
                "SEASON_INVALID_STATE");
        }

        if (result.Outcome == UpdateWorkAreaOutcome.CategoryNotFound)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status404NotFound,
                "Work area category not found",
                $"Work area category with ID '{request.CategoryId}' was not found.",
                "WORK_AREA_CATEGORY_NOT_FOUND");
        }

        if (result.Outcome == UpdateWorkAreaOutcome.CategoryInactive)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status409Conflict,
                "Work area category is inactive",
                "An inactive work area category cannot be assigned.",
                "WORK_AREA_CATEGORY_INACTIVE");
        }

        if (result.Outcome == UpdateWorkAreaOutcome.VersionMismatch)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status412PreconditionFailed,
                "Work area version mismatch",
                "The work area was changed by another request. Load it again and retry.",
                "WORK_AREA_VERSION_MISMATCH");
        }

        var workArea = result.WorkArea!;
        SetETag(httpContext, workArea.Version);

        return Results.Ok(ApiResults.Ok(workArea, httpContext));
    }

    private static async Task<IResult> AssignWorkAreaCommunityAsync(
        Guid workAreaId,
        AssignWorkAreaCommunityRequest request,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        HttpContext httpContext,
        AssignWorkAreaCommunityCommandHandler commandHandler,
        CancellationToken cancellationToken)
    {
        if (!TryParseExpectedVersion(ifMatch, out var expectedVersion))
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status400BadRequest,
                "Invalid If-Match header",
                "If-Match must contain a positive integer version.",
                "INVALID_IF_MATCH");
        }

        var result = await commandHandler.HandleAsync(
            new AssignWorkAreaCommunityCommand(
                workAreaId,
                request.CommunityId,
                expectedVersion),
            cancellationToken);

        if (result.Outcome == AssignWorkAreaCommunityOutcome.WorkAreaNotFound)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status404NotFound,
                "Work area not found",
                $"Work area with ID '{workAreaId}' was not found.",
                "WORK_AREA_NOT_FOUND");
        }

        if (result.Outcome == AssignWorkAreaCommunityOutcome.SeasonNotFound)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status404NotFound,
                "Season not found",
                "The season that owns this work area was not found.",
                "SEASON_NOT_FOUND");
        }

        if (result.Outcome == AssignWorkAreaCommunityOutcome.SeasonInvalidState)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status409Conflict,
                "Season cannot be changed",
                "The responsible community can only be changed while the season is still in planning (not activated).",
                "SEASON_INVALID_STATE");
        }

        if (result.Outcome == AssignWorkAreaCommunityOutcome.CommunityNotFound)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status404NotFound,
                "Community not found",
                $"Community with ID '{request.CommunityId}' was not found.",
                "COMMUNITY_NOT_FOUND");
        }

        if (result.Outcome == AssignWorkAreaCommunityOutcome.CommunityInactive)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status409Conflict,
                "Community is inactive",
                "An inactive community cannot be assigned to a work area.",
                "COMMUNITY_INACTIVE");
        }

        if (result.Outcome == AssignWorkAreaCommunityOutcome.VersionMismatch)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status412PreconditionFailed,
                "Work area version mismatch",
                "The work area was changed by another request. Load it again and retry.",
                "WORK_AREA_VERSION_MISMATCH");
        }

        var workArea = result.WorkArea!;
        SetETag(httpContext, workArea.Version);

        return Results.Ok(ApiResults.Ok(workArea, httpContext));
    }

    private static async Task<IResult> AssignWorkAreaLeaderAsync(
        Guid workAreaId,
        AssignUserRequest request,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        HttpContext httpContext,
        AssignWorkAreaLeaderCommandHandler commandHandler,
        CancellationToken cancellationToken)
    {
        if (!TryParseExpectedVersion(ifMatch, out var expectedVersion))
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status400BadRequest,
                "Invalid If-Match header",
                "If-Match must contain a positive integer version.",
                "INVALID_IF_MATCH");
        }

        var result = await commandHandler.HandleAsync(
            new AssignWorkAreaLeaderCommand(
                workAreaId,
                request.UserId!.Value,
                expectedVersion),
            cancellationToken);

        if (result.Outcome == AssignWorkAreaLeaderOutcome.WorkAreaNotFound)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status404NotFound,
                "Work area not found",
                $"Work area with ID '{workAreaId}' was not found.",
                "WORK_AREA_NOT_FOUND");
        }

        if (result.Outcome == AssignWorkAreaLeaderOutcome.SeasonNotFound)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status404NotFound,
                "Season not found",
                "The season that owns this work area was not found.",
                "SEASON_NOT_FOUND");
        }

        if (result.Outcome == AssignWorkAreaLeaderOutcome.SeasonInvalidState)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status409Conflict,
                "Season cannot be changed",
                "Work areas in an archived season are read-only.",
                "SEASON_INVALID_STATE");
        }

        if (result.Outcome == AssignWorkAreaLeaderOutcome.UserNotFound)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status404NotFound,
                "User not found",
                $"User with ID '{request.UserId}' was not found.",
                "USER_NOT_FOUND");
        }

        if (result.Outcome == AssignWorkAreaLeaderOutcome.UserNotActive)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status409Conflict,
                "User is not active",
                "Only an active user can be assigned as a work area leader.",
                "USER_NOT_ACTIVE");
        }

        if (result.Outcome == AssignWorkAreaLeaderOutcome.UserRoleMismatch)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status409Conflict,
                "User role is not eligible",
                "Only a user with the LEADER role can be assigned as a work area leader.",
                "USER_ROLE_MISMATCH");
        }

        if (result.Outcome == AssignWorkAreaLeaderOutcome.IdentityServiceUnavailable)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status503ServiceUnavailable,
                "Identity service unavailable",
                "The leader could not be validated because Identity is unavailable.",
                "IDENTITY_SERVICE_UNAVAILABLE");
        }

        if (result.Outcome == AssignWorkAreaLeaderOutcome.VersionMismatch)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status412PreconditionFailed,
                "Work area version mismatch",
                "The work area was changed by another request. Load it again and retry.",
                "WORK_AREA_VERSION_MISMATCH");
        }

        var workArea = result.WorkArea!;
        SetETag(httpContext, workArea.Version);

        return Results.Ok(ApiResults.Ok(workArea, httpContext));
    }

    private static async Task<IResult> AssignMaterialOfficerAsync(
        Guid workAreaId,
        AssignUserRequest request,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        HttpContext httpContext,
        AssignMaterialOfficerCommandHandler commandHandler,
        CancellationToken cancellationToken)
    {
        if (!TryParseExpectedVersion(ifMatch, out var expectedVersion))
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status400BadRequest,
                "Invalid If-Match header",
                "If-Match must contain a positive integer version.",
                "INVALID_IF_MATCH");
        }

        var result = await commandHandler.HandleAsync(
            new AssignMaterialOfficerCommand(
                workAreaId,
                request.UserId!.Value,
                expectedVersion),
            cancellationToken);

        if (result.Outcome == AssignMaterialOfficerOutcome.WorkAreaNotFound)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status404NotFound,
                "Work area not found",
                $"Work area with ID '{workAreaId}' was not found.",
                "WORK_AREA_NOT_FOUND");
        }

        if (result.Outcome == AssignMaterialOfficerOutcome.SeasonNotFound)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status404NotFound,
                "Season not found",
                "The season that owns this work area was not found.",
                "SEASON_NOT_FOUND");
        }

        if (result.Outcome == AssignMaterialOfficerOutcome.SeasonInvalidState)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status409Conflict,
                "Season cannot be changed",
                "Work areas in an archived season are read-only.",
                "SEASON_INVALID_STATE");
        }

        if (result.Outcome == AssignMaterialOfficerOutcome.UserNotFound)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status404NotFound,
                "User not found",
                $"User with ID '{request.UserId}' was not found.",
                "USER_NOT_FOUND");
        }

        if (result.Outcome == AssignMaterialOfficerOutcome.UserNotActive)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status409Conflict,
                "User is not active",
                "Only an active user can be assigned as a work area material officer.",
                "USER_NOT_ACTIVE");
        }

        if (result.Outcome == AssignMaterialOfficerOutcome.UserRoleMismatch)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status409Conflict,
                "User role is not eligible",
                "Only a user with the MO role can be assigned as a work area material officer.",
                "USER_ROLE_MISMATCH");
        }

        if (result.Outcome == AssignMaterialOfficerOutcome.IdentityServiceUnavailable)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status503ServiceUnavailable,
                "Identity service unavailable",
                "The material officer could not be validated because Identity is unavailable.",
                "IDENTITY_SERVICE_UNAVAILABLE");
        }

        if (result.Outcome == AssignMaterialOfficerOutcome.VersionMismatch)
        {
            return CreateProblem(
                httpContext,
                StatusCodes.Status412PreconditionFailed,
                "Work area version mismatch",
                "The work area was changed by another request. Load it again and retry.",
                "WORK_AREA_VERSION_MISMATCH");
        }

        var workArea = result.WorkArea!;
        SetETag(httpContext, workArea.Version);

        return Results.Ok(ApiResults.Ok(workArea, httpContext));
    }

    private static string? CleanOptionalText(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool TryParseExpectedVersion(
        string? ifMatch,
        out int? expectedVersion)
    {
        expectedVersion = null;

        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return true;
        }

        var value = ifMatch.Trim();
        var startsWithQuote = value.StartsWith('"');
        var endsWithQuote = value.EndsWith('"');

        if (startsWithQuote || endsWithQuote)
        {
            if (!startsWithQuote || !endsWithQuote || value.Length <= 2)
            {
                return false;
            }

            value = value[1..^1];
        }

        if (!int.TryParse(value, out var version) || version <= 0)
        {
            return false;
        }

        expectedVersion = version;
        return true;
    }

    private static void SetETag(HttpContext httpContext, int version)
    {
        httpContext.Response.Headers.ETag = $"\"{version}\"";
    }

    private static IResult CreateProblem(
        HttpContext httpContext,
        int statusCode,
        string title,
        string detail,
        string code)
    {
        return Results.Problem(
            statusCode: statusCode,
            title: title,
            detail: detail,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = code,
                ["correlationId"] = CorrelationIdMiddlewareExtensions.GetCorrelationId(httpContext),
                ["traceId"] = httpContext.TraceIdentifier
            });
    }
}

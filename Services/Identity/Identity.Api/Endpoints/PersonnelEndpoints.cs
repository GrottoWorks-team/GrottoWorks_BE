using Identity.Api.Common;
using Identity.Api.Requests;
using Identity.Application.Admin;
using Identity.Application.Admin.CreateUser;
using Identity.Application.Admin.UpdateUser;
using Identity.Application.Admin.AssignUserRole;
using Identity.Application.Personnel;
using Identity.Domain;

namespace Identity.Api.Endpoints;

public static class PersonnelEndpoints
{
    public static void MapPersonnelEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/personnel").WithTags("Personnel")
            .RequireAuthorization(policy => policy.RequireRole(RoleCodes.Parish, RoleCodes.Community));
        group.MapGet("", ListUsersAsync).WithName("listPersonnel")
            .Produces<PagedResponse<AdminUserDto>>()
            .ProducesProblem(400).ProducesProblem(401).ProducesProblem(403);
        group.MapPost("", CreateUserAsync).WithName("createPersonnel")
            .Accepts<CreateUserRequest>("application/json")
            .Produces<ApiResponse<AdminUserDto>>(201)
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(409)
            .ProducesValidationProblem(422).ProducesProblem(503);
        group.MapPatch("/{userId:guid}", UpdateUserAsync).WithName("updatePersonnel")
            .Accepts<UpdateUserRequest>("application/json")
            .Produces<ApiResponse<AdminUserDto>>()
            .ProducesProblem(400).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404)
            .ProducesProblem(409).ProducesProblem(412).ProducesValidationProblem(422).ProducesProblem(503);
        group.MapPut("/{userId:guid}/role", AssignUserRoleAsync).WithName("assignPersonnelRole")
            .Accepts<RoleAssignmentRequest>("application/json")
            .Produces<ApiResponse<AdminUserDto>>()
            .ProducesProblem(400).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404)
            .ProducesProblem(409).ProducesProblem(412).ProducesValidationProblem(422).ProducesProblem(503);
    }

    private static async Task<IResult> ListUsersAsync(
        PersonnelHandler handler,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var criteria = UserListQueryParser.Parse(httpContext.Request.Query, allowParishFilter: true);
        var result = await handler.ListAsync(criteria, cancellationToken);

        return Results.Ok(ApiResults.Page(result.Items, result.TotalItems, criteria.Page, criteria.Size, httpContext));
    }

    private static async Task<IResult> CreateUserAsync(
        CreateUserRequest request,
        PersonnelHandler handler,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var user = await handler.CreateAsync(
            new CreateUserCommand(
                request.Email!.Trim(),
                request.DisplayName!.Trim(),
                CleanOptionalText(request.Phone),
                request.Role!.Trim(),
                request.ParishId,
                string.IsNullOrEmpty(request.Password) ? null : request.Password, request.CommunityId),
            cancellationToken);

        return Results.Json(ApiResults.Ok(user, httpContext), statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> UpdateUserAsync(
        Guid userId,
        UpdateUserRequest request,
        PersonnelHandler handler,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var user = await handler.UpdateAsync(
            new UpdateUserCommand(
                userId,
                ResolveVersion(request.Version, httpContext),
                CleanOptionalText(request.Email),
                CleanOptionalText(request.DisplayName),
                CleanOptionalText(request.Phone),
                request.ParishId,
                request.Status, request.CommunityId, request.CommunityIdSpecified, request.Password),
            cancellationToken);

        return Results.Ok(ApiResults.Ok(user, httpContext));
    }

    private static async Task<IResult> AssignUserRoleAsync(
        Guid userId,
        RoleAssignmentRequest request,
        PersonnelHandler handler,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var user = await handler.AssignRoleAsync(
            new AssignUserRoleCommand(userId, ResolveVersion(request.Version, httpContext), request.Role!.Trim(), request.ParishId, request.CommunityId, request.CommunityIdSpecified),
            cancellationToken);

        return Results.Ok(ApiResults.Ok(user, httpContext));
    }

    /// <summary>
    /// API Contract 4.1: <c>If-Match</c> carries the version (ETag, quotes optional); the body
    /// <c>version</c> is accepted too. Both present and different → 412.
    /// </summary>
    private static long? ResolveVersion(long? bodyVersion, HttpContext httpContext)
    {
        var ifMatch = httpContext.Request.Headers.IfMatch.ToString();
        if (string.IsNullOrWhiteSpace(ifMatch) || ifMatch.Trim() == "*")
        {
            return bodyVersion;
        }

        var raw = ifMatch.Trim();
        if (raw.StartsWith("W/", StringComparison.Ordinal))
        {
            raw = raw[2..];
        }

        if (!long.TryParse(raw.Trim('"'), out var headerVersion))
        {
            throw new DomainException("INVALID_IF_MATCH", "If-Match must contain the numeric resource version.");
        }

        if (bodyVersion is { } body && body != headerVersion)
        {
            throw new DomainException(
                "USER_VERSION_MISMATCH",
                "If-Match and body version disagree. Reload the account and try again.");
        }

        return headerVersion;
    }

    private static string? CleanOptionalText(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

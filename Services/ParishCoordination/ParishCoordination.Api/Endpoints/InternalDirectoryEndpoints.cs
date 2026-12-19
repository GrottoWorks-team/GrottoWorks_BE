using BuildingBlocks.Web;
using ParishCoordination.Api.Common;
using ParishCoordination.Application.Communities;
using ParishCoordination.Application.Parishes;

namespace ParishCoordination.Api.Endpoints;

public static class InternalDirectoryEndpoints
{
    public static void MapInternalDirectoryEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/internal/parishes/{parishId:guid}", GetParishAsync)
            .WithName("internalGetParish")
            .AllowAnonymous().AddEndpointFilter<InternalApiKeyFilter>().ExcludeFromDescription();

        app.MapGet("/internal/communities/{communityId:guid}", GetCommunityAsync)
            .WithName("internalGetCommunity")
            .AllowAnonymous().AddEndpointFilter<InternalApiKeyFilter>().ExcludeFromDescription();
    }

    private static async Task<IResult> GetParishAsync(
        Guid parishId, IParishRepository parishes, HttpContext context, CancellationToken cancellationToken)
    {
        if (parishId == Guid.Empty)
            return Results.Problem(statusCode: 400, title: "A non-empty parishId is required.");

        var parish = await parishes.GetByIdAsync(parishId, cancellationToken);
        if (parish is null)
            return Results.NotFound();

        return Results.Ok(ApiResults.Ok(new { id = parish.Id }, context));
    }

    private static async Task<IResult> GetCommunityAsync(
        Guid communityId, ICommunityRepository communities, HttpContext context, CancellationToken cancellationToken)
    {
        if (communityId == Guid.Empty)
            return Results.Problem(statusCode: 400, title: "A non-empty communityId is required.");

        var community = await communities.GetByIdAsync(communityId, cancellationToken);
        if (community is null)
            return Results.NotFound();

        return Results.Ok(ApiResults.Ok(new
        {
            id = community.Id,
            parishId = community.ParishId,
            status = community.Status.ToString().ToUpperInvariant()
        }, context));
    }
}

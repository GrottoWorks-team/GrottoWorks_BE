using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using BuildingBlocks.Security;
using BuildingBlocks.Web;
using Microsoft.AspNetCore.Mvc;
using TaskExecution.Api.Common;
using TaskExecution.Api.Requests;
using TaskExecution.Application.Support;
using TaskExecution.Domain.Support;

namespace TaskExecution.Api.Endpoints;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class SupportResponseRequest : IValidatableObject
{
    public Guid? RespondingCommunityId {get;init;}
    [Required] public IReadOnlyList<SupportMemberInput> Members {get;init;}=[];
    [Required] public IReadOnlyList<SupportMaterialOfferInput> Materials {get;init;}=[];
    [StringLength(2000)] public string? Note {get;init;}
    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if(Members is {Count:0} && Materials is {Count:0}) yield return new("Offer at least one member or material.",[nameof(Members),nameof(Materials)]);
    }
}

public static class SupportResponseEndpoints
{
    public static void MapSupportResponseEndpoints(this IEndpointRouteBuilder app)
    {
        var group=app.MapGroup("").WithTags("Support").RequireAuthorization();
        group.MapPost("/api/v1/support-requests/{requestId:guid}/responses",CreateAsync).WithName("respondToSupportRequest")
            .RequireAuthorization(policy=>policy.RequireRole(GrottoWorksRoles.Volunteer,GrottoWorksRoles.MaterialOfficer))
            .Produces<ApiResponse<SupportResponseDto>>(201).Produces<ProblemDetails>(400).Produces<ProblemDetails>(401)
            .Produces<ProblemDetails>(403).Produces<ProblemDetails>(404).Produces<ProblemDetails>(409)
            .Produces<ProblemDetails>(412).Produces<ProblemDetails>(422).Produces<ProblemDetails>(503);
        group.MapGet("/api/v1/support-requests/{requestId:guid}/responses",ListAsync).WithName("listSupportResponses")
            .RequireAuthorization(policy=>policy.RequireRole(GrottoWorksRoles.Leader))
            .Produces<ApiResponse<IReadOnlyList<SupportResponseDto>>>().Produces<ProblemDetails>(400).Produces<ProblemDetails>(401)
            .Produces<ProblemDetails>(403).Produces<ProblemDetails>(404);
        // 02/12/2026: leader khu nguồn duyệt cho chuyển tồn kho; khu đích duyệt số lượng sau đó.
        group.MapPost("/api/v1/support-requests/{requestId:guid}/responses/materials/{materialId:guid}/approve-source",ApproveSourceAsync)
            .WithName("approveSupportMaterialSource")
            .RequireAuthorization(policy=>policy.RequireRole(GrottoWorksRoles.Leader))
            .Produces<ApiResponse<SupportResponseMaterialDto>>().Produces<ProblemDetails>(400).Produces<ProblemDetails>(401)
            .Produces<ProblemDetails>(403).Produces<ProblemDetails>(404).Produces<ProblemDetails>(409)
            .Produces<ProblemDetails>(412).Produces<ProblemDetails>(422);
        group.MapGet("/api/v1/support-material-offers/pending-source",ListPendingSourceAsync)
            .WithName("listPendingSourceOffers")
            .RequireAuthorization(policy=>policy.RequireRole(GrottoWorksRoles.Leader))
            .Produces<ApiResponse<IReadOnlyList<SupportSourceOfferDto>>>().Produces<ProblemDetails>(401).Produces<ProblemDetails>(403);
        // 02/12/2026: MO vừa xác nhận nhận vật tư ở Resource → kéo snapshot ngay, không chờ worker 15 giây.
        group.MapPost("/api/v1/support-response-materials/{itemId:guid}/reconcile",ReconcileReceiptAsync)
            .WithName("reconcileSupportMaterialReceipt")
            .RequireAuthorization(policy=>policy.RequireRole(GrottoWorksRoles.Leader,GrottoWorksRoles.MaterialOfficer))
            .Produces<ApiResponse<SupportReceiptReconciliationDto>>().Produces<ProblemDetails>(400).Produces<ProblemDetails>(401)
            .Produces<ProblemDetails>(403).Produces<ProblemDetails>(404).Produces<ProblemDetails>(422).Produces<ProblemDetails>(503);
    }
    private static async Task<IResult> ReconcileReceiptAsync(Guid itemId,ReconcileSupportMaterialReceiptHandler handler,
        HttpContext context,CancellationToken ct)
    {
        var result=await handler.HandleAsync(itemId,ct);
        return Results.Ok(ApiResults.Ok(result,context));
    }
    private static async Task<IResult> ApproveSourceAsync(Guid requestId,Guid materialId,
        [FromBody(EmptyBodyBehavior=Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] VersionedCommandRequest? request,
        [FromHeader(Name="If-Match")] string? ifMatch,ApproveSupportMaterialSourceHandler handler,HttpContext context,CancellationToken ct)
    {
        var version=TaskVersionPrecondition.Resolve(request?.Version,ifMatch,"SUPPORT_MATERIAL_VERSION_MISMATCH");
        var result=await handler.HandleAsync(materialId,version,ct);
        context.Response.Headers.ETag=$"\"{result.Version}\"";
        return Results.Ok(ApiResults.Ok(result,context));
    }
    private static async Task<IResult> ListPendingSourceAsync(ListPendingSourceOffersHandler handler,HttpContext context,CancellationToken ct)=>        Results.Ok(ApiResults.Ok(await handler.HandleAsync(ct),context));
    private static async Task<IResult> CreateAsync(Guid requestId,SupportResponseRequest request,
        SupportResponseHandler handler,HttpContext context,CancellationToken ct)
    {
        var result=await handler.HandleAsync(requestId,request.RespondingCommunityId,request.Members,request.Materials,request.Note,ct);
        context.Response.Headers.ETag=$"\"{result.Version}\"";
        return Results.Created($"/api/v1/support-requests/{requestId}/responses",ApiResults.Ok(result,context));
    }
    private static async Task<IResult> ListAsync(Guid requestId,ListSupportResponsesHandler handler,HttpContext context,CancellationToken ct)=>
        Results.Ok(ApiResults.Ok(await handler.HandleAsync(requestId,ct),context));
}

using System.ComponentModel.DataAnnotations;
using TaskExecution.Domain.Tasks;
using BuildingBlocks.Security;
using BuildingBlocks.Web;
using Microsoft.AspNetCore.Mvc;
using TaskExecution.Api.Common;
using TaskExecution.Api.Requests;
using TaskExecution.Application.Tasks;

namespace TaskExecution.Api.Endpoints;

public static class SpecialTaskEndpoints
{
    public static void MapSpecialTaskEndpoints(this IEndpointRouteBuilder app)
    {
        // 02/12/2026: POST /purchase-requests/{id}/purchase-tasks đã bị bỏ — leader khu không còn tạo nhiệm vụ đi mua
        // và TNV không còn đi mua; vật tư thiếu được xử lý bằng yêu cầu mua + phiếu phân bổ sung.
        app.MapPost("/internal/tasks",CorrectiveAsync).WithName("internalCreateCorrectiveTask")
            .AllowAnonymous().AddEndpointFilter<InternalApiKeyFilter>().ExcludeFromDescription();
    }
    private static async Task<IResult> CorrectiveAsync(CorrectiveTaskCommand request,[FromHeader(Name="Idempotency-Key")] string? key,SpecialTaskService service,HttpContext context,CancellationToken ct)
    {
        var result=await service.CorrectiveAsync(key ?? "",request,ct);
        context.Response.Headers.ETag=$"\"{result.Version}\"";return Results.Json(ApiResults.Ok(result,context),statusCode:201);
    }
}

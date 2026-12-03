using System.Text;
using BuildingBlocks.Web;
using Microsoft.AspNetCore.Mvc;
using TaskExecution.Api.Common;
using TaskExecution.Application.Support;

namespace TaskExecution.Api.Endpoints;

/// <summary>
/// 03/12/2026: snapshot MỘT yêu cầu hỗ trợ cho service khác đọc qua mạng nội bộ.
///
/// Dùng cho luật "quyên góp phải dựa trên yêu cầu của MO": Resource gọi endpoint này khi TNV cam kết vật tư để
/// kiểm tra yêu cầu có thật, đúng loại (`MATERIAL_DONATION`), còn mở, đúng mùa/khu và vật tư cam kết nằm trong
/// danh sách yêu cầu. Không trả dữ liệu nhạy cảm (vị trí/kỹ năng/người đăng ký).
/// </summary>
public static class InternalSupportRequestEndpoints
{
    public static void MapInternalSupportRequestEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/internal/support-requests/{requestId:guid}", GetAsync)
            .WithName("internalGetSupportRequest")
            .AllowAnonymous()
            .AddEndpointFilter<InternalApiKeyFilter>()
            .ExcludeFromDescription();
    }

    private static async Task<IResult> GetAsync(
        [FromRoute] Guid requestId,
        HttpContext httpContext,
        [FromServices] ISupportRequestRepository repository,
        CancellationToken cancellationToken)
    {
        var request = await repository.GetAsync(requestId, false, cancellationToken);
        if (request is null)
        {
            return Results.NotFound();
        }

        var snapshot = new InternalSupportRequestSnapshot(
            request.Id,
            request.SeasonId,
            request.WorkAreaId,
            ToUpperSnake(request.SupportType),
            ToUpperSnake(request.Status),
            request.Materials
                .OrderBy(material => material.MaterialId)
                .Select(material => new InternalSupportMaterial(material.MaterialId, material.RequiredQuantity))
                .ToList());
        return Results.Ok(ApiResults.Ok(snapshot, httpContext));
    }

    /// <summary>`MaterialDonation` → `MATERIAL_DONATION`, `PartiallyFulfilled` → `PARTIALLY_FULFILLED`.</summary>
    private static string ToUpperSnake<TEnum>(TEnum value) where TEnum : struct, Enum
    {
        var name = value.ToString();
        var builder = new StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            var character = name[i];
            if (char.IsUpper(character) && i > 0)
            {
                builder.Append('_');
            }

            builder.Append(char.ToUpperInvariant(character));
        }

        return builder.ToString();
    }
}

public sealed record InternalSupportMaterial(Guid MaterialId, decimal RequiredQuantity);

public sealed record InternalSupportRequestSnapshot(
    Guid Id,
    Guid SeasonId,
    Guid WorkAreaId,
    string SupportType,
    string Status,
    IReadOnlyList<InternalSupportMaterial> Materials);

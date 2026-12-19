using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingBlocks.Web.Exceptions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Resource.Application.Contributions;

namespace Resource.Infrastructure.TaskExecution;

/// <summary>
/// 03/12/2026: cấu hình nơi TaskExecution chạy + khoá gọi <c>/internal/**</c>.
/// Thiếu cấu hình ⇒ đăng ký client trỏ vào địa chỉ không tồn tại; mọi lần cam kết quyên góp sẽ fail-closed
/// (`PLEDGE_APPEAL_UNAVAILABLE`) thay vì bỏ qua luật.
/// </summary>
public sealed record TaskExecutionClientOptions(Uri BaseAddress, string InternalApiKey)
{
    public const string BaseAddressConfigurationKey = "TaskExecutionClient:BaseAddress";
    public const string InternalApiKeyConfigurationKey = "InternalApi:ApiKey";

    public static TaskExecutionClientOptions FromConfiguration(IConfiguration configuration)
    {
        var configured = configuration[BaseAddressConfigurationKey];
        var apiKey = configuration[InternalApiKeyConfigurationKey] ?? string.Empty;
        if (!Uri.TryCreate(configured, UriKind.Absolute, out var baseAddress) ||
            (baseAddress.Scheme != Uri.UriSchemeHttp && baseAddress.Scheme != Uri.UriSchemeHttps))
        {
            return new TaskExecutionClientOptions(new Uri("http://unconfigured.invalid/"), string.Empty);
        }

        return new TaskExecutionClientOptions(baseAddress, apiKey);
    }
}

/// <summary>Đọc <c>GET /internal/support-requests/{id}</c> của TaskExecution (snapshot để kiểm luật quyên góp).</summary>
public sealed class SupportAppealLookupClient(
    HttpClient httpClient,
    TaskExecutionClientOptions options,
    IHttpContextAccessor httpContextAccessor,
    ILogger<SupportAppealLookupClient> logger)
    : ISupportAppealLookup
{
    private const string InternalApiKeyHeader = "X-Internal-Api-Key";
    private const string CorrelationIdHeader = "X-Correlation-Id";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<SupportAppealSnapshot?> FindAsync(Guid supportRequestId, CancellationToken cancellationToken = default)
    {
        if (options.InternalApiKey.Length < 32)
        {
            throw new SupportAppealLookupUnavailableException(
                $"Configuration '{TaskExecutionClientOptions.InternalApiKeyConfigurationKey}' is missing or too short.");
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"internal/support-requests/{supportRequestId:D}");
            request.Headers.TryAddWithoutValidation(InternalApiKeyHeader, options.InternalApiKey);
            request.Headers.TryAddWithoutValidation("Accept", "application/json");
            var correlationId = httpContextAccessor.HttpContext?.Request.Headers[CorrelationIdHeader].FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(correlationId))
            {
                request.Headers.TryAddWithoutValidation(CorrelationIdHeader, correlationId);
            }

            using var response = await httpClient.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new SupportAppealLookupUnavailableException(
                    $"TaskExecution support request lookup returned HTTP {(int)response.StatusCode}.");
            }

            var envelope = await response.Content.ReadFromJsonAsync<Envelope<SnapshotDto>>(JsonOptions, cancellationToken);
            var snapshot = envelope?.Data;
            if (snapshot is null)
            {
                throw new SupportAppealLookupUnavailableException("TaskExecution support request lookup returned an empty body.");
            }

            return new SupportAppealSnapshot(
                snapshot.Id,
                snapshot.SeasonId,
                snapshot.WorkAreaId,
                snapshot.SupportType ?? string.Empty,
                snapshot.Status ?? string.Empty,
                (snapshot.Materials ?? [])
                    .Select(material => new SupportAppealMaterial(material.MaterialId, material.RequiredQuantity))
                    .ToList());
        }
        catch (SupportAppealLookupUnavailableException)
        {
            throw;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SupportAppealLookupUnavailableException("TaskExecution support request lookup timed out.");
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException)
        {
            logger.LogWarning(exception, "TaskExecution support request lookup failed.");
            throw new SupportAppealLookupUnavailableException("TaskExecution support request lookup is unavailable.", exception);
        }
    }

    private sealed record Envelope<T>(T? Data);

    private sealed record SnapshotDto(
        Guid Id,
        Guid SeasonId,
        Guid WorkAreaId,
        string? SupportType,
        string? Status,
        IReadOnlyList<MaterialDto>? Materials);

    private sealed record MaterialDto(Guid MaterialId, decimal RequiredQuantity);
}

using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Reporting.Application.Finance;

namespace Reporting.Infrastructure.Resource;

/// <summary>Where Resource lives and the shared key for <c>/internal/**</c> (same keys as Resource).</summary>
public sealed record ResourceClientOptions(Uri BaseAddress, string InternalApiKey)
{
    public const string BaseAddressConfigurationKey = "ResourceClient:BaseAddress";
    public const string InternalApiKeyConfigurationKey = "InternalApi:ApiKey";
    public const int MinimumApiKeyLength = 32;
}

/// <summary>
/// Typed client for Resource <c>GET /internal/finance-totals</c>: the two money channels Resource owns. Unlike the
/// Identity name lookup this is required for a finance statement, so a failure is reported as unavailable and the
/// handlers refuse to freeze/publish wrong numbers.
/// </summary>
public sealed class ResourceFinanceTotalsClient(
    HttpClient httpClient,
    ResourceClientOptions options,
    IHttpContextAccessor httpContextAccessor,
    ILogger<ResourceFinanceTotalsClient> logger)
    : IResourceFinanceTotalsClient
{
    private const string InternalApiKeyHeader = "X-Internal-Api-Key";
    private const string CorrelationIdHeader = "X-Correlation-Id";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<ResourceFinanceTotals> GetAsync(Guid parishId, Guid seasonId, CancellationToken cancellationToken = default)
    {
        if (options.InternalApiKey.Length < ResourceClientOptions.MinimumApiKeyLength)
        {
            return new ResourceFinanceTotals(false, 0, 0);
        }

        try
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Get, $"internal/finance-totals?parishId={parishId:D}&seasonId={seasonId:D}");
            request.Headers.TryAddWithoutValidation(InternalApiKeyHeader, options.InternalApiKey);
            var correlationId = httpContextAccessor.HttpContext?.Request.Headers[CorrelationIdHeader].FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(correlationId))
            {
                request.Headers.TryAddWithoutValidation(CorrelationIdHeader, correlationId);
            }

            using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Resource finance totals returned HTTP {StatusCode}.", (int)response.StatusCode);
                return new ResourceFinanceTotals(false, 0, 0);
            }

            var envelope = await response.Content.ReadFromJsonAsync<Envelope>(JsonOptions, cancellationToken);
            return envelope?.Data is { } data
                ? new ResourceFinanceTotals(true, data.SelfPurchaseTotal, data.ParishPurchaseTotal)
                : new ResourceFinanceTotals(false, 0, 0);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Resource finance totals lookup failed.");
            return new ResourceFinanceTotals(false, 0, 0);
        }
    }

    private sealed record Envelope(FinanceTotalsResponse Data);

    private sealed record FinanceTotalsResponse(Guid ParishId, Guid SeasonId, decimal SelfPurchaseTotal, decimal ParishPurchaseTotal);
}

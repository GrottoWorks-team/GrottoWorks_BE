using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using ParishCoordination.Application.Seasons.Commands.CompleteSeason;
using ParishCoordination.Infrastructure.TaskExecution;

namespace ParishCoordination.Infrastructure.Closeout;

/// <summary>
/// Gọi 3 endpoint nội bộ để biết mùa đã sẵn sàng chốt chưa: TaskExecution (nhiệm vụ/yêu cầu hỗ trợ),
/// Resource (kho/đồ mượn/hoàn tiền) và Reporting (quyết toán đã công bố).
/// </summary>
public sealed class SeasonCloseoutClient(
    IHttpClientFactory httpClientFactory,
    TaskExecutionClientOptions taskOptions,
    ResourceClientOptions resourceOptions,
    ReportingClientOptions reportingOptions,
    ILogger<SeasonCloseoutClient> logger)
    : ISeasonCloseoutClient
{
    public const string TaskClientName = "season-closeout-task";
    public const string ResourceClientName = "season-closeout-resource";
    public const string ReportingClientName = "season-closeout-reporting";
    private const string InternalApiKeyHeader = "X-Internal-Api-Key";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<SeasonCloseoutStatus?> GetAsync(Guid seasonId, CancellationToken cancellationToken = default)
    {
        try
        {
            var taskClient = httpClientFactory.CreateClient(TaskClientName);
            var resourceClient = httpClientFactory.CreateClient(ResourceClientName);
            var reportingClient = httpClientFactory.CreateClient(ReportingClientName);
            var tasks = await GetAsync<TaskCloseout>(taskClient, taskOptions.InternalApiKey,
                $"internal/seasons/{seasonId:D}/closeout", cancellationToken);
            var stock = await GetAsync<ResourceCloseout>(resourceClient, resourceOptions.InternalApiKey,
                $"internal/seasons/{seasonId:D}/closeout", cancellationToken);
            var finance = await GetAsync<FinanceStatementStatus>(reportingClient, reportingOptions.InternalApiKey,
                $"internal/seasons/{seasonId:D}/finance-statement-status", cancellationToken);
            if (tasks is null || stock is null || finance is null)
            {
                return null;
            }

            return new SeasonCloseoutStatus(
                tasks.OpenTasks,
                tasks.OpenSupportRequests,
                stock.BorrowedItemsOpen,
                stock.SelfPurchasesPending,
                stock.ParishStocktakeApproved,
                stock.AreasWithRemainingStock,
                finance.Published);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogWarning(exception, "Season closeout check failed for season {SeasonId}.", seasonId);
            return null;
        }
    }

    private static async Task<T?> GetAsync<T>(HttpClient client, string apiKey, string route, CancellationToken ct)
        where T : class
    {
        if (client.BaseAddress is null || apiKey.Length < 32)
        {
            return null;
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, route);
        request.Headers.TryAddWithoutValidation(InternalApiKeyHeader, apiKey);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var envelope = await response.Content.ReadFromJsonAsync<Envelope<T>>(Json, ct);
        return envelope?.Data;
    }

    private sealed record Envelope<T>(T? Data) where T : class;
    private sealed record TaskCloseout(int OpenTasks, int OpenSupportRequests);
    private sealed record ResourceCloseout(int BorrowedItemsOpen, int SelfPurchasesPending, bool ParishStocktakeApproved,
        int AreasWithRemainingStock);
    private sealed record FinanceStatementStatus(bool Published);
}

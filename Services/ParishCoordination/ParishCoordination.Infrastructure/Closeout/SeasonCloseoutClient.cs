using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using ParishCoordination.Application.Seasons.Commands.CompleteSeason;
using ParishCoordination.Infrastructure.TaskExecution;

namespace ParishCoordination.Infrastructure.Closeout;

/// <summary>Gọi 2 endpoint nội bộ để biết mùa đã sẵn sàng chốt chưa (task/support ở TaskExecution, kho ở Resource).</summary>
public sealed class SeasonCloseoutClient(
    IHttpClientFactory httpClientFactory,
    TaskExecutionClientOptions taskOptions,
    ResourceClientOptions resourceOptions,
    ILogger<SeasonCloseoutClient> logger)
    : ISeasonCloseoutClient
{
    public const string TaskClientName = "season-closeout-task";
    public const string ResourceClientName = "season-closeout-resource";
    private const string InternalApiKeyHeader = "X-Internal-Api-Key";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<SeasonCloseoutStatus?> GetAsync(Guid seasonId, CancellationToken cancellationToken = default)
    {
        try
        {
            var taskClient = httpClientFactory.CreateClient(TaskClientName);
            var resourceClient = httpClientFactory.CreateClient(ResourceClientName);
            var tasks = await GetAsync<TaskCloseout>(taskClient, taskOptions.InternalApiKey,
                $"internal/seasons/{seasonId:D}/closeout", cancellationToken);
            var stock = await GetAsync<ResourceCloseout>(resourceClient, resourceOptions.InternalApiKey,
                $"internal/seasons/{seasonId:D}/closeout", cancellationToken);
            if (tasks is null || stock is null)
            {
                return null;
            }

            return new SeasonCloseoutStatus(
                tasks.OpenTasks,
                tasks.OpenSupportRequests,
                stock.BorrowedItemsOpen,
                stock.SelfPurchasesPending,
                stock.ParishStocktakeApproved,
                stock.AreasWithRemainingStock);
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
}

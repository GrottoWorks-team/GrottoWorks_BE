using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using ParishCoordination.Application.Seasons.Commands.ArchiveSeason;

namespace ParishCoordination.Infrastructure.Closeout;

/// <summary>The outbox remains the recovery path; successful archive also needs synchronous write-lock acknowledgements.</summary>
public sealed class SeasonArchiveLockClient(
    IHttpClientFactory clients,
    IConfiguration configuration,
    ILogger<SeasonArchiveLockClient> logger) : ISeasonArchiveLockClient
{
    public const string TaskClientName = "season-archive-task";
    public const string ResourceClientName = "season-archive-resource";
    public const string ReadinessClientName = "season-archive-readiness";
    public const string ReportingClientName = "season-archive-reporting";

    public async Task<bool> ConfirmAsync(SeasonArchiveLock season, CancellationToken cancellationToken = default)
    {
        var apiKey = configuration["InternalApi:ApiKey"];
        if (string.IsNullOrWhiteSpace(apiKey) || apiKey.Length < 32)
        {
            logger.LogWarning("Season archive confirmation has no valid internal API key.");
            return false;
        }

        var body = new
        {
            season.ParishId, season.StartDate, season.EndDate, season.Version,
            Status = "ARCHIVED"
        };
        var scopeRoute = $"internal/season-scopes/{season.SeasonId:D}";
        var acknowledgements = await Task.WhenAll(
            ConfirmTargetAsync(TaskClientName, $"internal/seasons/{season.SeasonId:D}/archive-lock", body, apiKey, cancellationToken),
            ConfirmTargetAsync(ResourceClientName, scopeRoute, body, apiKey, cancellationToken),
            ConfirmTargetAsync(ReadinessClientName, scopeRoute, body, apiKey, cancellationToken),
            ConfirmTargetAsync(ReportingClientName, scopeRoute, body, apiKey, cancellationToken));

        return acknowledgements.All(confirmed => confirmed);
    }

    private async Task<bool> ConfirmTargetAsync(
        string target, string route, object body, string apiKey, CancellationToken cancellationToken)
    {
        var client = clients.CreateClient(target);
        if (client.BaseAddress is null || client.BaseAddress.Host == "unconfigured.invalid")
        {
            logger.LogWarning("Season archive confirmation target {Target} is not configured.", target);
            return false;
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Put, route);
            request.Headers.Add("X-Internal-Api-Key", apiKey);
            request.Content = JsonContent.Create(body);
            using var response = await client.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode) return true;

            logger.LogWarning("Season archive confirmation target {Target} returned {StatusCode}.", target, (int)response.StatusCode);
            return false;
        }
        catch (Exception exception) when (exception is HttpRequestException ||
                                           exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Season archive confirmation target {Target} is unavailable.", target);
            return false;
        }
    }
}

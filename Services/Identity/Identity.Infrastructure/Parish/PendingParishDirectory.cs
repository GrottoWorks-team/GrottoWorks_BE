using System.Net;
using System.Text.Json;
using Identity.Application.Abstractions;
using Identity.Domain;
using Microsoft.Extensions.Configuration;

namespace Identity.Infrastructure.Parish;

/// <summary>All external verification completes before Identity saves any changes.</summary>
public sealed class PendingParishDirectory(HttpClient client, IConfiguration configuration) : IParishDirectory
{
    private async Task<JsonElement?> GetDataAsync(string path, CancellationToken ct)
    {
        var baseUrl = configuration["ParishDirectory:BaseUrl"];
        var apiKey = configuration["InternalApi:ApiKey"];
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var address) || address.Scheme is not ("http" or "https") || string.IsNullOrWhiteSpace(apiKey) || apiKey.Length < 32)
            throw new DomainException("PARISH_DIRECTORY_UNAVAILABLE", "Parish directory configuration is unavailable.");
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(address, path));
        request.Headers.Add("X-Internal-Api-Key", apiKey);
        try
        {
            using var response = await client.SendAsync(request, ct);
            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            response.EnsureSuccessStatusCode();
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var data = document.RootElement.GetProperty("data");
            if (data.ValueKind == JsonValueKind.Null) return null;
            if (data.ValueKind != JsonValueKind.Object)
                throw new DomainException("PARISH_DIRECTORY_UNAVAILABLE", "Parish directory returned an invalid data envelope.");
            return data.Clone();
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or InvalidOperationException or KeyNotFoundException ||
                                      (error is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new DomainException("PARISH_DIRECTORY_UNAVAILABLE", "Parish directory verification is unavailable.");
        }
    }

    public async Task<bool> HasWorkAreaResponsibilitiesAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var data = await GetDataAsync($"/internal/users/{userId}/work-area-responsibilities", cancellationToken);
        if (data is not { } value || !value.TryGetProperty("hasResponsibilities", out var flag) ||
            flag.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new DomainException("PARISH_DIRECTORY_UNAVAILABLE", "Responsibility verification is unavailable.");
        return flag.GetBoolean();
    }

    public async Task<bool> CommunityBelongsToParishAsync(Guid communityId, Guid parishId, CancellationToken cancellationToken = default)
    {
        var data = await GetDataAsync($"/internal/communities/{communityId}", cancellationToken);
        if (data is not { } value) return false;
        if (!value.TryGetProperty("parishId", out var parish) || !parish.TryGetGuid(out var actual))
            throw new DomainException("PARISH_DIRECTORY_UNAVAILABLE", "Community verification is unavailable.");
        return actual == parishId;
    }

    public async Task<bool> ParishExistsAsync(Guid parishId, CancellationToken cancellationToken = default)
        => await GetDataAsync($"/internal/parishes/{parishId}", cancellationToken) is not null;
}

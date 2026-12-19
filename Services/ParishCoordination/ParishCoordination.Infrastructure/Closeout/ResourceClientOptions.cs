using Microsoft.Extensions.Configuration;

namespace ParishCoordination.Infrastructure.Closeout;

/// <summary>Địa chỉ Resource (điều kiện chốt mùa phía kho). InternalApiKey dùng chung <c>InternalApi:ApiKey</c>.</summary>
public sealed record ResourceClientOptions(Uri BaseAddress, string InternalApiKey)
{
    public const string BaseAddressConfigurationKey = "ResourceClient:BaseAddress";
    public const string InternalApiKeyConfigurationKey = "InternalApi:ApiKey";
    public const int MinimumApiKeyLength = 32;

    public static ResourceClientOptions FromConfiguration(IConfiguration configuration)
    {
        var configuredBaseAddress = configuration[BaseAddressConfigurationKey];
        // Không throw khi thiếu cấu hình (unit test / môi trường chỉ đọc): client sẽ trả "unavailable" và
        // CompleteSeason trả 503 SEASON_CLOSEOUT_UNAVAILABLE thay vì làm sập cả service.
        var valid = Uri.TryCreate(configuredBaseAddress, UriKind.Absolute, out var baseAddress) &&
                    (baseAddress.Scheme == Uri.UriSchemeHttp || baseAddress.Scheme == Uri.UriSchemeHttps);
        return new ResourceClientOptions(
            valid ? baseAddress! : new Uri("http://unconfigured.invalid/"),
            configuration[InternalApiKeyConfigurationKey] ?? string.Empty);
    }
}

using Microsoft.Extensions.Configuration;

namespace ParishCoordination.Infrastructure.Closeout;

/// <summary>Địa chỉ Reporting (điều kiện chốt mùa "đã công bố quyết toán"). InternalApiKey dùng chung <c>InternalApi:ApiKey</c>.</summary>
public sealed record ReportingClientOptions(Uri BaseAddress, string InternalApiKey)
{
    public const string BaseAddressConfigurationKey = "ReportingClient:BaseAddress";
    public const string InternalApiKeyConfigurationKey = "InternalApi:ApiKey";
    public const int MinimumApiKeyLength = 32;

    public static ReportingClientOptions FromConfiguration(IConfiguration configuration)
    {
        var configuredBaseAddress = configuration[BaseAddressConfigurationKey];
        // Thiếu cấu hình không làm sập service: client trả "unavailable" và CompleteSeason trả 503.
        var valid = Uri.TryCreate(configuredBaseAddress, UriKind.Absolute, out var baseAddress) &&
                    (baseAddress.Scheme == Uri.UriSchemeHttp || baseAddress.Scheme == Uri.UriSchemeHttps);
        return new ReportingClientOptions(
            valid ? baseAddress! : new Uri("http://unconfigured.invalid/"),
            configuration[InternalApiKeyConfigurationKey] ?? string.Empty);
    }
}

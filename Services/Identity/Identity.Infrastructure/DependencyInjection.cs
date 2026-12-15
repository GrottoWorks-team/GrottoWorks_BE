using Identity.Application.Abstractions;
using Identity.Application.Accounts;
using Identity.Application.Auth;
using Identity.Application.Auth.PasswordReset;
using Identity.Application.Skills;
using Identity.Infrastructure.Accounts;
using Identity.Infrastructure.Authentication;
using Identity.Infrastructure.Auth;
using Identity.Infrastructure.Data;
using Identity.Infrastructure.Parish;
using Identity.Infrastructure.PasswordReset;
using Identity.Infrastructure.Passwording;
using Identity.Infrastructure.Skills;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Identity.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("IdentityDatabase");

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "Connection string 'IdentityDatabase' is missing.");
        }

        var jwtOptions = configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>()
            ?? throw new InvalidOperationException(
                $"Configuration section '{JwtOptions.SectionName}' is missing.");

        if (string.IsNullOrWhiteSpace(jwtOptions.SigningKey) || jwtOptions.SigningKey.Length < 32)
        {
            throw new InvalidOperationException(
                "Jwt:SigningKey is missing or too short (minimum 32 characters).");
        }

        services.AddDbContext<IdentityDbContext>(options =>
            options.UseNpgsql(connectionString));

        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));

        services.AddScoped<IUserAccountStore, UserAccountStore>();
        services.AddScoped<IRefreshTokenStore, RefreshTokenStore>();
        services.AddScoped<ISkillStore, SkillStore>();
        services.AddScoped<IPasswordHasher, PasswordHasherAdapter>();
        services.AddSingleton<IAuthenticationTokenService, TokenService>();
        services.AddScoped<IIntegrationEventPublisher, Identity.Infrastructure.Events.IdentityEventPublisher>();
        if (configuration.GetValue("Outbox:DispatchEnabled", false))
        {
            BuildingBlocks.Messaging.MassTransit.Extensions.AddMessageBroker(services, configuration);
            services.AddHostedService<Identity.Infrastructure.Events.IdentityEventDispatcher>();
        }
        services.AddScoped<IReadinessProbe, DatabaseReadinessProbe>();
        // INTERIM until ParishCoordination exposes communities (F-PAR-02) — see PendingParishDirectory.
        services.AddHttpClient<IParishDirectory, PendingParishDirectory>(client => client.Timeout = TimeSpan.FromSeconds(10));
        services.AddScoped<IIdentityDataSeeder, IdentityDataSeeder>();

        // F-IDN-04 password reset.
        var passwordResetSettings = configuration.GetSection(PasswordResetSettings.SectionName).Get<PasswordResetSettings>()
            ?? new PasswordResetSettings();
        services.AddSingleton(passwordResetSettings);
        services.AddSingleton<IOpaqueTokenGenerator, OpaqueTokenGenerator>();
        services.AddScoped<IPasswordResetTokenStore, PasswordResetTokenStore>();
        // INTERIM until NotificationAudit offers an email channel — see LoggingPasswordResetNotifier.
        services.AddScoped<IPasswordResetNotifier, LoggingPasswordResetNotifier>();

        return services;
    }
}

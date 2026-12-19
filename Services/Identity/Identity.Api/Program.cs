using Identity.Api.SystemExport;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Identity.Api.Common;
using Identity.Api.Endpoints;
using Identity.Application;
using Identity.Application.Abstractions;
using Identity.Infrastructure;
using Identity.Infrastructure.Authentication;
using Identity.Infrastructure.Data;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// OpenAPI + DataAnnotations validation for minimal API request DTOs (ParishCoordination pattern).
builder.Services.AddOpenApi(options =>
{
    var shouldInclude = options.ShouldInclude;
    options.ShouldInclude = description =>
        shouldInclude(description) && !BuildingBlocks.Web.PublicApiPaths.IsInternal(description.RelativePath);

    options.AddDocumentTransformer<BearerSecuritySchemeTransformer>();
    options.AddDocumentTransformer((document, _, _) =>
    {
        document.Servers = [new() { Url = "/" }];
        return Task.CompletedTask;
    });
});
builder.Services.AddValidation();
builder.Services.AddHttpContextAccessor();

// Malformed JSON / unparsable parameters throw BadHttpRequestException in every environment
// (default is Development only), so ExceptionHandlingMiddleware returns the 400 ProblemDetails
// instead of an empty 400 in Production.
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
builder.Services.AddProblemDetails(options =>
{
    options.CustomizeProblemDetails = context =>
    {
        // Contract 4.3: field validation failures are reported as 422, not 400.
        if (context.ProblemDetails is HttpValidationProblemDetails)
        {
            context.ProblemDetails.Status = StatusCodes.Status422UnprocessableEntity;
            context.HttpContext.Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
        }

        context.ProblemDetails.Extensions["correlationId"] =
            CorrelationIdMiddlewareExtensions.GetCorrelationId(context.HttpContext);
    };
});

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddScoped<ICurrentUser, CurrentUser>();

// snake_case enum values ("ACTIVE", "INACTIVE", ...) per API Contract 4.1.
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(
        new JsonStringEnumConverter(
            JsonNamingPolicy.SnakeCaseUpper,
            allowIntegerValues: false));
});

// JWT bearer validation for the token issued by Identity.Infrastructure.TokenService.
// Claim contract: sub, role, parishId, communityId (literal names — inbound mapping disabled).
var jwtSection = builder.Configuration.GetSection(JwtOptions.SectionName);
var signingKey = jwtSection["SigningKey"]
    ?? throw new InvalidOperationException("Configuration section 'Jwt' is missing 'SigningKey'.");

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtSection["Issuer"],
            ValidateAudience = true,
            ValidAudience = jwtSection["Audience"],
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1),
            NameClaimType = "sub",
            RoleClaimType = "role"
        };
    });
builder.Services.AddAuthorization();

BuildingBlocks.Web.GrottoWorksObservability.AddGrottoWorksObservability(builder.Services,builder.Configuration,"Identity");

var app = builder.Build();

var openApiEnabled = app.Configuration.GetValue<bool>("OpenApi:Enabled");
if (openApiEnabled)
{
    app.MapOpenApi();
}

if (openApiEnabled && app.Environment.IsDevelopment())
{
    // Interactive API docs (Swagger UI, F-PLT-08) at /swagger — Development only.
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/openapi/v1.json", "Identity API v1");
        options.RoutePrefix = "swagger";
        options.EnablePersistAuthorization();
    });
}

app.UseCorrelationId();
app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();

app.MapAuthEndpoints();
app.MapUserEndpoints();
app.MapSkillEndpoints();
app.MapAdminEndpoints();
app.MapPersonnelEndpoints();
app.MapHealthEndpoints();

// Apply migrations and seed the 6 roles + default ADMIN (F-IDN-01).
// Failure is logged, not fatal: /health/ready reports the database as unavailable.
if (app.Configuration.GetValue("Database:MigrateOnStartup", true))
{
    try
    {
        using var scope = app.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await dbContext.Database.MigrateAsync();

        await scope.ServiceProvider
            .GetRequiredService<IIdentityDataSeeder>()
            .SeedAsync();
    }
    catch (Exception exception)
    {
        app.Logger.LogError(
            exception,
            "Database migration/seed failed. The service stays up; /health/ready reports Unhealthy.");
    }
}

app.MapSystemExportEndpoints();

app.Run();

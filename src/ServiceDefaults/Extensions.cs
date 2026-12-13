using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace Microsoft.Extensions.Hosting;

public static class Extensions
{
    public static IHostApplicationBuilder AddServiceDefaults(this IHostApplicationBuilder builder)
    {
        builder.ConfigureOpenTelemetry();

        builder.AddDefaultHealthChecks();

        builder.Services.AddServiceDiscovery();

        // Register Global Exception Handling (RFC 7807)
        builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
        builder.Services.AddProblemDetails();

        // Fail-Fast Startup Configuration Validation. Services that actually issue or validate
        // tokens call GetRequiredJwtSecret, which additionally rejects a missing key; the Gateway
        // only proxies, so it is allowed to run without one.
        var jwtSecret = builder.Configuration["JwtSettings:Secret"];
        if (jwtSecret != null && jwtSecret.Length < MinimumJwtSecretLength)
        {
            throw new InvalidOperationException($"The configured JwtSettings:Secret is too weak. It must be at least {MinimumJwtSecretLength} characters long to satisfy security requirements (current length: {jwtSecret.Length}).");
        }

        builder.Services.ConfigureHttpClientDefaults(http =>
        {
            http.AddStandardResilienceHandler();
            http.AddServiceDiscovery();
        });

        return builder;
    }

    private const int MinimumJwtSecretLength = 32;

    /// <summary>
    /// Reads the shared JWT signing key, throwing when it is absent or too weak. Deliberately has
    /// no default: falling back to a literal would let a misconfigured deployment sign tokens with
    /// a key that is public in source control.
    /// </summary>
    public static string GetRequiredJwtSecret(this IConfiguration configuration)
    {
        var secret = configuration["JwtSettings:Secret"];

        if (string.IsNullOrWhiteSpace(secret))
        {
            throw new InvalidOperationException(
                "JwtSettings:Secret is not configured. Set the JwtSettings__Secret environment variable.");
        }

        if (secret.Length < MinimumJwtSecretLength)
        {
            throw new InvalidOperationException(
                $"JwtSettings:Secret must be at least {MinimumJwtSecretLength} characters long (current length: {secret.Length}).");
        }

        return secret;
    }

    public static IHostApplicationBuilder ConfigureOpenTelemetry(this IHostApplicationBuilder builder)
    {
        builder.Logging.AddOpenTelemetry(logging =>
        {
            logging.IncludeFormattedMessage = true;
            logging.IncludeScopes = true;
        });

        builder.Services.AddOpenTelemetry()
            .WithMetrics(metrics =>
            {
                metrics.AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation();
            })
            .WithTracing(tracing =>
            {
                tracing.AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation();
            });

        builder.AddOpenTelemetryExporters();

        return builder;
    }

    private static IHostApplicationBuilder AddOpenTelemetryExporters(this IHostApplicationBuilder builder)
    {
        var useOtlpExporter = !string.IsNullOrEmpty(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]);

        if (useOtlpExporter)
        {
            builder.Services.AddOpenTelemetry().UseOtlpExporter();
        }

        return builder;
    }

    public static IHostApplicationBuilder AddDefaultHealthChecks(this IHostApplicationBuilder builder)
    {
        builder.Services.AddHealthChecks()
            // Add a self health check to ensure the application itself is running
            .AddCheck("self", () => HealthCheckResult.Healthy(), ["live"]);

        return builder;
    }

    public static WebApplication MapDefaultEndpoints(this WebApplication app, bool includeExceptionHandler = true)
    {
        if (includeExceptionHandler)
        {
            app.UseExceptionHandler();
        }

        // All health checks
        app.MapHealthChecks("/health");

        // Only liveness checks
        app.MapHealthChecks("/alive", new HealthCheckOptions
        {
            Predicate = r => r.Tags.Contains("live")
        });

        return app;
    }
}

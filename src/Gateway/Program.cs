using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

var configuredOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>();
var allowedOrigins = configuredOrigins is { Length: > 0 }
    ? configuredOrigins
    : builder.Environment.IsDevelopment()
        ? ["http://localhost:4200", "https://localhost:4200"]
        : [];

builder.Services.AddCors(options =>
{
    options.AddPolicy("CorsPolicy", policy =>
    {
        if (allowedOrigins.Length > 0)
        {
            policy.WithOrigins(allowedOrigins)
                  .AllowAnyMethod()
                  .AllowAnyHeader()
                  .AllowCredentials();
        }
    });
});

builder.Services.AddRateLimiter(options =>
{
    options.AddPolicy("FixedWindowPolicy", httpContext =>
    {
        var clientIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var isAuthEndpoint = httpContext.Request.Path.StartsWithSegments("/api/v1/identity");
        var partitionKey = isAuthEndpoint ? $"auth:{clientIp}" : $"api:{clientIp}";
        var permitLimit = isAuthEndpoint ? 30 : 100;

        return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permitLimit,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        });
    });

    options.RejectionStatusCode = 429;
});

// Cluster destinations are logical service names ("https+http://identityservice"). The service
// discovery resolver turns them into real addresses from the services__* variables the host
// injects, so nothing here hardcodes a port.
builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"))
    .AddServiceDiscoveryDestinationResolver();

var app = builder.Build();

app.UseForwardedHeaders();

// Register exception handling before CORS/rate-limiting so error responses preserve CORS headers.
app.UseExceptionHandler();

app.UseCors("CorsPolicy");

app.UseRateLimiter();

app.MapDefaultEndpoints(includeExceptionHandler: false);

app.MapReverseProxy();

app.Run();

public partial class Program { }

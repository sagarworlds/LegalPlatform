using Gateway.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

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

builder.Services.AddGatewayRateLimiting();

// The clusters in appsettings.json name services by their Aspire resource name ("http://identityservice"). YARP does not
// use the HttpClient service discovery from AddServiceDefaults, so its destinations are resolved explicitly: Aspire passes
// each service's real address (a dynamic port) in services__{name}__http__0, and without this resolver every route
// answers 502 because "identityservice" is not a DNS name.
builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"))
    .AddServiceDiscoveryDestinationResolver();

var app = builder.Build();

// Register exception handling before CORS/rate-limiting so error responses preserve CORS headers.
app.UseExceptionHandler();

app.UseCors("CorsPolicy");

app.UseRateLimiter();

app.MapDefaultEndpoints(includeExceptionHandler: false);

app.MapReverseProxy();

app.Run();

public partial class Program { }

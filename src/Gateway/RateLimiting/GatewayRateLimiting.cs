using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Gateway.RateLimiting;

/// <summary>Per-client rate limiting for the routes in <c>appsettings.json</c>.</summary>
public static class GatewayRateLimiting
{
    /// <summary>The policy name the routes in appsettings.json refer to (<c>RateLimiterPolicy</c>).</summary>
    public const string PolicyName = "FixedWindowPolicy";

    /// <summary>The bucket for requests whose caller address is not known (for example a unix-socket connection).</summary>
    public const string UnknownClient = "unknown";

    /// <summary>
    /// Registers <see cref="PolicyName"/> as a fixed window limit applied <b>to each client</b> (see <see cref="ClientKey"/>).
    /// A named policy that is not partitioned is a single window shared by every caller, so one busy client
    /// would use up the limit and everyone else would be queued or refused.
    /// </summary>
    /// <exception cref="OptionsValidationException">Thrown at startup when a configured limit is not usable.</exception>
    public static IServiceCollection AddGatewayRateLimiting(this IServiceCollection services)
    {
        services.AddOptions<GatewayRateLimitOptions>()
            .BindConfiguration(GatewayRateLimitOptions.SectionName)
            .Validate(
                limits => limits.PermitLimit > 0 && limits.WindowSeconds > 0 && limits.QueueLimit >= 0,
                $"{GatewayRateLimitOptions.SectionName}: PermitLimit and WindowSeconds must be greater than zero and QueueLimit must not be negative.")
            .ValidateOnStart();

        services.AddRateLimiter(options => options.RejectionStatusCode = StatusCodes.Status429TooManyRequests);

        // Registered through the options pipeline so the limits are read when the app starts, from the final configuration.
        services.AddOptions<RateLimiterOptions>().Configure<IOptions<GatewayRateLimitOptions>>((rateLimiter, limits) =>
            rateLimiter.AddPolicy(PolicyName, context => PartitionFor(context.Connection.RemoteIpAddress, limits.Value)));

        return services;
    }

    internal static RateLimitPartition<string> PartitionFor(IPAddress? caller, GatewayRateLimitOptions limits) =>
        RateLimitPartition.GetFixedWindowLimiter(ClientKey(caller), _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = limits.PermitLimit,
            Window = TimeSpan.FromSeconds(limits.WindowSeconds),
            QueueLimit = limits.QueueLimit,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            AutoReplenishment = true,
        });

    /// <summary>
    /// Identifies a client by its address. An IPv4 address that arrives as an IPv4-mapped IPv6 address (what a dual-stack
    /// listener reports) is treated as the plain IPv4 address, so one client is never split across two limits.
    /// Behind a reverse proxy or load balancer this is the proxy's address unless forwarded headers are enabled
    /// (<c>ASPNETCORE_FORWARDEDHEADERS_ENABLED=true</c>), in which case every client behind it shares one limit.
    /// </summary>
    public static string ClientKey(IPAddress? caller) =>
        caller is null ? UnknownClient : (caller.IsIPv4MappedToIPv6 ? caller.MapToIPv4() : caller).ToString();
}

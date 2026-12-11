namespace Gateway.RateLimiting;

/// <summary>
/// Limits applied to each client of the gateway (bound from the <c>RateLimiting</c> configuration section). The defaults
/// are the limits the gateway has always had; they are configurable so deployments can tune them and tests can use a
/// small number.
/// </summary>
public sealed class GatewayRateLimitOptions
{
    public const string SectionName = "RateLimiting";

    /// <summary>Requests one client may make per window.</summary>
    public int PermitLimit { get; set; } = 100;

    /// <summary>Length of the window, in seconds.</summary>
    public int WindowSeconds { get; set; } = 60;

    /// <summary>
    /// Requests over the limit that wait for the next window instead of being refused at once. Zero refuses them
    /// immediately with 429.
    /// </summary>
    public int QueueLimit { get; set; } = 10;
}

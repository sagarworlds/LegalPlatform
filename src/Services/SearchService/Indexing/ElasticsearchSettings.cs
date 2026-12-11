using System.Text;
using Microsoft.Extensions.Configuration;

namespace SearchService.Indexing;

/// <summary>
/// The Elasticsearch endpoint and, when the cluster has security enabled, the credentials for it, read from configuration
/// and validated once at startup.
/// </summary>
/// <remarks>
/// The endpoint has no built-in default and the credentials used to be literals in <c>Program.cs</c> (the password of the
/// development container, in a public repository, with no way to change it without a rebuild). Development takes its values
/// from <c>appsettings.Development.json</c>. Credentials are optional because a cluster may run without security, but a
/// username without a password (or the reverse) is always a mistake and is rejected rather than half-applied.
/// </remarks>
public sealed record ElasticsearchSettings(Uri Endpoint, string? Username, string? Password)
{
    public const string EndpointKey = "ConnectionStrings:elasticsearch";
    public const string UsernameKey = "Elasticsearch:Username";
    public const string PasswordKey = "Elasticsearch:Password";

    /// <summary>True when basic authentication should be used.</summary>
    public bool HasCredentials => Username is not null && Password is not null;

    /// <exception cref="InvalidOperationException">
    /// The endpoint is missing or not an absolute http or https URL, or only one of the username and password is set.
    /// </exception>
    public static ElasticsearchSettings FromConfiguration(IConfiguration configuration)
    {
        var endpoint = configuration[EndpointKey];
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            throw new InvalidOperationException($"Missing required configuration value '{EndpointKey}'.");
        }

        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException($"{EndpointKey} must be an absolute http or https URL (was '{endpoint}').");
        }

        var username = configuration[UsernameKey];
        var password = configuration[PasswordKey];
        var hasUsername = !string.IsNullOrWhiteSpace(username);
        var hasPassword = !string.IsNullOrWhiteSpace(password);

        if (hasUsername != hasPassword)
        {
            throw new InvalidOperationException(
                $"{UsernameKey} and {PasswordKey} must be set together (or both left out for a cluster without security).");
        }

        return new ElasticsearchSettings(uri, hasUsername ? username : null, hasPassword ? password : null);
    }

    // The synthesized ToString would print the password, and settings objects end up in logs and exception messages.
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("Endpoint = ").Append(Endpoint).Append(", Username = ").Append(Username).Append(", Password = ")
            .Append(Password is null ? "(none)" : "***");
        return true;
    }
}

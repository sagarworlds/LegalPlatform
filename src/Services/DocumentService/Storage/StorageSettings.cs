using System.Text;
using Microsoft.Extensions.Configuration;

namespace DocumentService.Storage;

/// <summary>
/// Where documents are stored (an S3-compatible object store, MinIO in development) and the credentials used to reach it,
/// read from configuration and validated once at startup.
/// </summary>
/// <remarks>
/// Nothing here has a built-in default. The access keys used to be literals in <c>Program.cs</c>, so the credentials of the
/// development container were the ones every deployment ran with, in a public repository, and changing them needed a
/// rebuild. Development takes its values from <c>appsettings.Development.json</c>; any other environment must supply all
/// three or the service does not start.
/// </remarks>
public sealed record StorageSettings(string ServiceUrl, string AccessKey, string SecretKey)
{
    /// <summary>Endpoint of the object store (the Aspire resource name is <c>minio</c>).</summary>
    public const string ServiceUrlKey = "ConnectionStrings:minio";

    public const string AccessKeyKey = "Storage:AccessKey";
    public const string SecretKeyKey = "Storage:SecretKey";

    /// <exception cref="InvalidOperationException">A value is missing, or the endpoint is not an absolute http or https URL.</exception>
    public static StorageSettings FromConfiguration(IConfiguration configuration)
    {
        var serviceUrl = Require(configuration, ServiceUrlKey);
        if (!Uri.TryCreate(serviceUrl, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException($"{ServiceUrlKey} must be an absolute http or https URL (was '{serviceUrl}').");
        }

        return new StorageSettings(serviceUrl, Require(configuration, AccessKeyKey), Require(configuration, SecretKeyKey));
    }

    private static string Require(IConfiguration configuration, string key)
    {
        var value = configuration[key];
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException($"Missing required configuration value '{key}'.");
        }

        return value;
    }

    // The synthesized ToString would print the secret key, and settings objects end up in logs and exception messages.
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("ServiceUrl = ").Append(ServiceUrl).Append(", AccessKey = ").Append(AccessKey).Append(", SecretKey = ***");
        return true;
    }
}

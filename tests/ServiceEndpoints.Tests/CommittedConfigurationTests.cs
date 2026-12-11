using System.Text.Json;
using System.Text.RegularExpressions;
using DocumentService.Storage;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using SearchService.Indexing;
using ServiceDefaults.Security;
using Xunit;

namespace ServiceEndpoints.Tests;

/// <summary>
/// The repository is public, so anything committed in a settings file is known to everyone. <c>appsettings.json</c> is loaded
/// in every environment, so it must hold no credentials: a deployment that forgot to override one would run with a published
/// key. Development values live in <c>appsettings.Development.json</c>, which only loads when the environment is Development.
/// These tests read the real files in the repository and build configuration from them the way the host does.
/// </summary>
public class CommittedConfigurationTests
{
    private static readonly string[] ServiceNames =
        ["Audit", "Case", "Document", "Identity", "Notification", "Organization", "Reporting", "Search", "User", "Workflow"];

    public static TheoryData<string> Services
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var name in ServiceNames)
            {
                data.Add(name);
            }

            return data;
        }
    }

    // Names that hold a credential, and connection strings that embed one ("...;Password=x").
    private static readonly Regex CredentialName = new("secret|password|passwd|pwd|accesskey|apikey|api_key|privatekey|token", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex EmbeddedCredential = new(@"(password|pwd)\s*=\s*[^;\s]", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "LegalPlatform.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException(
            $"LegalPlatform.slnx was not found in any parent of {AppContext.BaseDirectory}, so the committed settings files cannot be checked.");
    }

    private static string ServiceFolder(string service) => Path.Combine(RepositoryRoot(), "src", "Services", $"{service}Service");

    /// <summary>Configuration as the host builds it from files: the base file, plus the Development file in Development.</summary>
    private static IConfiguration Load(string service, bool development)
    {
        var folder = ServiceFolder(service);
        var builder = new ConfigurationBuilder().AddJsonFile(Path.Combine(folder, "appsettings.json"), optional: false);
        if (development)
        {
            builder.AddJsonFile(Path.Combine(folder, "appsettings.Development.json"), optional: false);
        }

        return builder.Build();
    }

    private static IEnumerable<string> FindCredentials(JsonElement element, string path)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    var child = path.Length == 0 ? property.Name : $"{path}:{property.Name}";
                    var text = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() : null;

                    if (!string.IsNullOrWhiteSpace(text) && (CredentialName.IsMatch(property.Name) || EmbeddedCredential.IsMatch(text)))
                    {
                        yield return child;
                    }

                    foreach (var nested in FindCredentials(property.Value, child))
                    {
                        yield return nested;
                    }
                }

                break;

            case JsonValueKind.Array:
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    foreach (var nested in FindCredentials(item, $"{path}[{index++}]"))
                    {
                        yield return nested;
                    }
                }

                break;
        }
    }

    [Fact]
    public void Base_settings_files_contain_no_credentials()
    {
        var root = RepositoryRoot();
        var options = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

        var files = new[] { "Services", "Gateway", "AppHost" }
            .Select(folder => Path.Combine(root, "src", folder))
            .Where(Directory.Exists)
            .SelectMany(folder => Directory.EnumerateFiles(folder, "appsettings*.json", SearchOption.AllDirectories))
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                           && !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                           && !file.EndsWith(".Development.json", StringComparison.OrdinalIgnoreCase))
            .ToList();

        files.Should().NotBeEmpty("the base settings files of the services must be found for this check to mean anything");

        var found = files
            .SelectMany(file =>
            {
                using var document = JsonDocument.Parse(File.ReadAllText(file), options);
                return FindCredentials(document.RootElement, "").Select(key => $"{Path.GetRelativePath(root, file)}: {key}").ToList();
            })
            .ToList();

        found.Should().BeEmpty(
            "base settings load in every environment of a public repository; move credentials to appsettings.Development.json " +
            "(development only) and supply them through the environment elsewhere");
    }

    [Theory]
    [MemberData(nameof(Services))]
    public void A_service_refuses_to_start_outside_Development_without_a_signing_key(string service)
    {
        var act = () => JwtSettings.FromConfiguration(Load(service, development: false));

        act.Should().Throw<InvalidOperationException>().WithMessage("*JwtSettings:Secret*");
    }

    [Theory]
    [MemberData(nameof(Services))]
    public void A_service_has_everything_it_needs_to_start_in_Development(string service)
    {
        var configuration = Load(service, development: true);

        JwtSettings.FromConfiguration(configuration).Secret.Should().NotBeNullOrWhiteSpace();
        if (service == "Document")
        {
            StorageSettings.FromConfiguration(configuration);
        }

        if (service == "Search")
        {
            ElasticsearchSettings.FromConfiguration(configuration);
        }
    }

    [Fact]
    public void Every_service_uses_the_same_development_signing_key_so_tokens_issued_by_Identity_validate_everywhere()
    {
        var secrets = ServiceNames.Select(service => JwtSettings.FromConfiguration(Load(service, development: true)).Secret).Distinct().ToList();

        secrets.Should().HaveCount(1);
    }

    [Fact]
    public void The_document_service_refuses_to_start_outside_Development_without_storage_settings()
    {
        var act = () => StorageSettings.FromConfiguration(Load("Document", development: false));

        act.Should().Throw<InvalidOperationException>().WithMessage($"*{StorageSettings.ServiceUrlKey}*");
    }

    [Fact]
    public void The_search_service_refuses_to_start_outside_Development_without_an_endpoint()
    {
        var act = () => ElasticsearchSettings.FromConfiguration(Load("Search", development: false));

        act.Should().Throw<InvalidOperationException>().WithMessage($"*{ElasticsearchSettings.EndpointKey}*");
    }
}

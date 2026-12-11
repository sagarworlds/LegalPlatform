using FluentAssertions;
using Microsoft.Extensions.Configuration;
using SearchService.Indexing;
using Xunit;

namespace ServiceEndpoints.Tests;

public class ElasticsearchSettingsTests
{
    private const string Password = "very-secret-password-that-must-not-be-logged";

    private static IConfiguration Config(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value)))
            .Build();

    private static IConfiguration With(string? endpoint, string? username, string? password) => Config(
        (ElasticsearchSettings.EndpointKey, endpoint),
        (ElasticsearchSettings.UsernameKey, username),
        (ElasticsearchSettings.PasswordKey, password));

    [Fact]
    public void Reads_the_endpoint_and_credentials()
    {
        var settings = ElasticsearchSettings.FromConfiguration(With("https://search.internal:9200", "elastic", Password));

        settings.Endpoint.Should().Be(new Uri("https://search.internal:9200"));
        settings.Username.Should().Be("elastic");
        settings.Password.Should().Be(Password);
        settings.HasCredentials.Should().BeTrue();
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData("  ", "  ")]
    public void A_cluster_without_security_needs_no_credentials(string? username, string? password)
    {
        var settings = ElasticsearchSettings.FromConfiguration(With("http://search.internal:9200", username, password));

        settings.HasCredentials.Should().BeFalse();
        settings.Username.Should().BeNull();
        settings.Password.Should().BeNull();
    }

    [Theory]
    [InlineData("elastic", null)]
    [InlineData("elastic", "")]
    [InlineData(null, Password)]
    [InlineData("  ", Password)]
    public void A_username_without_a_password_or_the_reverse_is_rejected_not_half_applied(string? username, string? password)
    {
        var act = () => ElasticsearchSettings.FromConfiguration(With("http://search.internal:9200", username, password));

        act.Should().Throw<InvalidOperationException>()
            .WithMessage($"*{ElasticsearchSettings.UsernameKey}*{ElasticsearchSettings.PasswordKey}*set together*");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void A_missing_endpoint_stops_the_service_instead_of_defaulting_to_localhost(string? endpoint)
    {
        var act = () => ElasticsearchSettings.FromConfiguration(With(endpoint, null, null));

        act.Should().Throw<InvalidOperationException>().WithMessage($"*{ElasticsearchSettings.EndpointKey}*");
    }

    [Theory]
    [InlineData("localhost:9200")]
    [InlineData("search")]
    [InlineData("ftp://search.internal")]
    public void An_endpoint_that_is_not_an_absolute_http_or_https_url_is_rejected(string endpoint)
    {
        var act = () => ElasticsearchSettings.FromConfiguration(With(endpoint, null, null));

        act.Should().Throw<InvalidOperationException>().WithMessage($"*{ElasticsearchSettings.EndpointKey}*absolute http or https URL*");
    }

    [Fact]
    public void The_password_is_not_printed_when_the_settings_are_logged()
    {
        var text = ElasticsearchSettings.FromConfiguration(With("http://search.internal:9200", "elastic", Password)).ToString();

        text.Should().NotContain(Password).And.Contain("elastic").And.Contain("search.internal");
    }
}

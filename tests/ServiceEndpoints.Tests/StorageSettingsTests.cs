using DocumentService.Storage;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace ServiceEndpoints.Tests;

public class StorageSettingsTests
{
    private const string SecretKey = "very-secret-value-that-must-not-be-logged";

    private static IConfiguration Config(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value)))
            .Build();

    private static IConfiguration Valid(string key, string? value)
    {
        var values = new Dictionary<string, string?>
        {
            [StorageSettings.ServiceUrlKey] = "http://storage.internal:9000",
            [StorageSettings.AccessKeyKey] = "access-id",
            [StorageSettings.SecretKeyKey] = SecretKey,
        };
        values[key] = value;

        return Config(values.Select(kv => (kv.Key, kv.Value)).ToArray());
    }

    [Fact]
    public void Reads_the_endpoint_and_both_keys()
    {
        var settings = StorageSettings.FromConfiguration(Valid(StorageSettings.AccessKeyKey, "access-id"));

        settings.ServiceUrl.Should().Be("http://storage.internal:9000");
        settings.AccessKey.Should().Be("access-id");
        settings.SecretKey.Should().Be(SecretKey);
    }

    [Theory]
    [InlineData(StorageSettings.ServiceUrlKey)]
    [InlineData(StorageSettings.AccessKeyKey)]
    [InlineData(StorageSettings.SecretKeyKey)]
    public void A_missing_or_blank_value_stops_the_service_instead_of_using_a_default(string key)
    {
        foreach (var value in new string?[] { null, "", "   " })
        {
            var act = () => StorageSettings.FromConfiguration(Valid(key, value));

            act.Should().Throw<InvalidOperationException>().WithMessage($"*{key}*");
        }
    }

    [Theory]
    [InlineData("localhost:9000")]
    [InlineData("minio")]
    [InlineData("ftp://storage.internal")]
    [InlineData("/relative/path")]
    public void An_endpoint_that_is_not_an_absolute_http_or_https_url_is_rejected(string endpoint)
    {
        var act = () => StorageSettings.FromConfiguration(Valid(StorageSettings.ServiceUrlKey, endpoint));

        act.Should().Throw<InvalidOperationException>().WithMessage($"*{StorageSettings.ServiceUrlKey}*absolute http or https URL*");
    }

    [Fact]
    public void The_secret_key_is_not_printed_when_the_settings_are_logged()
    {
        var text = StorageSettings.FromConfiguration(Valid(StorageSettings.AccessKeyKey, "access-id")).ToString();

        text.Should().NotContain(SecretKey).And.Contain("access-id").And.Contain("storage.internal");
    }
}

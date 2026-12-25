using System.Net;
using System.Net.Sockets;
using System.Text;
using Amazon.Runtime;
using Amazon.S3;
using DocumentService.Storage;
using FluentAssertions;
using Xunit;

namespace ServiceEndpoints.Tests;

/// <summary>The S3 adapter against a stubbed server: what it asks for, and how it reports what goes wrong.</summary>
public class S3DocumentStorageTests
{
    private readonly List<string> _requests = [];

    private S3DocumentStorage Storage(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var config = new AmazonS3Config
        {
            ServiceURL = "http://s3.test",
            ForcePathStyle = true,
            MaxErrorRetry = 0,
            HttpClientFactory = new StubHttpClientFactory(request =>
            {
                _requests.Add($"{request.Method} {request.RequestUri!.PathAndQuery}");
                return respond(request);
            })
        };

        return new S3DocumentStorage(new AmazonS3Client(new BasicAWSCredentials("key", "secret"), config));
    }

    private static HttpResponseMessage Xml(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/xml") };

    private static HttpResponseMessage Error(HttpStatusCode status, string code) =>
        Xml(status, $"<Error><Code>{code}</Code><Message>{code}</Message></Error>");

    // What the SDK asks to find out whether the bucket exists, and everything else succeeding.
    private static HttpResponseMessage Healthy(HttpRequestMessage request) =>
        request.RequestUri!.Query.Contains("acl")
            ? Xml(HttpStatusCode.OK, "<AccessControlPolicy><Owner><ID>o</ID></Owner><AccessControlList/></AccessControlPolicy>")
            : new HttpResponseMessage(HttpStatusCode.OK);

    private static MemoryStream Content() => new("body"u8.ToArray());

    [Fact]
    public async Task The_bucket_is_looked_for_once_and_not_before_every_upload()
    {
        using var storage = Storage(Healthy);

        await storage.SaveAsync("tenant/one", Content());
        await storage.SaveAsync("tenant/two", Content());

        _requests.Count(r => r.Contains("acl")).Should().Be(1);
        _requests.Count(r => r.StartsWith("PUT /legal-documents/tenant/")).Should().Be(2);
    }

    [Fact]
    public async Task A_bucket_that_has_disappeared_is_looked_for_again()
    {
        var removed = false;
        using var storage = Storage(request =>
            removed && request.Method == HttpMethod.Put ? Error(HttpStatusCode.NotFound, "NoSuchBucket") : Healthy(request));
        await storage.SaveAsync("tenant/one", Content());

        removed = true;
        await storage.Invoking(s => s.SaveAsync("tenant/two", Content())).Should().ThrowAsync<DocumentStorageException>();
        removed = false;
        await storage.SaveAsync("tenant/three", Content());

        _requests.Count(r => r.Contains("acl")).Should().Be(2);
    }

    [Fact]
    public async Task A_missing_object_is_told_apart_from_a_failing_store()
    {
        using var missing = Storage(_ => Error(HttpStatusCode.NotFound, "NoSuchKey"));
        using var broken = Storage(_ => Error(HttpStatusCode.InternalServerError, "InternalError"));

        await missing.Invoking(s => s.OpenReadAsync("tenant/gone")).Should().ThrowAsync<DocumentContentMissingException>();
        (await broken.Invoking(s => s.OpenReadAsync("tenant/any")).Should().ThrowAsync<DocumentStorageException>())
            .Which.Should().NotBeOfType<DocumentContentMissingException>();
    }

    [Fact]
    public async Task A_store_that_cannot_be_reached_is_reported_as_a_storage_failure()
    {
        using var storage = Storage(_ => throw new HttpRequestException("connection refused"));

        await storage.Invoking(s => s.SaveAsync("tenant/one", Content())).Should().ThrowAsync<DocumentStorageException>();
        await storage.Invoking(s => s.OpenReadAsync("tenant/one")).Should().ThrowAsync<DocumentStorageException>();
        await storage.Invoking(s => s.DeleteAsync("tenant/one")).Should().ThrowAsync<DocumentStorageException>();
    }

    [Fact]
    public async Task A_store_that_accepts_the_connection_and_never_answers_is_a_storage_failure()
    {
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        var connections = new List<TcpClient>();
        using var stop = new CancellationTokenSource();
        var accepting = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                connections.Add(await silent.AcceptTcpClientAsync(stop.Token));
            }
        });

        // The production settings, only with a shorter wait so the test does not take a minute.
        var config = S3DocumentStorage.ClientConfig($"http://127.0.0.1:{((IPEndPoint)silent.LocalEndpoint).Port}");
        config.Timeout = TimeSpan.FromMilliseconds(500);
        using var storage = new S3DocumentStorage(new AmazonS3Client(new BasicAWSCredentials("key", "secret"), config));

        await storage.Invoking(s => s.SaveAsync("tenant/one", Content())).Should().ThrowAsync<DocumentStorageException>();
        await storage.Invoking(s => s.OpenReadAsync("tenant/one")).Should().ThrowAsync<DocumentStorageException>();
        await storage.Invoking(s => s.DeleteAsync("tenant/one")).Should().ThrowAsync<DocumentStorageException>();

        await stop.CancelAsync();
        await accepting.ContinueWith(_ => { }, TaskScheduler.Default);
        connections.ForEach(c => c.Dispose());
    }

    [Fact]
    public void The_client_gives_up_before_the_gateway_does()
    {
        var config = S3DocumentStorage.ClientConfig("http://s3.test");

        // YARP abandons a request after 100 seconds by default.
        ((config.MaxErrorRetry + 1) * config.Timeout!.Value).Should().BeLessThan(TimeSpan.FromSeconds(100));
    }

    private sealed class StubHttpClientFactory(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpClientFactory
    {
        public override HttpClient CreateHttpClient(IClientConfig clientConfig) => new(new Handler(respond));

        // Each client gets its own stub, so the SDK must not reuse one test's client for another's.
        public override bool UseSDKHttpClientCaching(IClientConfig clientConfig) => false;

        private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
                Task.FromResult(respond(request));
        }
    }
}

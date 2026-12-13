using System;
using System.Threading;
using System.Threading.Tasks;
using Elastic.Clients.Elasticsearch;
using Microsoft.Extensions.Logging;
using SearchService.Domain;

namespace SearchService.Infrastructure;

public interface ISearchIndexInitializer
{
    Task EnsureIndexAsync(CancellationToken cancellationToken = default);
}

public sealed class SearchIndexInitializer : ISearchIndexInitializer
{
    public const string IndexName = "legal-index";

    private readonly ElasticsearchClient _esClient;
    private readonly ILogger<SearchIndexInitializer> _logger;
    private readonly SemaphoreSlim _semaphore = new(1, 1);
    private volatile bool _initialized;

    public SearchIndexInitializer(ElasticsearchClient esClient, ILogger<SearchIndexInitializer> logger)
    {
        _esClient = esClient;
        _logger = logger;
    }

    public async Task EnsureIndexAsync(CancellationToken cancellationToken = default)
    {
        if (_initialized)
        {
            return;
        }

        await _semaphore.WaitAsync(cancellationToken);
        try
        {
            if (_initialized)
            {
                return;
            }

            var existsResponse = await _esClient.Indices.ExistsAsync(IndexName, cancellationToken);
            if (!existsResponse.IsValidResponse)
            {
                var reason = existsResponse.ElasticsearchServerError?.Error?.Reason ?? existsResponse.DebugInformation;
                throw new InvalidOperationException($"Failed to check existence of Elasticsearch index '{IndexName}': {reason}");
            }

            if (!existsResponse.Exists)
            {
                var createResponse = await _esClient.Indices.CreateAsync<SearchItem>(
                    IndexName,
                    c => c.Mappings(m => m.Properties(p => p
                        .Keyword(s => s.Id)
                        .Keyword(s => s.TenantId)
                        .Keyword(s => s.Type)
                        .Text(s => s.Title)
                        .Text(s => s.Description)
                        .Date(s => s.LastModified))),
                    cancellationToken);

                if (!createResponse.IsValidResponse)
                {
                    var errorType = createResponse.ElasticsearchServerError?.Error?.Type;
                    if (!string.Equals(errorType, "resource_already_exists_exception", StringComparison.OrdinalIgnoreCase))
                    {
                        var reason = createResponse.ElasticsearchServerError?.Error?.Reason ?? createResponse.DebugInformation;
                        throw new InvalidOperationException($"Failed to create Elasticsearch index '{IndexName}': {reason}");
                    }
                }
                else
                {
                    _logger.LogInformation("Created Elasticsearch index '{IndexName}' with explicit mappings.", IndexName);
                }
            }

            _initialized = true;
        }
        finally
        {
            _semaphore.Release();
        }
    }
}

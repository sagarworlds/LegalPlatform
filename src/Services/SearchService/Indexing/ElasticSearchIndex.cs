using Elastic.Clients.Elasticsearch;
using Elastic.Clients.Elasticsearch.QueryDsl;
using Elastic.Transport.Products.Elasticsearch;
using SearchService.Domain;

namespace SearchService.Indexing;

/// <summary><see cref="ISearchIndex"/> on Elasticsearch.</summary>
public sealed class ElasticSearchIndex : ISearchIndex
{
    /// <summary>
    /// The version is part of the name on purpose: an index created by an earlier build has a dynamic mapping that cannot be
    /// changed in place, so a changed field needs a new index. Bump it when a field below changes. A field that is only
    /// added can be applied to the existing index instead, keeping what is already in it (see <see cref="AddOwnerFieldAsync"/>).
    /// </summary>
    public const string IndexName = "legal-items-v1";

    private readonly ElasticsearchClient _client;
    private readonly SemaphoreSlim _creationGate = new(1, 1);
    private volatile bool _indexKnownToExist;

    public ElasticSearchIndex(ElasticsearchClient client)
    {
        _client = client;
    }

    public async Task EnsureCreatedAsync(CancellationToken cancellationToken = default)
    {
        if (_indexKnownToExist)
        {
            return;
        }

        await _creationGate.WaitAsync(cancellationToken);
        try
        {
            if (_indexKnownToExist)
            {
                return;
            }

            var exists = await _client.Indices.ExistsAsync(IndexName, cancellationToken);
            if (!exists.Exists)
            {
                await CreateIndexAsync(cancellationToken);
            }

            await AddOwnerFieldAsync(cancellationToken);
            _indexKnownToExist = true;
        }
        finally
        {
            _creationGate.Release();
        }
    }

    /// <summary>
    /// Without an explicit mapping Elasticsearch maps a GUID string as analyzed text, which splits it on the hyphens, so an
    /// exact match on the tenant id (the filter that scopes every search) could never match and every search returned nothing.
    /// Identifiers and the item type are keywords (exact match); title and description are text (full-text, fuzzy).
    /// </summary>
    private async Task CreateIndexAsync(CancellationToken cancellationToken)
    {
        var response = await _client.Indices.CreateAsync<SearchItem>(IndexName, index => index
            .Mappings(mappings => mappings
                .Properties(properties => properties
                    .Keyword(item => item.Id)
                    .Keyword(item => item.TenantId)
                    .Keyword(item => item.Type)
                    .Keyword(item => item.OwnerId!)
                    .Text(item => item.Title)
                    .Text(item => item.Description)
                    .Date(item => item.LastModified))), cancellationToken);

        // Two instances starting together can both see "missing"; the loser's create is then a harmless conflict.
        if (!response.IsValidResponse && response.ElasticsearchServerError?.Error?.Type != "resource_already_exists_exception")
        {
            throw Failure(response, $"create index '{IndexName}'");
        }
    }

    /// <summary>
    /// An index from an earlier build has no owner field. This must run before anything is indexed: otherwise
    /// Elasticsearch would guess a text mapping for the id, which cannot be matched exactly. Repeating it is harmless.
    /// </summary>
    private async Task AddOwnerFieldAsync(CancellationToken cancellationToken)
    {
        var response = await _client.Indices.PutMappingAsync<SearchItem>(IndexName, mapping => mapping
            .Properties(properties => properties.Keyword(item => item.OwnerId!)), cancellationToken);

        if (!response.IsValidResponse)
        {
            throw Failure(response, $"add the owner field to index '{IndexName}'");
        }
    }

    public async Task IndexAsync(SearchItem item, CancellationToken cancellationToken = default)
    {
        await EnsureCreatedAsync(cancellationToken);

        // The document id is the item id, so indexing the same entity again replaces its entry instead of adding a duplicate.
        var response = await _client.IndexAsync(item, request => request.Index(IndexName).Id(item.Id), cancellationToken);
        if (!response.IsValidResponse)
        {
            throw Failure(response, $"index {item.Type} '{item.Id}'");
        }
    }

    public async Task<IReadOnlyList<SearchItem>> SearchAsync(SearchQuery query, CancellationToken cancellationToken = default)
    {
        await EnsureCreatedAsync(cancellationToken);

        // All filters are exact matches on keyword fields. The tenant filter keeps one tenant's items from another's results,
        // and the owner filter keeps a client to their own.
        var filters = new List<Action<QueryDescriptor<SearchItem>>>
        {
            filter => filter.Term(term => term.Field(item => item.TenantId).Value(query.TenantId.ToString()))
        };
        if (!string.IsNullOrEmpty(query.Type))
        {
            filters.Add(filter => filter.Term(term => term.Field(item => item.Type).Value(query.Type)));
        }

        if (query.OwnerId is { } ownerId)
        {
            filters.Add(filter => filter.Term(term => term.Field(item => item.OwnerId!).Value(ownerId.ToString())));
        }

        var response = await _client.SearchAsync<SearchItem>(search => search
            .Index(IndexName)
            .From(query.From)
            .Size(query.Size)
            .Query(q => q
                .Bool(bool_ => bool_
                    .Must(must => must.MultiMatch(match => match
                        .Fields(new[] { "title", "description" })
                        .Query(query.Text)
                        .Fuzziness(new Fuzziness("AUTO"))))
                    .Filter(filters.ToArray()))), cancellationToken);

        if (!response.IsValidResponse)
        {
            throw Failure(response, "run the search");
        }

        return response.Documents.ToList();
    }

    private static SearchIndexException Failure(ElasticsearchResponse response, string action)
    {
        var reason = response.ElasticsearchServerError?.Error?.Reason
                     ?? response.ApiCallDetails.OriginalException?.Message
                     ?? "no further detail";
        var message = $"Elasticsearch could not {action}: {reason}";
        return response.ApiCallDetails.OriginalException is { } inner
            ? new SearchIndexException(message, inner)
            : new SearchIndexException(message);
    }
}

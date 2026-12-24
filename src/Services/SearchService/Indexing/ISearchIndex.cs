using SearchService.Domain;

namespace SearchService.Indexing;

/// <summary>What to look for, always within one tenant.</summary>
/// <param name="TenantId">Only this tenant's items are ever returned.</param>
/// <param name="Text">Free text, matched fuzzily against title and description.</param>
/// <param name="Type">Optional exact item type (see <see cref="SearchItemTypes"/>).</param>
/// <param name="From">Number of hits to skip.</param>
/// <param name="Size">Maximum number of hits to return.</param>
/// <param name="OwnerId">When set, only items this user owns are returned (see <see cref="SearchItem.OwnerId"/>).</param>
public sealed record SearchQuery(Guid TenantId, string Text, string? Type, int From, int Size, Guid? OwnerId = null);

/// <summary>
/// The searchable index. Consumers and endpoints depend on this instead of the Elasticsearch client, so the index
/// definition, error handling and query shape live in one place (and can be tested without a running cluster).
/// </summary>
public interface ISearchIndex
{
    /// <summary>Creates the index with its explicit mapping if it does not exist yet. Safe to call repeatedly.</summary>
    /// <exception cref="SearchIndexException">The index could not be checked or created.</exception>
    Task EnsureCreatedAsync(CancellationToken cancellationToken = default);

    /// <summary>Adds the item, or replaces the existing item with the same <see cref="SearchItem.Id"/>.</summary>
    /// <exception cref="SearchIndexException">The item was not indexed.</exception>
    Task IndexAsync(SearchItem item, CancellationToken cancellationToken = default);

    /// <exception cref="SearchIndexException">The search could not be run.</exception>
    Task<IReadOnlyList<SearchItem>> SearchAsync(SearchQuery query, CancellationToken cancellationToken = default);
}

/// <summary>
/// The index rejected a request or could not be reached. Thrown rather than swallowed so that a consumer fails and the
/// message is retried (and eventually parked in the error queue) instead of being acknowledged and silently lost.
/// </summary>
public sealed class SearchIndexException : Exception
{
    public SearchIndexException(string message) : base(message)
    {
    }

    public SearchIndexException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

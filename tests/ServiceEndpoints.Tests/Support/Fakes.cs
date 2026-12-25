using Microsoft.EntityFrameworkCore;
using DocumentService.Storage;
using EventBus.Abstractions;
using EventBus.Events;

namespace ServiceEndpoints.Tests.Support;

/// <summary>
/// Stands in for RabbitMQ and models the transactional outbox the services use. While attached to a DbContext, a published
/// event is only <i>staged</i>: it becomes <see cref="Published"/> when that context's SaveChanges succeeds, is dropped
/// (<see cref="Discarded"/>) when it fails, and is lost (<see cref="Unsaved"/>) if the request ends without saving at all.
/// That is exactly what the real outbox does, so these tests catch a handler that forgets to save, or that would emit an
/// event for a change that never committed. Not attached to any context, events are published immediately.
/// </summary>
public sealed class FakeEventBus : IEventBus
{
    private readonly List<object> _staged = [];
    private bool _attached;

    /// <summary>Events that were saved with their data (or published outside any context).</summary>
    public List<object> Published { get; } = [];

    /// <summary>Events dropped because the save they were part of failed.</summary>
    public List<object> Discarded { get; } = [];

    /// <summary>Events staged by a request that never saved: in production these would never be sent.</summary>
    public List<object> Unsaved { get; } = [];

    /// <summary>Starts a new request on <paramref name="context"/>. Anything the previous request staged and never saved is recorded as lost.</summary>
    public void AttachTo(DbContext context)
    {
        Unsaved.AddRange(_staged);
        _staged.Clear();
        _attached = true;

        context.SavedChanges += (_, _) =>
        {
            Published.AddRange(_staged);
            _staged.Clear();
        };
        context.SaveChangesFailed += (_, _) =>
        {
            Discarded.AddRange(_staged);
            _staged.Clear();
        };
    }

    public Task PublishAsync<T>(T @event, CancellationToken cancellationToken = default) where T : IntegrationEvent
    {
        if (_attached)
        {
            _staged.Add(@event);
        }
        else
        {
            Published.Add(@event);
        }

        return Task.CompletedTask;
    }

    public IReadOnlyList<T> Of<T>() => Published.OfType<T>().ToList();

    /// <summary>Fails if any request staged an event and then ended without saving it.</summary>
    public void AssertNothingLeftUnsaved()
    {
        Unsaved.AddRange(_staged);
        _staged.Clear();
        if (Unsaved.Count > 0)
        {
            throw new InvalidOperationException(
                "Events were published but never saved, so the outbox would never have sent them: " +
                string.Join(", ", Unsaved.Select(e => e.GetType().Name)));
        }
    }
}

/// <summary>In-memory <see cref="IDocumentStorage"/>.</summary>
public sealed class FakeDocumentStorage : IDocumentStorage
{
    public Dictionary<string, byte[]> Blobs { get; } = [];

    /// <summary>Makes <see cref="DeleteAsync"/> fail, to exercise the "blob could not be cleaned up" path.</summary>
    public bool FailDeletes { get; set; }

    /// <summary>Makes every save and read fail, as when the object store cannot be reached.</summary>
    public bool Unreachable { get; set; }

    public Task SaveAsync(string storagePath, Stream content, CancellationToken cancellationToken = default)
    {
        ThrowIfUnreachable();
        using var buffer = new MemoryStream();
        content.CopyTo(buffer);
        Blobs[storagePath] = buffer.ToArray();
        return Task.CompletedTask;
    }

    public Task<Stream> OpenReadAsync(string storagePath, CancellationToken cancellationToken = default)
    {
        ThrowIfUnreachable();
        if (!Blobs.TryGetValue(storagePath, out var bytes))
        {
            throw new DocumentContentMissingException($"'{storagePath}' does not exist.", new FileNotFoundException(storagePath));
        }

        return Task.FromResult<Stream>(new MemoryStream(bytes));
    }

    public Task DeleteAsync(string storagePath, CancellationToken cancellationToken = default)
    {
        if (FailDeletes)
        {
            throw new DocumentStorageException($"Cannot delete '{storagePath}'.", new IOException("simulated"));
        }

        Blobs.Remove(storagePath);
        return Task.CompletedTask;
    }

    private void ThrowIfUnreachable()
    {
        if (Unreachable)
        {
            throw new DocumentStorageException("The object store cannot be reached.", new HttpRequestException("simulated"));
        }
    }
}

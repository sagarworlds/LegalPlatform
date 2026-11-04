using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ServiceEndpoints.Tests.Support;

/// <summary>
/// A real relational database (in-memory SQLite) for a service's DbContext. The EF InMemory provider would hide the
/// bugs these tests guard against: it does not enforce NOT NULL, unique indexes or insert ordering.
/// Each <see cref="NewContext"/> is a fresh context over the same database, like one context per HTTP request.
/// </summary>
public sealed class SqliteDatabase<TContext> : IDisposable where TContext : DbContext
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<TContext> _options;
    private readonly FakeEventBus? _bus;

    /// <param name="bus">If given, every context handed out is attached to it, so events published during a request follow outbox semantics.</param>
    public SqliteDatabase(FakeEventBus? bus = null)
    {
        _bus = bus;
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _options = new DbContextOptionsBuilder<TContext>().UseSqlite(_connection).Options;

        using (var context = (TContext)Activator.CreateInstance(typeof(TContext), _options)!)
        {
            context.Database.EnsureCreated();
        }
    }

    public TContext NewContext()
    {
        var context = (TContext)Activator.CreateInstance(typeof(TContext), _options)!;
        _bus?.AttachTo(context);
        return context;
    }

    public void Dispose() => _connection.Dispose();
}

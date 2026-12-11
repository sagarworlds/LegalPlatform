namespace Persistence;

/// <summary>A service could not bring its database up to date. The message says what to do about it.</summary>
public sealed class DatabaseMigrationException : Exception
{
    public DatabaseMigrationException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

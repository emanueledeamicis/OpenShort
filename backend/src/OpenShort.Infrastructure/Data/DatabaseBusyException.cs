using Microsoft.Data.Sqlite;

namespace OpenShort.Infrastructure.Data;

/// <summary>
/// A write that could not be done because the database was busy with other writes for too long.
/// Nothing was changed: the same request can be sent again.
/// </summary>
public sealed class DatabaseBusyException : Exception
{
    private const string DefaultMessage = "The database is busy with other writes.";

    // SQLITE_BUSY and SQLITE_LOCKED: SQLite gave up waiting for another connection
    private const int SqliteBusy = 5;
    private const int SqliteLocked = 6;

    public DatabaseBusyException() : base(DefaultMessage)
    {
    }

    // True also for the error of SQLite itself, wherever it is in the chain: Entity Framework wraps it
    public static bool IsCauseOf(Exception? exception)
    {
        for (var current = exception; current != null; current = current.InnerException)
        {
            if (current is DatabaseBusyException or SqliteException { SqliteErrorCode: SqliteBusy or SqliteLocked })
            {
                return true;
            }
        }

        return false;
    }
}

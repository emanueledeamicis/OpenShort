using Microsoft.Data.Sqlite;

namespace OpenShort.Infrastructure.Data;

/// <summary>
/// A write that could not be done because the database was busy with other writes for too long.
/// That save changed nothing. A request that saves more than once may have done its earlier saves.
/// </summary>
public sealed class DatabaseBusyException : Exception
{
    private const string DefaultMessage = "The database is busy with other writes.";

    // SQLITE_BUSY: SQLite gave up waiting for another connection. SQLITE_LOCKED is not read as busy:
    // without a shared cache it is a conflict inside one connection, which trying again does not solve
    private const int SqliteBusy = 5;

    public DatabaseBusyException() : base(DefaultMessage)
    {
    }

    // True also for the error of SQLite itself, wherever it is in the chain: Entity Framework wraps it
    public static bool IsCauseOf(Exception? exception)
    {
        for (var current = exception; current != null; current = current.InnerException)
        {
            if (current is DatabaseBusyException or SqliteException { SqliteErrorCode: SqliteBusy })
            {
                return true;
            }
        }

        return false;
    }
}

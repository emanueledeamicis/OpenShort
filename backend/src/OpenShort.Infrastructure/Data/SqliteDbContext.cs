using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace OpenShort.Infrastructure.Data;

public class SqliteDbContext : AppDbContext
{
    // Design-time constructor
    public SqliteDbContext(DbContextOptions<SqliteDbContext> options) : base(options)
    {
    }

    // The queue of the application, unless a test gives its own
    public SqliteWriteQueue WriteQueue { get; init; } = SqliteWriteQueue.Shared;

    // Every save goes through these two, the ones of the Identity stores included.
    // The queue covers one save. Two things would get past it and must not be added without changing it:
    // a write that does not go through SaveChanges (ExecuteUpdate, ExecuteDelete, raw SQL), and a
    // transaction opened by the code around several saves, which keeps SQLite between one save and the
    // next while other saves hold the turn. The only such transaction today runs at startup, alone.
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        using var turn = await WriteQueue.EnterAsync(cancellationToken);
        var timeouts = GiveSqliteTheTimeLeft(turn);
        try
        {
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }
        finally
        {
            SetTimeouts(timeouts.Command, timeouts.Connection);
        }
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        using var turn = WriteQueue.Enter();
        var timeouts = GiveSqliteTheTimeLeft(turn);
        try
        {
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }
        finally
        {
            SetTimeouts(timeouts.Command, timeouts.Connection);
        }
    }

    // The wait in the queue and the wait for SQLite together last as long as the second alone did.
    // Returns the timeouts as they were, to put them back after the save
    private (int? Command, int Connection) GiveSqliteTheTimeLeft(SqliteWriteQueue.Turn turn)
    {
        var command = Database.GetCommandTimeout();
        var connection = ((SqliteConnection)Database.GetDbConnection()).DefaultTimeout;
        var left = Math.Min(command ?? connection, turn.SecondsLeft);
        SetTimeouts(left, left);

        return (command, connection);
    }

    // The one of the connection is what the BEGIN of a save with several commands waits for
    private void SetTimeouts(int? command, int connection)
    {
        Database.SetCommandTimeout(command);
        ((SqliteConnection)Database.GetDbConnection()).DefaultTimeout = connection;
    }
}

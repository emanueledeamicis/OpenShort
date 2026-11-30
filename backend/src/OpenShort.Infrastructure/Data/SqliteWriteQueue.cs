using System.Diagnostics;

namespace OpenShort.Infrastructure.Data;

/// <summary>
/// Lets one write at a time reach SQLite. SQLite has one writer: connections that write together
/// refuse each other and try again, and with many of them some never get their turn before the
/// command times out. Here they wait for their turn instead, without holding a thread.
/// The turn is not given in the order of arrival.
/// </summary>
public sealed class SqliteWriteQueue
{
    // As long as a command waits for SQLite before it gives up. The time spent here is taken from the
    // time the command then has, so that a save does not wait longer than it did without the queue
    private static readonly TimeSpan DefaultMaxWait = TimeSpan.FromSeconds(30);

    // One file, one process: every context of the application shares this queue
    public static SqliteWriteQueue Shared { get; } = new(DefaultMaxWait);

    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly TimeSpan _maxWait;

    public SqliteWriteQueue(TimeSpan maxWait)
    {
        _maxWait = maxWait;
    }

    public async Task<Turn> EnterAsync(CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        if (!await _turn.WaitAsync(_maxWait, cancellationToken))
        {
            throw new DatabaseBusyException();
        }

        return new Turn(_turn, SecondsLeftSince(started));
    }

    public Turn Enter()
    {
        var started = Stopwatch.GetTimestamp();
        if (!_turn.Wait(_maxWait))
        {
            throw new DatabaseBusyException();
        }

        return new Turn(_turn, SecondsLeftSince(started));
    }

    // At least one: zero would mean no limit for a command
    private int SecondsLeftSince(long started)
    {
        return Math.Max(1, (int)Math.Ceiling((_maxWait - Stopwatch.GetElapsedTime(started)).TotalSeconds));
    }

    public sealed class Turn : IDisposable
    {
        private SemaphoreSlim? _turn;

        internal Turn(SemaphoreSlim turn, int secondsLeft)
        {
            _turn = turn;
            SecondsLeft = secondsLeft;
        }

        // What is left of the time of the queue, for the command that now goes to SQLite
        public int SecondsLeft { get; }

        public void Dispose()
        {
            Interlocked.Exchange(ref _turn, null)?.Release();
        }
    }
}

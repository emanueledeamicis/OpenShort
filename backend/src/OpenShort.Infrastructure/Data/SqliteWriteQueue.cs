namespace OpenShort.Infrastructure.Data;

/// <summary>
/// Lets one write at a time reach SQLite. SQLite has one writer: connections that write together
/// refuse each other and try again, and with many of them some never get their turn before the
/// command times out. Here they wait for their turn instead, without holding a thread.
/// </summary>
public sealed class SqliteWriteQueue
{
    // As long as a command waits for SQLite before it gives up
    private static readonly TimeSpan DefaultMaxWait = TimeSpan.FromSeconds(30);

    // One file, one process: every context of the application shares this queue
    public static SqliteWriteQueue Shared { get; } = new(DefaultMaxWait);

    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly TimeSpan _maxWait;

    public SqliteWriteQueue(TimeSpan maxWait)
    {
        _maxWait = maxWait;
    }

    public async Task<IDisposable> EnterAsync(CancellationToken cancellationToken)
    {
        if (!await _turn.WaitAsync(_maxWait, cancellationToken))
        {
            throw new DatabaseBusyException();
        }

        return new Turn(_turn);
    }

    public IDisposable Enter()
    {
        if (!_turn.Wait(_maxWait))
        {
            throw new DatabaseBusyException();
        }

        return new Turn(_turn);
    }

    private sealed class Turn : IDisposable
    {
        private SemaphoreSlim? _turn;

        public Turn(SemaphoreSlim turn)
        {
            _turn = turn;
        }

        public void Dispose()
        {
            Interlocked.Exchange(ref _turn, null)?.Release();
        }
    }
}

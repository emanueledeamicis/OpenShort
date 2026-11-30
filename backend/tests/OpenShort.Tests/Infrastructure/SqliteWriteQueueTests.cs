using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OpenShort.Core.Entities;
using OpenShort.Infrastructure.Data;

namespace OpenShort.Tests.Infrastructure;

[TestFixture]
public class SqliteWriteQueueTests
{
    private static readonly TimeSpan LongWait = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ShortWait = TimeSpan.FromMilliseconds(100);

    private string _databasePath = null!;

    [SetUp]
    public void Setup()
    {
        // A file, as in an installation: an in-memory database has one connection and no locks
        _databasePath = Path.Combine(Path.GetTempPath(), $"openshort-tests-{Guid.NewGuid():N}.db");
    }

    [TearDown]
    public void TearDown()
    {
        SqliteConnection.ClearAllPools();
        foreach (var path in new[] { _databasePath, _databasePath + "-journal" })
        {
            File.Delete(path);
        }
    }

    [Test]
    public async Task Enter_ShouldLetTheNextOneIn_OnlyWhenTheFirstIsDone()
    {
        // Arrange
        var queue = new SqliteWriteQueue(LongWait);
        var first = await queue.EnterAsync(CancellationToken.None);

        // Act
        var second = queue.EnterAsync(CancellationToken.None);

        // Assert
        (await Task.WhenAny(second, Task.Delay(ShortWait))).Should().NotBe(second);
        first.Dispose();
        (await second).Dispose();
    }

    [Test]
    public async Task Enter_ShouldSayTheDatabaseIsBusy_WhenTheTurnDoesNotComeInTime()
    {
        // Arrange
        var queue = new SqliteWriteQueue(ShortWait);
        using var first = await queue.EnterAsync(CancellationToken.None);

        // Act
        var second = () => queue.EnterAsync(CancellationToken.None);
        var secondWithoutAwait = () => queue.Enter();

        // Assert
        await second.Should().ThrowAsync<DatabaseBusyException>();
        secondWithoutAwait.Should().Throw<DatabaseBusyException>();
    }

    [Test]
    public async Task Enter_ShouldStopWaiting_WhenTheRequestIsCancelled()
    {
        // Arrange
        var queue = new SqliteWriteQueue(LongWait);
        using var first = await queue.EnterAsync(CancellationToken.None);
        using var cancellation = new CancellationTokenSource(ShortWait);

        // Act
        var second = () => queue.EnterAsync(cancellation.Token);

        // Assert
        await second.Should().ThrowAsync<OperationCanceledException>();
    }

    [Test]
    public async Task Enter_ShouldGiveTheTurnBackOnce_WhenItIsDisposedTwice()
    {
        // Arrange
        var queue = new SqliteWriteQueue(ShortWait);
        var first = await queue.EnterAsync(CancellationToken.None);
        first.Dispose();
        first.Dispose();
        using var second = await queue.EnterAsync(CancellationToken.None);

        // Act: a second release would let this one in
        var third = () => queue.EnterAsync(CancellationToken.None);

        // Assert
        await third.Should().ThrowAsync<DatabaseBusyException>();
    }

    [Test]
    public async Task SaveChanges_ShouldStoreEveryWrite_WhenManyContextsWriteTogether()
    {
        // Arrange
        await using (var context = NewContext())
        {
            await context.Database.MigrateAsync();
        }

        // Act
        await Task.WhenAll(Enumerable.Range(0, 40).Select(number => Task.Run(async () =>
        {
            await using var context = NewContext();
            context.Domains.Add(new Domain { Host = $"host-{number}.example" });
            await context.SaveChangesAsync();
        })));

        // Assert
        await using var reading = NewContext();
        (await reading.Domains.CountAsync()).Should().Be(40);
    }

    [Test]
    public async Task SaveChanges_ShouldFailWithAnErrorReadAsBusy_WhenAnotherConnectionKeepsTheDatabase()
    {
        // Arrange: a writer outside the application that does not finish
        await using (var context = NewContext())
        {
            await context.Database.MigrateAsync();
        }

        await using var other = new SqliteConnection($"Data Source={_databasePath}");
        await other.OpenAsync();
        await using (var begin = other.CreateCommand())
        {
            begin.CommandText = "BEGIN IMMEDIATE";
            await begin.ExecuteNonQueryAsync();
        }

        await using var writing = NewContext(commandTimeoutSeconds: 1);
        writing.Domains.Add(new Domain { Host = "example.com" });

        // Act
        var save = () => writing.SaveChangesAsync();

        // Assert
        var failure = (await save.Should().ThrowAsync<DbUpdateException>()).Which;
        DatabaseBusyException.IsCauseOf(failure).Should().BeTrue();

        // The turn was given back: the next write is done once the database is free
        await using (var rollback = other.CreateCommand())
        {
            rollback.CommandText = "ROLLBACK";
            await rollback.ExecuteNonQueryAsync();
        }

        await using var next = NewContext();
        next.Domains.Add(new Domain { Host = "example.org" });
        (await next.SaveChangesAsync()).Should().Be(1);
    }

    [Test]
    public void IsCauseOf_ShouldBeFalse_ForOtherErrors()
    {
        DatabaseBusyException.IsCauseOf(null).Should().BeFalse();
        DatabaseBusyException.IsCauseOf(new InvalidOperationException("locked")).Should().BeFalse();
        DatabaseBusyException.IsCauseOf(new DbUpdateException("failed", new SqliteException("constraint failed", 19))).Should().BeFalse();
    }

    private SqliteDbContext NewContext(int? commandTimeoutSeconds = null)
    {
        var options = new DbContextOptionsBuilder<SqliteDbContext>()
            .UseSqlite($"Data Source={_databasePath}", sqlite => sqlite.CommandTimeout(commandTimeoutSeconds))
            .Options;

        return new SqliteDbContext(options);
    }
}

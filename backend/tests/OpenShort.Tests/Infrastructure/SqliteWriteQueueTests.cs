using FluentAssertions;
using System.Diagnostics;
using System.Threading.Channels;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using OpenShort.Core.Entities;
using OpenShort.Infrastructure.Data;
using OpenShort.Infrastructure.Services;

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

    // The contexts of the application use the shared queue: without it the saves below would not wait
    [Test]
    public async Task SaveChangesAsync_ShouldWaitForTheTurnOfTheApplication()
    {
        // Arrange
        await MigrateAsync();
        var turn = await SqliteWriteQueue.Shared.EnterAsync(CancellationToken.None);
        await using var context = NewContext();
        context.Domains.Add(new Domain { Host = "example.com" });

        // Act
        var save = context.SaveChangesAsync();

        // Assert
        await ShouldWaitForAsync(save, turn);
        (await CountDomainsAsync()).Should().Be(1);
    }

    [Test]
    public async Task SaveChanges_ShouldWaitForTheTurnOfTheApplication_WhenItIsNotAwaited()
    {
        // Arrange
        await MigrateAsync();
        var turn = await SqliteWriteQueue.Shared.EnterAsync(CancellationToken.None);
        await using var context = NewContext();
        context.Domains.Add(new Domain { Host = "example.com" });

        // Act
        var save = Task.Run(() => context.SaveChanges());

        // Assert
        await ShouldWaitForAsync(save, turn);
        (await CountDomainsAsync()).Should().Be(1);
    }

    [Test]
    public async Task SaveOfAnIdentityStore_ShouldWaitForTheTurnOfTheApplication()
    {
        // Arrange
        await MigrateAsync();
        var turn = await SqliteWriteQueue.Shared.EnterAsync(CancellationToken.None);
        await using var context = NewContext();
        using var store = new UserStore<AppUser, IdentityRole, SqliteDbContext>(context);

        // Act
        var save = store.CreateAsync(new AppUser { UserName = "someone", NormalizedUserName = "SOMEONE", CreatedAt = DateTime.UtcNow });

        // Assert
        await ShouldWaitForAsync(save, turn);
        await using var reading = NewContext();
        (await reading.Users.CountAsync(user => user.UserName == "someone")).Should().Be(1);
    }

    // One entity is saved by one command, two inside a transaction: the time left holds for both
    [TestCase(1)]
    [TestCase(2)]
    public async Task SaveChanges_ShouldGiveSqliteOnlyTheTimeLeftByTheQueue(int entities)
    {
        // Arrange: a writer outside the application that does not finish, and a queue with two seconds in all
        await MigrateAsync();
        await using var other = new SqliteConnection($"Data Source={_databasePath}");
        await other.OpenAsync();
        await ExecuteAsync(other, "BEGIN IMMEDIATE");

        await using var writing = NewContext(queue: new SqliteWriteQueue(TimeSpan.FromSeconds(2)));
        for (var number = 0; number < entities; number++)
        {
            writing.Domains.Add(new Domain { Host = $"host-{number}.example" });
        }

        // Act
        var started = Stopwatch.GetTimestamp();
        var save = () => writing.SaveChangesAsync();

        // Assert: not the 30 seconds a command has by default
        var failure = (await save.Should().ThrowAsync<Exception>()).Which;
        DatabaseBusyException.IsCauseOf(failure).Should().BeTrue();
        Stopwatch.GetElapsedTime(started).Should().BeLessThan(TimeSpan.FromSeconds(15));
        writing.Database.GetCommandTimeout().Should().BeNull();
    }

    [Test]
    public async Task ClickCounter_ShouldWriteAWarningWithoutStack_WhenTheDatabaseIsBusy()
    {
        // Arrange: a queue whose turn does not come
        await MigrateAsync();
        await using (var context = NewContext())
        {
            context.Links.Add(new Link { Slug = "go", Domain = "example.com", DestinationUrl = "https://example.com/landing" });
            await context.SaveChangesAsync();
        }

        var queue = new SqliteWriteQueue(ShortWait);
        using var turn = await queue.EnterAsync(CancellationToken.None);
        await using var services = new ServiceCollection().AddScoped<AppDbContext>(_ => NewContext(queue: queue)).BuildServiceProvider();
        var clicks = Channel.CreateUnbounded<ClickEvent>();
        var logger = new Mock<ILogger<ClickTrackingBackgroundService>>();
        using var counter = new ClickTrackingBackgroundService(clicks.Reader, services, logger.Object);

        // Act
        await counter.StartAsync(CancellationToken.None);
        await clicks.Writer.WriteAsync(new ClickEvent { Slug = "go", Domain = "example.com", Timestamp = DateTime.UtcNow });
        clicks.Writer.Complete();
        await counter.ExecuteTask!;

        // Assert
        var levels = logger.Invocations.Where(invocation => invocation.Method.Name == nameof(ILogger.Log))
            .Select(invocation => (Level: (LogLevel)invocation.Arguments[0]!, HasException: invocation.Arguments[3] != null))
            .Where(entry => entry.Level >= LogLevel.Warning);
        levels.Should().ContainSingle().Which.Should().Be((LogLevel.Warning, false));
    }

    [Test]
    public async Task SaveChanges_ShouldStoreEveryWrite_WhenManyContextsWriteTogether()
    {
        // Arrange
        await MigrateAsync();

        // Act
        await Task.WhenAll(Enumerable.Range(0, 40).Select(number => Task.Run(async () =>
        {
            await using var context = NewContext();
            // Without the sync at every commit: the test is about the order of the writes, not about the disk
            await context.Database.OpenConnectionAsync();
            await context.Database.ExecuteSqlRawAsync("PRAGMA synchronous = OFF");
            context.Domains.Add(new Domain { Host = $"host-{number}.example" });
            await context.SaveChangesAsync();
        })));

        // Assert
        (await CountDomainsAsync()).Should().Be(40);
    }

    [Test]
    public async Task SaveChanges_ShouldFailWithAnErrorReadAsBusy_WhenAnotherConnectionKeepsTheDatabase()
    {
        // Arrange: a writer outside the application that does not finish
        await MigrateAsync();
        await using var other = new SqliteConnection($"Data Source={_databasePath}");
        await other.OpenAsync();
        await ExecuteAsync(other, "BEGIN IMMEDIATE");

        await using var writing = NewContext(commandTimeoutSeconds: 1);
        writing.Domains.Add(new Domain { Host = "example.com" });

        // Act
        var save = () => writing.SaveChangesAsync();

        // Assert
        var failure = (await save.Should().ThrowAsync<DbUpdateException>()).Which;
        DatabaseBusyException.IsCauseOf(failure).Should().BeTrue();

        // The turn was given back: the next write is done once the database is free
        await ExecuteAsync(other, "ROLLBACK");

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
        DatabaseBusyException.IsCauseOf(new DbUpdateException("failed", new SqliteException("database table is locked", 6))).Should().BeFalse();
    }

    private static async Task ShouldWaitForAsync(Task save, IDisposable turn)
    {
        try
        {
            (await Task.WhenAny(save, Task.Delay(ShortWait * 3))).Should().NotBe(save);
        }
        finally
        {
            turn.Dispose();
        }

        await save;
    }

    private async Task MigrateAsync()
    {
        await using var context = NewContext();
        await context.Database.MigrateAsync();
    }

    private async Task<int> CountDomainsAsync()
    {
        await using var context = NewContext();
        return await context.Domains.CountAsync();
    }

    private static async Task ExecuteAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private SqliteDbContext NewContext(int? commandTimeoutSeconds = null, SqliteWriteQueue? queue = null)
    {
        var options = new DbContextOptionsBuilder<SqliteDbContext>()
            .UseSqlite($"Data Source={_databasePath}", sqlite => sqlite.CommandTimeout(commandTimeoutSeconds))
            .Options;

        return queue == null ? new SqliteDbContext(options) : new SqliteDbContext(options) { WriteQueue = queue };
    }
}

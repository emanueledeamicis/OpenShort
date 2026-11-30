using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using OpenShort.Api;
using OpenShort.Api.Controllers;
using OpenShort.Core.Entities;
using OpenShort.Core.Interfaces;
using OpenShort.Infrastructure.Data;

namespace OpenShort.Tests.Api;

/// <summary>
/// Runs the controllers on an in-memory server with the exception handling of Program.cs: a write refused
/// because the database is busy is answered 503, whether or not the controller catches other errors itself.
/// </summary>
[TestFixture]
public class DatabaseBusyOverHttpTests
{
    private const int SqliteBusy = 5;
    private const int SqliteLocked = 6;
    private const int SqliteConstraint = 19;
    private const string StoredHost = "example.com";

    private Mock<ILinkService> _linkServiceMock = null!;
    private Mock<IDomainService> _domainServiceMock = null!;
    private RecordingLoggerProvider _loggerProvider = null!;
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    [SetUp]
    public async Task Setup()
    {
        _linkServiceMock = new Mock<ILinkService>();
        _domainServiceMock = new Mock<IDomainService>();

        _loggerProvider = new RecordingLoggerProvider();

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(_loggerProvider);
        builder.Services.AddSingleton(_linkServiceMock.Object);
        builder.Services.AddSingleton(_domainServiceMock.Object);
        builder.Services.AddControllers().AddApplicationPart(typeof(DomainsController).Assembly);
        builder.Services.AddAuthorization();

        // Same services as Program.cs
        builder.Services.AddProblemDetails();
        builder.Services.AddExceptionHandler<DatabaseBusyExceptionHandler>();

        _app = builder.Build();
        _app.UseExceptionHandler();
        _app.UseAuthorization();
        // The login is not what is tested here
        _app.MapControllers().AllowAnonymous();

        await _app.StartAsync();
        _client = _app.GetTestClient();
    }

    [TearDown]
    public async Task TearDown()
    {
        _client.Dispose();
        await _app.DisposeAsync();
        _loggerProvider.Dispose();
    }

    // What SQLite answers when a write waited too long for another one, as Entity Framework reports it
    [Test]
    public async Task CreateDomain_ShouldAnswer503_WhenSqliteIsBusy()
    {
        // Arrange
        _domainServiceMock.Setup(service => service.CreateAsync(It.IsAny<Domain>()))
            .ThrowsAsync(new DbUpdateException("An error occurred while saving the entity changes.", new SqliteException("database is locked", SqliteBusy)));

        // Act
        var response = await _client.PostAsJsonAsync("/api/domains", new { host = "example.com" });

        // Assert
        await ShouldSayTheDatabaseIsBusyAsync(response);
    }

    [Test]
    public async Task CreateDomain_ShouldAnswer503_WhenTheWriteWaitedTooLongForItsTurn()
    {
        // Arrange
        _domainServiceMock.Setup(service => service.CreateAsync(It.IsAny<Domain>())).ThrowsAsync(new DatabaseBusyException());

        // Act
        var response = await _client.PostAsJsonAsync("/api/domains", new { host = "example.com" });

        // Assert
        await ShouldSayTheDatabaseIsBusyAsync(response);
    }

    [Test]
    public async Task CreateDomain_ShouldWriteOneWarningAndNoError_WhenTheDatabaseIsBusy()
    {
        // Arrange
        _domainServiceMock.Setup(service => service.CreateAsync(It.IsAny<Domain>())).ThrowsAsync(new DatabaseBusyException());

        // Act
        await _client.PostAsJsonAsync("/api/domains", new { host = "example.com" });

        // Assert: the request and the reason, without the stack of an unexpected error
        var entries = _loggerProvider.Entries.Where(entry => entry.Level >= LogLevel.Warning).ToList();
        entries.Should().ContainSingle().Which.Should().Be((LogLevel.Warning, "POST /api/domains was not done because the database was busy: answered 503", false));
    }

    [Test]
    public async Task UpdateLink_ShouldAnswer503_WhenTheDatabaseIsBusy_ThoughTheControllerCatchesOtherErrors()
    {
        // Arrange
        _linkServiceMock.Setup(service => service.GetByIdAsync(1)).ReturnsAsync(new Link { Id = 1, Slug = "go", Domain = "example.com", DestinationUrl = "https://example.com" });
        _linkServiceMock.Setup(service => service.UpdateAsync(It.IsAny<Link>())).ThrowsAsync(new DatabaseBusyException());

        // Act
        var response = await _client.PutAsJsonAsync("/api/links/1", new { destinationUrl = "https://example.com/other", redirectType = 302, isActive = true });

        // Assert
        await ShouldSayTheDatabaseIsBusyAsync(response);
    }

    [Test]
    public async Task Redirect_ShouldAnswer503_WhenTheDatabaseIsBusy_ThoughTheControllerCatchesOtherErrors()
    {
        // Arrange
        _linkServiceMock.Setup(service => service.ResolveAndTrackRedirectAsync(StoredHost, "go")).ThrowsAsync(new DatabaseBusyException());

        // Act
        var response = await _client.SendAsync(new HttpRequestMessage(HttpMethod.Get, "/go") { Headers = { Host = StoredHost } });

        // Assert
        await ShouldSayTheDatabaseIsBusyAsync(response);
    }

    [Test]
    public async Task CreateDomain_ShouldAnswer503WithoutBody_WhenTheClientDoesNotAcceptJson()
    {
        // Arrange
        _domainServiceMock.Setup(service => service.CreateAsync(It.IsAny<Domain>())).ThrowsAsync(new DatabaseBusyException());
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/domains") { Content = JsonContent.Create(new { host = "example.com" }) };
        request.Headers.Accept.ParseAdd("text/plain");

        // Act
        var response = await _client.SendAsync(request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        response.Headers.RetryAfter!.Delta.Should().Be(TimeSpan.FromSeconds(DatabaseBusyExceptionHandler.RetryAfterSeconds));
        (await response.Content.ReadAsStringAsync()).Should().BeEmpty();
        _loggerProvider.Entries.Where(entry => entry.Level >= LogLevel.Warning).Should().ContainSingle().Which.Level.Should().Be(LogLevel.Warning);
    }

    // SQLITE_LOCKED is a conflict inside one connection: trying again would not solve it
    [TestCase(SqliteLocked, "database table is locked")]
    [TestCase(SqliteConstraint, "constraint failed")]
    public async Task CreateDomain_ShouldStillAnswer500_WhenTheErrorIsAnotherOne(int sqliteErrorCode, string message)
    {
        // Arrange
        _domainServiceMock.Setup(service => service.CreateAsync(It.IsAny<Domain>()))
            .ThrowsAsync(new DbUpdateException("An error occurred while saving the entity changes.", new SqliteException(message, sqliteErrorCode)));

        // Act
        var response = await _client.PostAsJsonAsync("/api/domains", new { host = "example.com" });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        response.Headers.RetryAfter.Should().BeNull();
    }

    private static async Task ShouldSayTheDatabaseIsBusyAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        response.Headers.RetryAfter!.Delta.Should().Be(TimeSpan.FromSeconds(DatabaseBusyExceptionHandler.RetryAfterSeconds));
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");

        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("status").GetInt32().Should().Be(StatusCodes.Status503ServiceUnavailable);
        problem.GetProperty("detail").GetString().Should().Be(DatabaseBusyExceptionHandler.DatabaseBusyMessage);
        // Nothing of the error of the database reaches the client
        problem.ToString().Should().NotContain("locked").And.NotContain("Exception");
    }

    /// <summary>
    /// Collects what the application writes in its log.
    /// </summary>
    private sealed class RecordingLoggerProvider : ILoggerProvider
    {
        private readonly List<(LogLevel Level, string Message, bool HasException)> _entries = [];

        public IReadOnlyList<(LogLevel Level, string Message, bool HasException)> Entries
        {
            get
            {
                lock (_entries)
                {
                    return _entries.ToList();
                }
            }
        }

        public ILogger CreateLogger(string categoryName) => new RecordingLogger(this);

        public void Dispose()
        {
        }

        private sealed class RecordingLogger(RecordingLoggerProvider provider) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                lock (provider._entries)
                {
                    provider._entries.Add((logLevel, formatter(state, exception), exception != null));
                }
            }
        }
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using OpenShort.Api.Controllers;
using OpenShort.Api.Validation;
using OpenShort.Core.Entities;
using OpenShort.Core.Interfaces;

namespace OpenShort.Tests.Api;

/// <summary>
/// Runs the links controller on an in-memory server: the limits declared on the request bodies and the
/// answer to a body that does not keep them are applied by the framework, before the controller is called.
/// </summary>
[TestFixture]
public class ValidationOverHttpTests
{
    private Mock<ILinkService> _linkServiceMock = null!;
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    [SetUp]
    public async Task Setup()
    {
        _linkServiceMock = new Mock<ILinkService>();

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(_linkServiceMock.Object);
        builder.Services.AddSingleton(new Mock<IDomainService>().Object);

        // Same option as Program.cs
        builder.Services.AddControllers()
            .AddApplicationPart(typeof(LinksController).Assembly)
            .ConfigureApiBehaviorOptions(options =>
                options.InvalidModelStateResponseFactory = ValidationProblemResponse.Build);
        builder.Services.AddAuthorization();

        _app = builder.Build();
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
    }

    [Test]
    public async Task CreateLink_ShouldReturnBadRequestWithTheReasonInTheDetail_WhenAFieldIsTooLong()
    {
        // Act
        using var response = await _client.PostAsJsonAsync("/api/links", new
        {
            destinationUrl = "https://example.com/",
            domain = "localhost",
            title = new string('t', 101)
        });
        var problem = await ReadProblemAsync(response);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        problem.GetProperty("detail").GetString().Should().Be("The field Title must be a string with a maximum length of 100.");
        problem.GetProperty("errors").GetProperty("Title")[0].GetString().Should().Be("The field Title must be a string with a maximum length of 100.");
        _linkServiceMock.VerifyNoOtherCalls();
    }

    [Test]
    public async Task CreateLink_ShouldReturnBadRequestWithTheReasonInTheDetail_WhenTheSlugHasACharacterThatIsNotAllowed()
    {
        // Act
        using var response = await _client.PostAsJsonAsync("/api/links", new
        {
            destinationUrl = "https://example.com/",
            domain = "localhost",
            slug = "My Slug/é?x#y"
        });
        var problem = await ReadProblemAsync(response);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        problem.GetProperty("detail").GetString().Should().Be("Slug can contain only letters, digits, '-' and '_'.");
        problem.GetProperty("errors").GetProperty("Slug")[0].GetString().Should().Be("Slug can contain only letters, digits, '-' and '_'.");
        _linkServiceMock.VerifyNoOtherCalls();
    }

    // Null or empty: the validation lets it through, and the service generates the slug
    [TestCase(null)]
    [TestCase("")]
    public async Task CreateLink_ShouldReachTheServiceWithoutASlug_WhenTheSlugIsNullOrEmpty(string? slug)
    {
        // Arrange
        string? receivedSlug = null;
        var domainServiceMock = Mock.Get(_app.Services.GetRequiredService<IDomainService>());
        domainServiceMock.Setup(service => service.GetByHostAsync("localhost")).ReturnsAsync(new Domain { Host = "localhost", IsActive = true });
        _linkServiceMock
            .Setup(service => service.CreateAsync(It.IsAny<Link>()))
            .ReturnsAsync((Link link) => { receivedSlug = link.Slug; link.Id = 1; link.Slug = "generated"; return link; });

        // Act
        using var response = await _client.PostAsJsonAsync("/api/links", new
        {
            destinationUrl = "https://example.com/",
            domain = "localhost",
            slug
        });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        receivedSlug.Should().BeEmpty();
    }

    [Test]
    public async Task CreateDomain_ShouldReturnBadRequestWithTheReasonInTheDetail_WhenTheHostHasAPort()
    {
        // Act
        using var response = await _client.PostAsJsonAsync("/api/domains", new { host = "127.0.0.1:18280" });
        var problem = await ReadProblemAsync(response);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        problem.GetProperty("detail").GetString().Should().Be("Host must be a domain name, 'localhost' or an IPv4 address, without scheme, port or path.");
        problem.GetProperty("errors").GetProperty("Host")[0].GetString().Should().Be("Host must be a domain name, 'localhost' or an IPv4 address, without scheme, port or path.");
        Mock.Get(_app.Services.GetRequiredService<IDomainService>()).VerifyNoOtherCalls();
    }

    // The message names the field, not the type of the request body
    [TestCase("{}")]
    [TestCase("{\"host\":null}")]
    [TestCase("{\"host\":\"\"}")]
    public async Task CreateDomain_ShouldReturnBadRequestWithTheReasonInTheDetail_WhenTheHostIsMissing(string body)
    {
        // Act
        using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        using var response = await _client.PostAsync("/api/domains", content);
        var problem = await ReadProblemAsync(response);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        problem.GetProperty("detail").GetString().Should().Be("The Host field is required.");
        Mock.Get(_app.Services.GetRequiredService<IDomainService>()).VerifyNoOtherCalls();
    }

    [Test]
    public async Task CreateLink_ShouldReturnBadRequestWithTheReasonInTheDetail_WhenTheDestinationIsMissing()
    {
        // Act
        using var response = await _client.PostAsJsonAsync("/api/links", new { domain = "localhost" });
        var problem = await ReadProblemAsync(response);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        problem.GetProperty("detail").GetString().Should().Contain("destinationUrl");
        _linkServiceMock.VerifyNoOtherCalls();
    }

    [Test]
    public async Task UpdateLink_ShouldReturnNoContent_WhenATitleOverTheLimitIsNotChanged()
    {
        // Arrange: a title stored by an earlier version, which did not check the length
        var title = new string('t', 101);
        _linkServiceMock
            .Setup(service => service.GetByIdAsync(7))
            .ReturnsAsync(new Link { Id = 7, Slug = "stored", Domain = "localhost", DestinationUrl = "https://example.com/", Title = title });
        _linkServiceMock.Setup(service => service.UpdateAsync(It.IsAny<Link>())).ReturnsAsync(true);

        // Act
        using var response = await _client.PutAsJsonAsync("/api/links/7", new
        {
            destinationUrl = "https://example.com/",
            title,
            isActive = false
        });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        _linkServiceMock.Verify(service => service.UpdateAsync(It.Is<Link>(link => !link.IsActive && link.Title == title)), Times.Once);
    }

    // A body without redirectType: the default was 301 until 0.4.2, and a program that does not send it
    // must not turn a permanent link into a temporary one
    [Test]
    public async Task UpdateLink_ShouldKeepTheType_WhenTheBodyLeavesItOut()
    {
        await UpdateWithoutTheTypeAsync(new { destinationUrl = "https://example.com/other" });
    }

    [Test]
    public async Task UpdateLink_ShouldKeepTheType_WhenTheBodySendsItAsNull()
    {
        await UpdateWithoutTheTypeAsync(new { destinationUrl = "https://example.com/other", redirectType = (int?)null });
    }

    private async Task UpdateWithoutTheTypeAsync(object body)
    {
        // Arrange
        _linkServiceMock
            .Setup(service => service.GetByIdAsync(7))
            .ReturnsAsync(new Link { Id = 7, Slug = "stored", Domain = "localhost", DestinationUrl = "https://example.com/", RedirectType = RedirectType.Permanent });
        _linkServiceMock.Setup(service => service.UpdateAsync(It.IsAny<Link>())).ReturnsAsync(true);

        // Act
        using var response = await _client.PutAsJsonAsync("/api/links/7", body);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        _linkServiceMock.Verify(service => service.UpdateAsync(It.Is<Link>(link => link.RedirectType == RedirectType.Permanent)), Times.Once);
    }

    [Test]
    public async Task CreateLink_ShouldCreateATemporaryRedirect_WhenTheBodyLeavesTheTypeOut()
    {
        // Arrange
        Link? received = null;
        var domainServiceMock = Mock.Get(_app.Services.GetRequiredService<IDomainService>());
        domainServiceMock.Setup(service => service.GetByHostAsync("localhost")).ReturnsAsync(new Domain { Host = "localhost", IsActive = true });
        _linkServiceMock
            .Setup(service => service.CreateAsync(It.IsAny<Link>()))
            .ReturnsAsync((Link link) => { received = link; link.Id = 1; return link; });

        // Act
        using var response = await _client.PostAsJsonAsync("/api/links", new { destinationUrl = "https://example.com", slug = "go", domain = "localhost" });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        received!.RedirectType.Should().Be(RedirectType.Temporary);
    }

    private static async Task<JsonElement> ReadProblemAsync(HttpResponseMessage response)
    {
        return JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsStringAsync());
    }
}

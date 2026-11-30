using System.Net;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using OpenShort.Api.Controllers;
using OpenShort.Core.Entities;
using OpenShort.Core.Interfaces;

namespace OpenShort.Tests.Api;

/// <summary>
/// Runs the redirect controller on an in-memory server: the host a link is looked up by is the one of a
/// real request, read by the framework, and must be the one the domain is stored with.
/// </summary>
[TestFixture]
public class RedirectOverHttpTests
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
        builder.Services.AddControllers().AddApplicationPart(typeof(RedirectController).Assembly);

        _app = builder.Build();
        _app.MapControllers();

        await _app.StartAsync();
        _client = _app.GetTestClient();
    }

    [TearDown]
    public async Task TearDown()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    // What a browser sends for each host: an international name always in its "xn--" form
    [TestCase("example.com", "example.com")]
    [TestCase("example.com:8080", "example.com")]
    [TestCase("EXAMPLE.com", "example.com")]
    [TestCase("xn--mnchen-3ya.example", "xn--mnchen-3ya.example")]
    [TestCase("xn--mnchen-3ya.example:8080", "xn--mnchen-3ya.example")]
    [TestCase("short.xn--mnchen-3ya.example", "short.xn--mnchen-3ya.example")]
    public async Task Redirect_ShouldFindTheLink_OfTheHostAsItIsStored(string hostHeader, string storedHost)
    {
        // Arrange
        var link = new Link { Slug = "go", DestinationUrl = "https://example.com/landing", Domain = storedHost, RedirectType = RedirectType.Temporary };
        _linkServiceMock.Setup(service => service.ResolveAndTrackRedirectAsync(storedHost, "go")).ReturnsAsync(link);
        var request = new HttpRequestMessage(HttpMethod.Get, "/go");
        request.Headers.Host = hostHeader;

        // Act
        var response = await _client.SendAsync(request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location.Should().Be(new Uri("https://example.com/landing"));
    }

    [Test]
    public async Task MissingLinkPage_ShouldShowAnInternationalHost_WithItsOwnCharacters()
    {
        // Arrange
        var request = new HttpRequestMessage(HttpMethod.Get, "/nothing-here");
        request.Headers.Host = "xn--mnchen-3ya.example";

        // Act
        var response = await _client.SendAsync(request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()).Should().Contain("Requested link: münchen.example/nothing-here");
    }
}

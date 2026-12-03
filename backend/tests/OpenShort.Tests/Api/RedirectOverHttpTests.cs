using System.Net;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using OpenShort.Api.Auth;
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
    private const string PeerHeader = "X-Test-Peer";
    private const string Proxy = "127.0.0.1";
    private const string Stranger = "203.0.113.7";

    private Mock<ILinkService> _linkServiceMock = null!;
    private Mock<IDomainService> _domainServiceMock = null!;
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    [SetUp]
    public async Task Setup()
    {
        _linkServiceMock = new Mock<ILinkService>();
        _domainServiceMock = new Mock<IDomainService>();

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(_linkServiceMock.Object);
        builder.Services.AddSingleton(_domainServiceMock.Object);
        builder.Services.AddControllers().AddApplicationPart(typeof(RedirectController).Assembly);
        // As Program.cs without TRUSTED_PROXIES: only the Nginx of the container is trusted
        builder.Services.Configure<ForwardedHeadersOptions>(TrustedProxies.Parse(null).Configure);

        _app = builder.Build();
        _app.Use((httpContext, next) =>
        {
            // The test server has no connection: tests choose the peer address with a header
            httpContext.Connection.RemoteIpAddress = IPAddress.Parse(httpContext.Request.Headers[PeerHeader].ToString());
            return next(httpContext);
        });
        TrustedProxies.Use(_app);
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
        StoreLink(storedHost);

        // Act
        var response = await _client.SendAsync(Request("/go", hostHeader));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location.Should().Be(new Uri("https://example.com/landing"));
    }

    [Test]
    public async Task Redirect_ShouldFindTheLink_OfTheHostForwardedByATrustedProxy()
    {
        // Arrange: what the Nginx of the container sends
        StoreLink("xn--mnchen-3ya.example");
        var request = Request("/go", "127.0.0.1:8080");
        request.Headers.Add("X-Forwarded-For", "198.51.100.4");
        request.Headers.Add("X-Forwarded-Host", "xn--mnchen-3ya.example");

        // Act
        var response = await _client.SendAsync(request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location.Should().Be(new Uri("https://example.com/landing"));
    }

    [Test]
    public async Task Redirect_ShouldLookTheLinkUpByTheHostOfTheRequest_WhenTheForwardedHostComesFromAStranger()
    {
        // Arrange
        StoreLink("xn--mnchen-3ya.example");
        var request = Request("/go", "example.com", Stranger);
        request.Headers.Add("X-Forwarded-For", "198.51.100.4");
        request.Headers.Add("X-Forwarded-Host", "xn--mnchen-3ya.example");

        // Act
        var response = await _client.SendAsync(request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        _linkServiceMock.Verify(service => service.ResolveAndTrackRedirectAsync("example.com", "go"), Times.Once);
    }

    [Test]
    public async Task MissingLink_ShouldGoToTheAddressOfTheDomain_WhenTheDomainIsInternational()
    {
        // Arrange
        _domainServiceMock.Setup(service => service.GetByHostForRedirectAsync("xn--mnchen-3ya.example")).ReturnsAsync(new Domain
        {
            Host = "xn--mnchen-3ya.example",
            NotFoundBehavior = DomainNotFoundBehavior.RedirectToCustomUrl,
            NotFoundRedirectUrl = "https://example.com/not-found"
        });

        // Act
        var response = await _client.SendAsync(Request("/nothing-here", "xn--mnchen-3ya.example"));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location.Should().Be(new Uri("https://example.com/not-found"));
    }

    [Test]
    public async Task MissingLinkPage_ShouldShowAnInternationalHost_WithItsOwnCharacters()
    {
        // Act
        var response = await _client.SendAsync(Request("/nothing-here", "xn--mnchen-3ya.example"));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()).Should().Contain("Requested link: münchen.example/nothing-here");
    }

    private void StoreLink(string host)
    {
        var link = new Link { Slug = "go", DestinationUrl = "https://example.com/landing", Domain = host, RedirectType = RedirectType.Temporary };
        _linkServiceMock.Setup(service => service.ResolveAndTrackRedirectAsync(host, "go")).ReturnsAsync(link);
    }

    private static HttpRequestMessage Request(string path, string host, string peer = Proxy)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Host = host;
        request.Headers.Add(PeerHeader, peer);
        return request;
    }
}

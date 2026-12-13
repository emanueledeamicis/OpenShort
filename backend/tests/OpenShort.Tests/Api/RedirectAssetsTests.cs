using System.Net;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using OpenShort.Api;
using OpenShort.Api.Controllers;
using OpenShort.Core.Interfaces;

namespace OpenShort.Tests.Api;

// The files of wwwroot that the redirect serves: the assets of its pages, not the template of the 404 page
[TestFixture]
public class RedirectAssetsTests
{
    private string _webRoot = null!;
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    [SetUp]
    public async Task Setup()
    {
        _webRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(Path.Combine(_webRoot, "assets"));
        File.WriteAllText(Path.Combine(_webRoot, "missing-link.html"), "<p>{{HOST}}/{{SLUG}}</p>");
        File.WriteAllBytes(Path.Combine(_webRoot, "missing-link.html.gz"), [0x1F, 0x8B]);
        File.WriteAllBytes(Path.Combine(_webRoot, "missing-link.html.br"), [0x0B]);
        File.WriteAllBytes(Path.Combine(_webRoot, "assets", "logo-horizontal.png"), [0x89, 0x50, 0x4E, 0x47]);

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { WebRootPath = _webRoot });
        builder.WebHost.UseTestServer();
        // No link and no domain: every path the static files leave gets the 404 page
        builder.Services.AddSingleton(new Mock<ILinkService>().Object);
        builder.Services.AddSingleton(new Mock<IDomainService>().Object);
        builder.Services.AddControllers().AddApplicationPart(typeof(RedirectController).Assembly);

        _app = builder.Build();
        RedirectAssets.Use(_app);
        _app.MapControllers();

        await _app.StartAsync();
        _client = _app.GetTestClient();
    }

    [TearDown]
    public async Task TearDown()
    {
        _client.Dispose();
        await _app.DisposeAsync();
        Directory.Delete(_webRoot, recursive: true);
    }

    [Test]
    public async Task Assets_ShouldBeServed()
    {
        using var response = await _client.GetAsync("/assets/logo-horizontal.png");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("image/png");
    }

    // The template, and the copies the publish compresses, get the 404 page filled in
    [TestCase("/missing-link.html")]
    [TestCase("/MISSING-LINK.HTML")]
    [TestCase("/missing-link.html.gz")]
    [TestCase("/missing-link.html.br")]
    public async Task TheTemplateOfThe404Page_ShouldNotBeServed(string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Host = "short.example";

        using var response = await _client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await response.Content.ReadAsStringAsync()).Should().Be($"<p>short.example/{path.TrimStart('/')}</p>");
    }
}

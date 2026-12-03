using System.Net;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using OpenShort.Api;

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
        File.WriteAllBytes(Path.Combine(_webRoot, "assets", "logo-horizontal.png"), [0x89, 0x50, 0x4E, 0x47]);

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { WebRootPath = _webRoot });
        builder.WebHost.UseTestServer();

        _app = builder.Build();
        RedirectAssets.Use(_app);
        // Stands for the route of the short links, which gets every path the static files leave
        _app.Run(context =>
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return context.Response.WriteAsync("redirect");
        });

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

    [TestCase("/missing-link.html")]
    [TestCase("/MISSING-LINK.HTML")]
    public async Task TheTemplateOfThe404Page_ShouldNotBeServed(string path)
    {
        using var response = await _client.GetAsync(path);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await response.Content.ReadAsStringAsync()).Should().Be("redirect");
    }
}

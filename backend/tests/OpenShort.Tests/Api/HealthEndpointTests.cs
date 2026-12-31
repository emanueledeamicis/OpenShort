using System.Net;
using System.Text.Encodings.Web;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using OpenShort.Api;
using OpenShort.Api.Controllers;
using OpenShort.Core.Interfaces;

namespace OpenShort.Tests.Api;

[TestFixture]
public class HealthEndpointTests
{
    private Mock<IAuthenticationService> _authentication = null!;
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    [SetUp]
    public async Task Setup()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        HealthEndpoint.AddServices(builder.Services);
        builder.Services.AddSingleton(new Mock<ILinkService>().Object);
        builder.Services.AddSingleton(new Mock<IDomainService>().Object);
        builder.Services.AddControllers().AddApplicationPart(typeof(RedirectController).Assembly);
        builder.Services.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions, NoAuthentication>("Test", null);
        builder.Services.AddAuthorization();

        _authentication = new Mock<IAuthenticationService>(MockBehavior.Strict);
        builder.Services.AddSingleton(_authentication.Object);

        _app = builder.Build();
        _app.UseRouting();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapControllers();
        HealthEndpoint.Map(_app);

        await _app.StartAsync();
        _client = _app.GetTestClient();
    }

    [TearDown]
    public async Task TearDown()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    // Authentication reads the JWT key from the database the first time: the health must not depend on it
    [Test]
    public async Task Health_ShouldAnswerWithoutAuthentication()
    {
        using var response = await _client.GetAsync("/api/health");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Be("Healthy");
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        _authentication.VerifyNoOtherCalls();
    }

    // Only the default scheme is needed: the service that would use it is the mock
    private class NoAuthentication(
        IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync() => Task.FromResult(AuthenticateResult.NoResult());
    }
}

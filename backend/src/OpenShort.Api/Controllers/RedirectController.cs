using Microsoft.AspNetCore.Mvc;
using OpenShort.Api.Validation;
using OpenShort.Core;
using OpenShort.Core.Entities;
using OpenShort.Core.Interfaces;
using System.Net;

namespace OpenShort.Api.Controllers;

[ApiController]
public class RedirectController : ControllerBase
{
    private const string RedirectProcessingErrorMessage = "An error occurred while processing the redirect.";
    private const string MissingLinkTemplateFileName = "missing-link.html";

    private readonly ILogger<RedirectController> _logger;
    private readonly ILinkService _linkService;
    private readonly IDomainService _domainService;
    private readonly IWebHostEnvironment _environment;

    public RedirectController(
        ILogger<RedirectController> logger,
        ILinkService linkService,
        IDomainService domainService,
        IWebHostEnvironment environment)
    {
        _logger = logger;
        _linkService = linkService;
        _domainService = domainService;
        _environment = environment;
    }

    [HttpGet("{slug}")]
    public async Task<IActionResult> RedirectToUrl(string slug)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(slug))
            {
                return BadRequest();
            }

            // The host as the browser sent it, without port: Request.Host turns a name written as "xn--"
            // back into its characters, and no stored host would match it
            HostNames.TryGetStoredForm(new HostString(Request.Headers.Host.ToString()).Host, out var host);

            // Get link and track click internally
            var link = await _linkService.ResolveAndTrackRedirectAsync(host, slug);

            if (link == null)
            {
                _logger.LogInformation("Redirect failed: Link not found or inactive for slug {Slug} on host {Host}", slug, host);
                return await HandleMissingLinkAsync(host, slug);
            }

            if (!WebUrl.TryGetLocation(link.DestinationUrl, out var location))
            {
                _logger.LogWarning("Redirect failed: the destination of slug {Slug} on host {Host} cannot be written in a Location header", slug, host);
                return await HandleMissingLinkAsync(host, slug);
            }

            _logger.LogInformation("Redirecting slug {Slug} to {DestinationUrl}", slug, location);

            if (link.RedirectType == RedirectType.Permanent)
            {
                return RedirectPermanent(location);
            }
            else
            {
                return Redirect(location);
            }
        }
        catch (Exception ex) when (!OpenShort.Infrastructure.Data.DatabaseBusyException.IsCauseOf(ex))
        {
            _logger.LogError(ex, "Unexpected error during redirection for slug {Slug}", slug);
            // We return a simple Problem detail, but usually for redirects we might just want a 500 error page.
            // Problem Details is fine for API-like behavior.
            return Problem(statusCode: StatusCodes.Status500InternalServerError, detail: RedirectProcessingErrorMessage);
        }
    }

    private async Task<IActionResult> HandleMissingLinkAsync(string host, string slug)
    {
        var domain = await _domainService.GetByHostForRedirectAsync(host);

        if (domain?.NotFoundBehavior == DomainNotFoundBehavior.RedirectToCustomUrl &&
            WebUrl.TryParse(domain.NotFoundRedirectUrl, out var customUrl) &&
            WebUrl.TryGetLocation(customUrl.ToString(), out var location))
        {
            _logger.LogInformation("Missing link on host {Host} redirected to custom 404 URL {Url}", host, location);
            return Redirect(location);
        }

        return BuildOpenShortNotFoundPage(host, slug);
    }

    private ContentResult BuildOpenShortNotFoundPage(string host, string slug)
    {
        var safeHost = WebUtility.HtmlEncode(HostNames.GetDisplayForm(host));
        var safeSlug = WebUtility.HtmlEncode(slug);
        var templatePath = Path.Combine(_environment.WebRootPath ?? Path.Combine(_environment.ContentRootPath, "wwwroot"), MissingLinkTemplateFileName);
        var template = System.IO.File.Exists(templatePath)
            ? System.IO.File.ReadAllText(templatePath)
            : "<!DOCTYPE html><html lang=\"en\"><body><h1>This short link is not available.</h1><p>Requested link: {{HOST}}/{{SLUG}}</p></body></html>";

        var html = template
            .Replace("{{HOST}}", safeHost, StringComparison.Ordinal)
            .Replace("{{SLUG}}", safeSlug, StringComparison.Ordinal);

        return new ContentResult
        {
            Content = html,
            ContentType = "text/html; charset=utf-8",
            StatusCode = StatusCodes.Status404NotFound
        };
    }
}

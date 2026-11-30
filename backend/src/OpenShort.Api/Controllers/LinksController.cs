using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OpenShort.Api.Validation;
using OpenShort.Core;
using OpenShort.Core.Entities;
using OpenShort.Core.Interfaces;
using System.ComponentModel.DataAnnotations;

namespace OpenShort.Api.Controllers;

[Route("api/[controller]")]
[ApiController]
[Authorize] // Require Authentication (JWT or ApiKey)
public class LinksController : ControllerBase
{
    private const string LinkNotFoundMessage = "Link not found.";
    private const string InvalidDestinationUrlMessage = "Destination URL must be an absolute http or https URL of at most 2048 characters.";
    private static readonly string TitleTooLongMessage = $"Title must be at most {LinkLimits.TitleMaxLength} characters.";
    private static readonly string NotesTooLongMessage = $"Notes must be at most {LinkLimits.NotesMaxLength} characters.";
    private const string DomainRequiredMessage = "Domain is required.";
    private const string DomainNotAuthorizedMessageTemplate = "Domain '{0}' is not authorized.";
    private const string DomainNotActiveMessageTemplate = "Domain '{0}' is not active.";
    private const string SlugConflictMessage = "Slug already in use for this domain.";
    private const string LinkUpdateConcurrencyMessage = "A concurrency error occurred. The record may have been modified or deleted by another user.";
    private const string UnexpectedLinkUpdateErrorMessage = "An unexpected error occurred while updating the link.";

    private readonly ILinkService _linkService;
    private readonly IDomainService _domainService;
    private readonly ILogger<LinksController> _logger;

    public LinksController(ILinkService linkService, IDomainService domainService, ILogger<LinksController> logger)
    {
        _linkService = linkService;
        _domainService = domainService;
        _logger = logger;
    }

    // GET: api/Links
    [HttpGet]
    public async Task<ActionResult<IEnumerable<Link>>> GetLinks()
    {
        return Ok(await _linkService.GetAllAsync());
    }

    // GET: api/Links/5
    [HttpGet("{id}")]
    public async Task<ActionResult<Link>> GetLink(long id)
    {
        var link = await _linkService.GetByIdAsync(id);

        if (link == null)
        {
            return Problem(statusCode: StatusCodes.Status404NotFound, detail: LinkNotFoundMessage);
        }

        return link;
    }

    // POST: api/Links
    [HttpPost]
    public async Task<ActionResult<Link>> CreateLink(CreateLinkDto dto)
    {
        // 1. URL Validation
        if (!TryFormatDestinationUrl(dto.DestinationUrl, out var formattedDestinationUrl))
        {
             return Problem(statusCode: StatusCodes.Status400BadRequest, detail: InvalidDestinationUrlMessage);
        }

        // 2. Domain Validation
        if (string.IsNullOrWhiteSpace(dto.Domain)) 
        {
             return Problem(statusCode: StatusCodes.Status400BadRequest, detail: DomainRequiredMessage);
        }

        // As hosts are stored: a domain written with its own characters is the one in the "xn--" form
        HostNames.TryGetStoredForm(dto.Domain.Trim(), out var targetDomainHost);

        var authorizedDomain = await _domainService.GetByHostAsync(targetDomainHost);

        if (authorizedDomain == null)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, detail: string.Format(DomainNotAuthorizedMessageTemplate, targetDomainHost));
        }

        if (!authorizedDomain.IsActive)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, detail: string.Format(DomainNotActiveMessageTemplate, targetDomainHost));
        }

        // 3. Create Link via Service
        var link = new Link
        {
            DestinationUrl = formattedDestinationUrl,
            Slug = dto.Slug?.ToLowerInvariant() ?? string.Empty,
            Domain = targetDomainHost,
            RedirectType = dto.RedirectType,
            Title = dto.Title,
            Notes = dto.Notes,
            IsActive = dto.IsActive,
        };

        var createdLink = await _linkService.CreateAsync(link);

        if (createdLink == null)
        {
             return Problem(statusCode: StatusCodes.Status409Conflict, detail: SlugConflictMessage);
        }

        return CreatedAtAction("GetLink", new { id = createdLink.Id }, createdLink);
    }

    // PUT: api/Links/5
    [HttpPut("{id}")]
    public async Task<IActionResult> UpdateLink(long id, UpdateLinkDto dto)
    {
        // 1. Fetch existing link
        var existingLink = await _linkService.GetByIdAsync(id);
        if (existingLink == null)
        {
            return Problem(statusCode: StatusCodes.Status404NotFound, detail: LinkNotFoundMessage);
        }

        // 2. Validation. A value that is not changed is kept as it is: a link stored by an earlier
        // version with another scheme, or with a title or notes over the limit, can still be
        // renamed or turned off
        var formattedDestinationUrl = existingLink.DestinationUrl;
        if (dto.DestinationUrl != existingLink.DestinationUrl &&
            !TryFormatDestinationUrl(dto.DestinationUrl, out formattedDestinationUrl))
        {
            // The dashboard sends the stored destination encoded: a destination stored decoded by a
            // version before 0.4.1, too long once it is encoded, is still the same one and is kept
            if (!IsTheStoredDestinationEncoded(dto.DestinationUrl, existingLink.DestinationUrl))
            {
                return Problem(statusCode: StatusCodes.Status400BadRequest, detail: InvalidDestinationUrlMessage);
            }

            formattedDestinationUrl = existingLink.DestinationUrl;
        }

        if (dto.Title != existingLink.Title && dto.Title?.Length > LinkLimits.TitleMaxLength)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, detail: TitleTooLongMessage);
        }

        if (dto.Notes != existingLink.Notes && dto.Notes?.Length > LinkLimits.NotesMaxLength)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, detail: NotesTooLongMessage);
        }

        // 3. Update fields
        existingLink.DestinationUrl = formattedDestinationUrl;
        existingLink.RedirectType = dto.RedirectType;
        existingLink.Title = dto.Title;
        existingLink.Notes = dto.Notes;
        existingLink.IsActive = dto.IsActive;

        try
        {
            var success = await _linkService.UpdateAsync(existingLink);
            if (!success)
            {
                return Problem(statusCode: StatusCodes.Status404NotFound, detail: LinkNotFoundMessage);
            }
        }
        catch (Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException ex)
        {
            _logger.LogError(ex, "Concurrency error while updating link {LinkId}", id);
            return Problem(statusCode: StatusCodes.Status500InternalServerError, detail: LinkUpdateConcurrencyMessage);
        }
        catch (Exception ex) when (!OpenShort.Infrastructure.Data.DatabaseBusyException.IsCauseOf(ex))
        {
            _logger.LogError(ex, "Unexpected error while updating link {LinkId}", id);
            return Problem(statusCode: StatusCodes.Status500InternalServerError, detail: UnexpectedLinkUpdateErrorMessage);
        }

        return NoContent();
    }

    // DELETE: api/Links/5
    [HttpDelete("{id}")]
    public async Task<IActionResult> DeleteLink(long id)
    {
        var success = await _linkService.DeleteAsync(id);
        if (!success)
        {
             return Problem(statusCode: StatusCodes.Status404NotFound, detail: LinkNotFoundMessage);
        }

        return NoContent();
    }

    private static bool IsTheStoredDestinationEncoded(string destinationUrl, string storedDestinationUrl)
    {
        return WebUrl.TryParse(destinationUrl, out var url) && WebUrl.TryEncode(url, out var encoded) &&
            WebUrl.TryParse(storedDestinationUrl, out var storedUrl) && WebUrl.TryEncode(storedUrl, out var storedEncoded) &&
            encoded == storedEncoded;
    }

    // The destination as it is stored: scheme and host in lower case, ASCII characters only
    private static bool TryFormatDestinationUrl(string destinationUrl, out string formattedDestinationUrl)
    {
        formattedDestinationUrl = string.Empty;
        if (!WebUrl.TryParse(destinationUrl, out var url) || !WebUrl.TryEncode(url, out formattedDestinationUrl))
        {
            return false;
        }

        // The stored form can be longer than the one that was sent
        return formattedDestinationUrl.Length <= LinkLimits.DestinationUrlMaxLength;
    }
}

// The lengths of the columns of a link
public static class LinkLimits
{
    public const int SlugMaxLength = 50;

    // A slug is one segment of the path of the short URL, and must reach its link as it is written:
    // "/" can never do it, "?", "#", a space or a letter with an accent only once they are encoded.
    // "." is left out because the name of a file can be served in place of the link. The set is kept
    // to the characters that need no thought: nothing else is allowed, "~" included
    public const string SlugPattern = "^[A-Za-z0-9_-]+$";
    public const string InvalidSlugMessage = "Slug can contain only letters, digits, '-' and '_'.";
    public const int DestinationUrlMaxLength = 2048;
    public const int TitleMaxLength = 100;
    public const int NotesMaxLength = 500;
}

public class CreateLinkDto
{
    [StringLength(LinkLimits.DestinationUrlMaxLength)]
    public required string DestinationUrl { get; set; }

    // Null or empty: the slug is generated
    [StringLength(LinkLimits.SlugMaxLength)]
    [RegularExpression(LinkLimits.SlugPattern, ErrorMessage = LinkLimits.InvalidSlugMessage)]
    public string? Slug { get; set; }

    public string? Domain { get; set; }
    public RedirectType RedirectType { get; set; } = RedirectType.Permanent;

    [StringLength(LinkLimits.TitleMaxLength)]
    public string? Title { get; set; }

    [StringLength(LinkLimits.NotesMaxLength)]
    public string? Notes { get; set; }

    public bool IsActive { get; set; } = true;
}

// The lengths are checked by the controller, which accepts a value that is not changed
public class UpdateLinkDto
{
    public required string DestinationUrl { get; set; }

    public RedirectType RedirectType { get; set; } = RedirectType.Permanent;

    public string? Title { get; set; }

    public string? Notes { get; set; }

    public bool IsActive { get; set; } = true;
}

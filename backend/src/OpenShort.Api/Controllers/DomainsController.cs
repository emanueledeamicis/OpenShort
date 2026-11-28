using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OpenShort.Api.Validation;
using OpenShort.Core.Entities;
using OpenShort.Core.Interfaces;
using System.ComponentModel.DataAnnotations;

namespace OpenShort.Api.Controllers;

[Route("api/[controller]")]
[ApiController]
[Authorize]
public class DomainsController : ControllerBase
{
    private const string DomainNotFoundMessage = "Domain not found.";
    private const string DomainAlreadyExistsMessage = "Domain already exists.";
    private const string InvalidCustomUrlMessage = "An absolute http or https custom 404 URL is required when redirect mode is enabled.";
    private const string CustomUrlTooLongMessage = "The custom 404 URL must be at most 2048 characters.";
    public const int NotFoundRedirectUrlMaxLength = 2048;

    private readonly IDomainService _domainService;
    private readonly ILogger<DomainsController> _logger;

    public DomainsController(IDomainService domainService, ILogger<DomainsController> logger)
    {
        _domainService = domainService;
        _logger = logger;
    }

    // GET: api/Domains
    [HttpGet]
    public async Task<ActionResult<IEnumerable<Domain>>> GetDomains()
    {
        return new List<Domain>(await _domainService.GetAllAsync());
    }

    // GET: api/Domains/5
    [HttpGet("{id}")]
    public async Task<ActionResult<Domain>> GetDomain(long id)
    {
        var domain = await _domainService.GetByIdAsync(id);

        if (domain == null)
        {
            return Problem(statusCode: StatusCodes.Status404NotFound, detail: DomainNotFoundMessage);
        }

        return domain;
    }

    // POST: api/Domains
    [HttpPost]
    public async Task<ActionResult<Domain>> CreateDomain(CreateDomainDto dto)
    {
        var domain = new Domain
        {
            Host = dto.Host.ToLowerInvariant(),
            IsActive = true
        };

        var createdDomain = await _domainService.CreateAsync(domain);

        if (createdDomain == null)
        {
            _logger.LogWarning("Domain creation failed because the host already exists: {Host}", dto.Host);
            return Problem(statusCode: StatusCodes.Status409Conflict, detail: DomainAlreadyExistsMessage);
        }

        _logger.LogInformation("Domain created: {Host}", createdDomain.Host);
        return CreatedAtAction("GetDomain", new { id = createdDomain.Id }, createdDomain);
    }

    // PUT: api/Domains/5
    [HttpPut("{id}")]
    public async Task<IActionResult> UpdateDomain(long id, UpdateDomainDto dto)
    {
        var domain = await _domainService.GetByIdAsync(id);
        if (domain == null)
        {
            return Problem(statusCode: StatusCodes.Status404NotFound, detail: DomainNotFoundMessage);
        }

        // Stored as it is sent to the visitor: with ASCII characters only
        string? notFoundRedirectUrl = null;
        if (dto.NotFoundBehavior == DomainNotFoundBehavior.RedirectToCustomUrl &&
            (!WebUrl.TryParse(dto.NotFoundRedirectUrl, out var customUrl) || !WebUrl.TryEncode(customUrl, out notFoundRedirectUrl)))
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, detail: InvalidCustomUrlMessage);
        }

        // The stored form can be longer than the one that was sent
        if (notFoundRedirectUrl?.Length > NotFoundRedirectUrlMaxLength)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, detail: CustomUrlTooLongMessage);
        }

        domain.IsActive = dto.IsActive;
        domain.NotFoundBehavior = dto.NotFoundBehavior;
        domain.NotFoundRedirectUrl = notFoundRedirectUrl;

        await _domainService.UpdateAsync(domain);

        _logger.LogInformation("Domain settings updated: {Host}", domain.Host);
        return Ok(domain);
    }

    // GET: api/Domains/5/link-count
    [HttpGet("{id}/link-count")]
    public async Task<ActionResult<int>> GetLinkCount(long id)
    {
        var domain = await _domainService.GetByIdAsync(id);
        if (domain == null)
        {
            return Problem(statusCode: StatusCodes.Status404NotFound, detail: DomainNotFoundMessage);
        }

        var count = await _domainService.GetLinkCountByDomainIdAsync(id);
        return Ok(count);
    }

    // DELETE: api/Domains/5
    [HttpDelete("{id}")]
    public async Task<IActionResult> DeleteDomain(long id)
    {
        var success = await _domainService.DeleteAsync(id);
        if (!success)
        {
            return Problem(statusCode: StatusCodes.Status404NotFound, detail: DomainNotFoundMessage);
        }

        _logger.LogInformation("Domain deleted: {DomainId}", id);
        return NoContent();
    }
}

// The rule for the host of a new domain
public static class DomainLimits
{
    // The longest name the DNS allows
    public const int HostMaxLength = 253;

    // A short link is found by the host the visitor asks for, without the port: a host is stored
    // the way a browser sends it. Labels of letters, digits and hyphens, separated by dots: a
    // domain name, "localhost" or the name of a machine, an IPv4 address. A port, a scheme or a
    // path make a domain that no request matches. "_" is left out: it separates the host from the
    // slug in the key of the redirect cache. A name with letters outside ASCII goes in its "xn--" form
    public const string HostPattern = @"^[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?(\.[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?)*$";
    public const string InvalidHostMessage = "Host must be a domain name, 'localhost' or an IPv4 address, without scheme, port or path.";
}

public class CreateDomainDto
{
    [Required]
    [StringLength(DomainLimits.HostMaxLength)]
    [RegularExpression(DomainLimits.HostPattern, ErrorMessage = DomainLimits.InvalidHostMessage)]
    public string Host { get; set; } = string.Empty;
}

public class UpdateDomainDto
{
    public bool IsActive { get; set; }

    public DomainNotFoundBehavior NotFoundBehavior { get; set; }

    [MaxLength(DomainsController.NotFoundRedirectUrlMaxLength)]
    public string? NotFoundRedirectUrl { get; set; }
}

using Microsoft.EntityFrameworkCore;
using OpenShort.Core.Entities;
using OpenShort.Core.Interfaces;
using OpenShort.Infrastructure.Data;

namespace OpenShort.Infrastructure.Services;

public class DomainService : IDomainService
{
    private const string CacheDurationSecondsSettingKey = "CacheDurationSeconds";

    private readonly AppDbContext _context;
    private readonly RedirectCache _redirectCache;
    private readonly ISettingService _settingService;

    public DomainService(AppDbContext context, RedirectCache redirectCache, ISettingService settingService)
    {
        _context = context;
        _redirectCache = redirectCache;
        _settingService = settingService;
    }

    public async Task<IEnumerable<Domain>> GetAllAsync()
    {
        return await _context.Domains.ToListAsync();
    }

    public async Task<Domain?> GetByIdAsync(long id)
    {
        return await _context.Domains.FindAsync(id);
    }

    public async Task<Domain?> GetByHostAsync(string host)
    {
        return await _context.Domains.FirstOrDefaultAsync(d => d.Host == host);
    }

    // For the public redirect, through the cache: a domain to read, not to change
    public async Task<Domain?> GetByHostForRedirectAsync(string host)
    {
        if (_redirectCache.TryGetDomain(host, out var domain))
        {
            return domain;
        }

        var cacheSnapshot = _redirectCache.TakeSnapshot();
        domain = await _context.Domains.AsNoTracking().FirstOrDefaultAsync(d => d.Host == host);

        if (domain != null || RedirectCache.CanKeepAsMissing(host))
        {
            var cacheDurationSeconds = await _settingService.GetSettingAsync(CacheDurationSecondsSettingKey, 60);
            if (cacheDurationSeconds > 0)
            {
                _redirectCache.SetDomain(host, domain, RedirectCache.GetDuration(cacheDurationSeconds, found: domain != null), cacheSnapshot);
            }
        }

        return domain;
    }

    public async Task<Domain?> CreateAsync(Domain domain)
    {
        if (await _context.Domains.AnyAsync(d => d.Host == domain.Host))
        {
            return null; // Domain already exists
        }

        _context.Domains.Add(domain);
        await _context.SaveChangesAsync();

        // Its host and its links may be in the cache as missing
        _redirectCache.Clear();

        return domain;
    }

    public async Task<bool> UpdateAsync(Domain domain)
    {
        _context.Entry(domain).State = EntityState.Modified;

        try
        {
            await _context.SaveChangesAsync();

            // The links of a domain turned off must stop at once, those of a domain turned on start at once,
            // and the settings for a missing link apply at once
            _redirectCache.Clear();

            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return await ExistsAsync(domain.Id);
        }
    }

    public async Task<bool> DeleteAsync(long id)
    {
        var domain = await _context.Domains.FindAsync(id);
        if (domain == null)
        {
            return false;
        }

        // Delete all associated links first (cascade delete)
        var associatedLinks = await _context.Links.Where(l => l.Domain == domain.Host).ToListAsync();
        if (associatedLinks.Count > 0)
        {
            _context.Links.RemoveRange(associatedLinks);
        }

        _context.Domains.Remove(domain);
        await _context.SaveChangesAsync();

        // The deleted links must stop at once, not when their cache entry expires
        _redirectCache.Clear();

        return true;
    }

    public async Task<bool> ExistsAsync(long id)
    {
        return await _context.Domains.AnyAsync(e => e.Id == id);
    }

    public async Task<int> GetLinkCountByDomainIdAsync(long domainId)
    {
        var domain = await _context.Domains.FindAsync(domainId);
        if (domain == null)
        {
            return 0;
        }
        return await _context.Links.CountAsync(l => l.Domain == domain.Host);
    }
}

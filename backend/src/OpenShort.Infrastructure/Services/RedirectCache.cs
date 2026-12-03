using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Primitives;
using OpenShort.Core;
using OpenShort.Core.Entities;

namespace OpenShort.Infrastructure.Services;

// The links and the domains already looked up by the public redirect, kept in memory for a short time.
// What was not found is kept too, as null: requests for a missing link do not reach the database again
public class RedirectCache
{
    private readonly IMemoryCache _cache;
    private readonly object _removalLock = new();

    // Every entry is tied to the generation it was stored in: cancelling it removes them all.
    // The memory cache cannot list its keys, so the entries of one domain cannot be removed one by one
    private CancellationTokenSource _generation = new();
    private long _removals;

    // The longest time a missing link or domain is kept: the host and the slug come from whoever sends
    // the request, and each new pair takes an entry. The memory cache removes an expired entry when it is
    // read again or at its scan, once a minute, so an entry nobody asks for again stays about a minute more
    public static readonly TimeSpan MaxMissingDuration = TimeSpan.FromSeconds(10);

    // Only a host and a slug that a new domain and a new link could have are kept as missing: each entry
    // stays small, whatever the request. The others reach the database every time, as before. This also
    // leaves out the requests that the database could match with a slug written another way (MySQL
    // ignores accents, and with some collations the spaces at the end): those are not removed when the link
    // is created, and would answer 404 until they expire
    public static bool CanKeepAsMissing(string host, string slug)
    {
        return HostNames.IsValid(host) && Slugs.IsValid(slug);
    }

    public static bool CanKeepAsMissing(string host)
    {
        return HostNames.IsValid(host);
    }

    // How long to keep an entry, given the duration set for the cache
    public static TimeSpan GetDuration(int cacheDurationSeconds, bool found)
    {
        var duration = TimeSpan.FromSeconds(cacheDurationSeconds);
        return found || duration < MaxMissingDuration ? duration : MaxMissingDuration;
    }

    public RedirectCache(IMemoryCache cache)
    {
        _cache = cache;
    }

    // The state of the cache at one moment: Set uses it to tell whether something was removed since then
    public readonly record struct Snapshot(CancellationToken Generation, long Removals);

    // To be taken before loading a link from the database, and passed to Set
    public Snapshot TakeSnapshot()
    {
        lock (_removalLock)
        {
            return new Snapshot(_generation.Token, _removals);
        }
    }

    // True also for a link known to be missing, with link null
    public bool TryGet(string domain, string slug, out Link? link)
    {
        return _cache.TryGetValue(BuildKey(domain, slug), out link);
    }

    // A link loaded before something was removed is not stored: it may be what had to go. Null stores
    // the link as missing: creating it removes the entry like changing it does
    public void Set(string domain, string slug, Link? link, TimeSpan duration, Snapshot loadedAt)
    {
        var options = new MemoryCacheEntryOptions()
            .SetAbsoluteExpiration(duration)
            .AddExpirationToken(new CancellationChangeToken(loadedAt.Generation));

        lock (_removalLock)
        {
            if (loadedAt.Removals != _removals)
            {
                return;
            }

            _cache.Set(BuildKey(domain, slug), link, options);
        }
    }

    public void Remove(string domain, string slug)
    {
        lock (_removalLock)
        {
            _removals++;
            _cache.Remove(BuildKey(domain, slug));
        }
    }

    // True also for a host that is not a domain, with domain null
    public bool TryGetDomain(string host, out Domain? domain)
    {
        return _cache.TryGetValue(new DomainKey(host.ToLowerInvariant()), out domain);
    }

    // Every change to a domain empties the whole cache, so the generation is enough to tell whether
    // the domain changed after it was loaded
    public void SetDomain(string host, Domain? domain, TimeSpan duration, Snapshot loadedAt)
    {
        var options = new MemoryCacheEntryOptions()
            .SetAbsoluteExpiration(duration)
            .AddExpirationToken(new CancellationChangeToken(loadedAt.Generation));

        _cache.Set(new DomainKey(host.ToLowerInvariant()), domain, options);
    }

    // Removes every link and every domain. The old source is not disposed: a request may still hold its token
    public void Clear()
    {
        CancellationTokenSource previous;
        lock (_removalLock)
        {
            previous = _generation;
            _generation = new CancellationTokenSource();
        }

        previous.Cancel();
    }

    // One entry for a link, however the host and the slug are written in the request. The two parts
    // are kept apart: joined in one string, host "a_b" with slug "c" and host "a" with slug "b_c"
    // would be the same entry
    private readonly record struct Key(string Domain, string Slug);

    private readonly record struct DomainKey(string Host);

    private static Key BuildKey(string domain, string slug) => new(domain.ToLowerInvariant(), slug.ToLowerInvariant());
}

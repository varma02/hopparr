using Microsoft.Extensions.Caching.Memory;

namespace Hopparr.Server.Sites;

/// <summary>Remembers tech info for a day, so that a repeated search costs the site less.</summary>
public sealed class TechInfoReader(IMemoryCache cache)
{
    /// <summary>How many torrents to read at once.</summary>
    public const int Parallel = 2;

    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(1);

    /// <param name="techInfo">Gets what was read, by torrent ID. A null value means that the torrent has none.</param>
    public async Task ReadAsync(
        ITorrentSite site, IEnumerable<SiteTorrent> torrents, Dictionary<string, TechInfo?> techInfo, CancellationToken ct)
    {
        var fetched = await Task.WhenAll(torrents.Select(async t => (t.Id, Tech: await cache.GetOrCreateAsync(("tech info", t.Id), entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = Lifetime;
            return site.GetTechInfoAsync(t.Id, ct);
        }))));
        foreach (var (id, tech) in fetched)
            techInfo[id] = tech;
    }
}

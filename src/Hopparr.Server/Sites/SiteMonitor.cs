using Hopparr.Server.Alerts;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Sites;

/// <summary>Every use of the site goes through here, so that a lost login or a changed page is alerted once.</summary>
public sealed class SiteMonitor(ITorrentSite site, SiteStatusStore statuses)
{
    public SiteView View => new(site.Id, statuses.Get(site.Id));

    /// <exception cref="SiteLoginRequiredException">Also thrown without contacting the site, until an admin has logged in.</exception>
    /// <exception cref="SiteLayoutException"/>
    public async Task<T> UseAsync<T>(Func<ITorrentSite, Task<T>> work)
    {
        if (statuses.Get(site.Id) == SiteStatus.LoginRequired) throw new SiteLoginRequiredException(site.Id);
        try
        {
            var result = await work(site);
            statuses.Set(site.Id, SiteStatus.Ok);
            return result;
        }
        catch (SiteLoginRequiredException)
        {
            statuses.Set(site.Id, SiteStatus.LoginRequired, AlertText.LoginRequired(site.Id));
            throw;
        }
        catch (SiteLayoutException)
        {
            statuses.Set(site.Id, SiteStatus.LayoutChanged, AlertText.LayoutChanged(site.Id));
            throw;
        }
    }

    public async Task LoginAsync(string? twoFactorCode, CancellationToken ct)
    {
        await site.LoginAsync(twoFactorCode, ct);
        statuses.Set(site.Id, SiteStatus.Ok);
    }
}

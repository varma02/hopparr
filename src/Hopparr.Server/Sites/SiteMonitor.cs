using Hopparr.Server.Alerts;
using Hopparr.Server.Api;
using Hopparr.Server.Storage;

namespace Hopparr.Server.Sites;

/// <summary>Every use of the site goes through here, so that a lost login or a changed page is alerted once.</summary>
public sealed class SiteMonitor(ITorrentSite site, StatusStore statuses, AccountStore accounts, AlertText alertText)
{
    public SiteView View => new(site.Id, statuses.Get<SiteStatus>(site.Id), accounts.GetSite(site.Id)?.UserName);

    /// <exception cref="SiteLoginRequiredException">Also thrown without contacting the site, until an admin has logged in.</exception>
    /// <exception cref="SiteLayoutException"/>
    public async Task<T> UseAsync<T>(Func<ITorrentSite, Task<T>> work)
    {
        if (statuses.Get<SiteStatus>(site.Id) == SiteStatus.LoginRequired) throw new SiteLoginRequiredException(site.Id);
        try
        {
            var result = await work(site);
            statuses.Set(site.Id, SiteStatus.Ok);
            return result;
        }
        catch (SiteLoginRequiredException)
        {
            statuses.Set(site.Id, SiteStatus.LoginRequired, alertText.LoginRequired(site.Id));
            throw;
        }
        catch (SiteLayoutException)
        {
            statuses.Set(site.Id, SiteStatus.LayoutChanged, alertText.LayoutChanged(site.Id));
            throw;
        }
    }

    /// <summary>Used by the next login; a session that is still valid goes on.</summary>
    public void SaveCredentials(SiteCredentials credentials) => accounts.SaveSite(site.Id, credentials);

    public async Task LoginAsync(string? twoFactorCode, CancellationToken ct)
    {
        var credentials = accounts.GetSite(site.Id) ?? throw new ApiException(ErrorCode.SiteCredentialsMissing);
        await site.LoginAsync(credentials, twoFactorCode, ct);
        statuses.Set(site.Id, SiteStatus.Ok);
    }
}

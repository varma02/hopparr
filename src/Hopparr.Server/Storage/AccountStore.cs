namespace Hopparr.Server.Storage;

/// <summary>Secrets the admin sets in the panel. They never leave the server except to log in or to post.</summary>
public sealed class AccountStore(Database database)
{
    public SiteCredentials? GetSite(string siteId)
    {
        using var connection = database.Open();
        return connection.Query(
            "SELECT user_name, password FROM site_credentials WHERE site_id = $site",
            r => new SiteCredentials(r.GetString(0), r.GetString(1)),
            ("$site", siteId)).SingleOrDefault();
    }

    public void SaveSite(string siteId, SiteCredentials credentials)
    {
        using var connection = database.Open();
        connection.Execute(
            "INSERT OR REPLACE INTO site_credentials (site_id, user_name, password) VALUES ($site, $user, $password)",
            ("$site", siteId), ("$user", credentials.UserName), ("$password", credentials.Password));
    }

    public Uri? GetDiscordWebhook()
    {
        using var connection = database.Open();
        return connection.Query("SELECT webhook FROM discord", r => new Uri(r.GetString(0))).SingleOrDefault();
    }

    public void SaveDiscordWebhook(Uri? webhook)
    {
        using var connection = database.Open();
        if (webhook is null)
            connection.Execute("DELETE FROM discord");
        else
            connection.Execute("INSERT OR REPLACE INTO discord (id, webhook) VALUES (1, $webhook)", ("$webhook", webhook.AbsoluteUri));
    }
}

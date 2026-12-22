namespace Hopparr.Server.Storage;

/// <summary>Whether a torrent site works. It is saved, so that a restart does not repeat the alert.</summary>
public sealed class SiteStatusStore(Database database)
{
    public SiteStatus Get(string siteId)
    {
        using var connection = database.Open();
        return connection
            .Query("SELECT status FROM sites WHERE id = $id", r => Enum.Parse<SiteStatus>(r.GetString(0)), ("$id", siteId))
            .SingleOrDefault(SiteStatus.Ok);
    }

    /// <param name="alert">Sent only if the status was a different one before.</param>
    public void Set(string siteId, SiteStatus status, string? alert = null) => database.InTransaction(connection =>
    {
        var changed = connection.Execute(
            """
            INSERT INTO sites (id, status) VALUES ($id, $status)
            ON CONFLICT DO UPDATE SET status = excluded.status WHERE status <> excluded.status
            """,
            ("$id", siteId), ("$status", status)) == 1;
        if (changed && alert is not null) AlertStore.Add(connection, alert);
        return changed;
    });
}

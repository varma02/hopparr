namespace Hopparr.Server.Storage;

/// <summary>
/// Whether the things Hopparr depends on work: the site, the services, the library folder. Each has an enum that
/// starts with Ok. It is saved, so that a restart does not repeat an alert.
/// </summary>
public sealed class StatusStore(Database database)
{
    public T Get<T>(string subject) where T : struct, Enum
    {
        using var connection = database.Open();
        return connection
            .Query("SELECT status FROM statuses WHERE subject = $subject", r => Enum.Parse<T>(r.GetString(0)), ("$subject", subject))
            .SingleOrDefault();
    }

    /// <param name="alert">Sent only if the status was a different one before.</param>
    public void Set<T>(string subject, T status, string? alert = null) where T : struct, Enum => database.InTransaction(connection =>
    {
        var changed = connection.Execute(
            """
            INSERT INTO statuses (subject, status) VALUES ($subject, $status)
            ON CONFLICT DO UPDATE SET status = excluded.status WHERE status <> excluded.status
            """,
            ("$subject", subject), ("$status", status)) == 1;
        if (changed && alert is not null) AlertStore.Add(connection, subject, [status], alert);
        return changed;
    });
}

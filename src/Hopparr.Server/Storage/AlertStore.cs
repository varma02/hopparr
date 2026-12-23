using Microsoft.Data.Sqlite;

namespace Hopparr.Server.Storage;

/// <summary>
/// Discord messages that still have to be sent. An alert is saved in the same transaction as the change that causes it,
/// so it is sent once even when Discord is down or Hopparr restarts.
/// </summary>
public sealed class AlertStore(Database database)
{
    /// <summary>Replaces an unsent alert of the same source.</summary>
    /// <param name="source">
    /// The ID of a request or report, or the subject of a status. For missing episodes, the ID of the season's request with the
    /// episodes after a slash: such an alert holds as long as the request is not found or downloads others.
    /// </param>
    /// <param name="status">What the source changed to. Once it changes again, the alert is outdated.</param>
    public static void Add(SqliteConnection connection, object source, Enum status, string text) => connection.Execute(
        "INSERT OR REPLACE INTO alerts (source, status, text) VALUES ($source, $status, $text)",
        ("$source", source), ("$status", status), ("$text", text));

    /// <summary>The oldest alert whose reason still exists. Drops the outdated ones.</summary>
    public (long Id, string Text)? Next() => database.InTransaction(connection =>
    {
        connection.Execute(
            """
            DELETE FROM alerts WHERE status IS NOT coalesce(
                (SELECT status FROM requests WHERE id = source),
                (SELECT status FROM reports WHERE id = source),
                (SELECT status FROM season_requests WHERE id = source),
                (SELECT iif(status = 'Downloading', 'NotFound', status) FROM season_requests WHERE source LIKE id || '/%'),
                (SELECT status FROM statuses WHERE subject = source))
            """);
        return connection
            .Query("SELECT id, text FROM alerts ORDER BY id LIMIT 1", r => ((long, string)?)(r.GetInt64(0), r.GetString(1)))
            .SingleOrDefault();
    });

    public void Remove(long id)
    {
        using var connection = database.Open();
        connection.Execute("DELETE FROM alerts WHERE id = $id", ("$id", id));
    }
}

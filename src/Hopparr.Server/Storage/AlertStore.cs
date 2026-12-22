using Microsoft.Data.Sqlite;

namespace Hopparr.Server.Storage;

/// <summary>
/// Discord messages that still have to be sent. An alert is saved in the same transaction as the change that causes it,
/// so it is sent once even when Discord is down or Hopparr restarts.
/// </summary>
public sealed class AlertStore(Database database)
{
    public static void Add(SqliteConnection connection, string text) =>
        connection.Execute("INSERT INTO alerts (text) VALUES ($text)", ("$text", text));

    public IReadOnlyList<(long Id, string Text)> GetAll()
    {
        using var connection = database.Open();
        return connection.Query("SELECT id, text FROM alerts ORDER BY id", r => (r.GetInt64(0), r.GetString(1)));
    }

    public void Remove(long id)
    {
        using var connection = database.Open();
        connection.Execute("DELETE FROM alerts WHERE id = $id", ("$id", id));
    }
}

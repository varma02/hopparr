using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Hopparr.Server.Storage;

/// <summary>
/// Discord messages that still have to be sent. An alert is saved in the same transaction as the change that causes it,
/// so it is sent once even when Discord is down or Hopparr restarts.
/// </summary>
public sealed class AlertStore(Database database)
{
    /// <summary>Replaces an unsent alert of the same source about the same episodes.</summary>
    /// <param name="source">The ID of a request or report, or the subject of a status.</param>
    /// <param name="holdsWhile">The statuses of the source in which the alert is still true. Once it has another one, the alert is outdated.</param>
    /// <param name="episodes">The missing ones that the alert is about; null for all other alerts.</param>
    public static void Add<TStatus>(
        SqliteConnection connection, object source, IReadOnlyList<TStatus> holdsWhile, string text, IReadOnlyList<int>? episodes = null)
        where TStatus : struct, Enum => connection.Execute(
        "INSERT OR REPLACE INTO alerts (source, episodes, holds_while, text) VALUES ($source, $episodes, $holdsWhile, $text)",
        ("$source", source), ("$episodes", JsonSerializer.Serialize(episodes ?? [])),
        ("$holdsWhile", JsonSerializer.Serialize(holdsWhile.Select(s => $"{s}"))), ("$text", text));

    /// <summary>The oldest alert whose reason still exists. Drops the outdated ones.</summary>
    public (long Id, string Text)? Next() => database.InTransaction(connection =>
    {
        connection.Execute(
            """
            DELETE FROM alerts WHERE NOT EXISTS (SELECT 1 FROM json_each(holds_while) WHERE value = coalesce(
                (SELECT status FROM requests WHERE id = source),
                (SELECT status FROM reports WHERE id = source),
                (SELECT status FROM season_requests WHERE id = source),
                (SELECT status FROM statuses WHERE subject = source)))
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

/// <summary>What Discord is told about a request.</summary>
/// <param name="HoldsWhile">See <see cref="AlertStore.Add"/>, like <paramref name="Episodes"/>.</param>
public sealed record RequestAlert(string Text, IReadOnlyList<RequestStatus> HoldsWhile, IReadOnlyList<int>? Episodes = null);

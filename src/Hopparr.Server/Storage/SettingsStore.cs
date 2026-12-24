using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Hopparr.Server.Storage;

/// <summary>What the admin adjusts in the panel.</summary>
public sealed class SettingsStore(Database database)
{
    public ServerSettings Get()
    {
        using var connection = database.Open();
        return Read(connection);
    }

    /// <summary>Changes the settings as they are now, so that two changes at the same time are both kept.</summary>
    /// <param name="change">May throw; nothing is saved then.</param>
    /// <returns>The settings after it.</returns>
    public ServerSettings Update(Func<ServerSettings, ServerSettings> change) => database.InTransaction(connection => Save(connection, change(Read(connection))));

    /// <summary>The global limits, and those of the users that do not follow them.</summary>
    public RequestLimits GetLimits()
    {
        using var connection = database.Open();
        return ReadLimits(connection);
    }

    /// <summary>Saves all of it or nothing. See <see cref="KindLimits"/> for which users change.</summary>
    /// <returns>All limits after it.</returns>
    public RequestLimits SaveLimits(RequestLimits limits) => database.InTransaction(connection =>
    {
        Save(connection, Read(connection) with { GlobalLimit = limits.Movies.Global, GlobalSeriesLimit = limits.Series.Global });
        foreach (var limit in limits.Movies.Users) Save(connection, nameof(limits.Movies), limit);
        foreach (var limit in limits.Series.Users) Save(connection, nameof(limits.Series), limit);
        return ReadLimits(connection);
    });

    private static ServerSettings Read(SqliteConnection connection) => connection
        .Query("SELECT json FROM settings", r => JsonSerializer.Deserialize<ServerSettings>(r.GetString(0))!)
        .SingleOrDefault(ServerSettings.Default);

    private static ServerSettings Save(SqliteConnection connection, ServerSettings settings)
    {
        connection.Execute("INSERT OR REPLACE INTO settings (id, json) VALUES (1, $json)", ("$json", JsonSerializer.Serialize(settings)));
        return settings;
    }

    private static RequestLimits ReadLimits(SqliteConnection connection)
    {
        var settings = Read(connection);
        return new RequestLimits(
            new KindLimits(settings.GlobalLimit, ReadUsers(connection, nameof(RequestLimits.Movies))),
            new KindLimits(settings.GlobalSeriesLimit, ReadUsers(connection, nameof(RequestLimits.Series))));
    }

    /// <param name="kind">What it counts: the name of the property in <see cref="RequestLimits"/>.</param>
    private static List<UserLimit> ReadUsers(SqliteConnection connection, string kind) => connection.Query(
        "SELECT user_id, mode, count, days FROM user_limits WHERE kind = $kind",
        r => new UserLimit(
            r.GetGuid(0),
            Enum.Parse<UserLimitMode>(r.GetString(1)),
            r.IsDBNull(2) ? null : new RequestLimit(r.GetInt32(2), r.GetInt32(3))),
        ("$kind", kind));

    private static void Save(SqliteConnection connection, string kind, UserLimit limit)
    {
        if (limit.Mode == UserLimitMode.Global)
            connection.Execute("DELETE FROM user_limits WHERE kind = $kind AND user_id = $user", ("$kind", kind), ("$user", limit.UserId));
        else
            connection.Execute(
                "INSERT OR REPLACE INTO user_limits (kind, user_id, mode, count, days) VALUES ($kind, $user, $mode, $count, $days)",
                ("$kind", kind), ("$user", limit.UserId), ("$mode", limit.Mode), ("$count", limit.Limit?.Count), ("$days", limit.Limit?.Days));
    }
}

using System.Text.Json;

namespace Hopparr.Server.Storage;

/// <summary>What the admin adjusts in the panel.</summary>
public sealed class SettingsStore(Database database)
{
    public ServerSettings Get()
    {
        using var connection = database.Open();
        return connection
            .Query("SELECT json FROM settings", r => JsonSerializer.Deserialize<ServerSettings>(r.GetString(0))!)
            .SingleOrDefault(ServerSettings.Default);
    }

    public void Save(ServerSettings settings)
    {
        using var connection = database.Open();
        connection.Execute(
            "INSERT INTO settings (id, json) VALUES (1, $json) ON CONFLICT DO UPDATE SET json = excluded.json",
            ("$json", JsonSerializer.Serialize(settings)));
    }

    /// <summary>Only the users that do not follow the global limit.</summary>
    public IReadOnlyList<UserLimit> GetUserLimits()
    {
        using var connection = database.Open();
        return connection.Query(
            "SELECT user_id, mode, movies, days FROM user_limits",
            r => new UserLimit(
                r.GetGuid(0),
                Enum.Parse<UserLimitMode>(r.GetString(1)),
                r.IsDBNull(2) ? null : new RequestLimit(r.GetInt32(2), r.GetInt32(3))));
    }

    public void SaveUserLimit(UserLimit limit)
    {
        using var connection = database.Open();
        if (limit.Mode == UserLimitMode.Global)
            connection.Execute("DELETE FROM user_limits WHERE user_id = $user", ("$user", limit.UserId));
        else
            connection.Execute(
                """
                INSERT INTO user_limits (user_id, mode, movies, days) VALUES ($user, $mode, $movies, $days)
                ON CONFLICT DO UPDATE SET mode = excluded.mode, movies = excluded.movies, days = excluded.days
                """,
                ("$user", limit.UserId), ("$mode", limit.Mode), ("$movies", limit.Limit?.Movies), ("$days", limit.Limit?.Days));
    }

    /// <summary>Like <see cref="GetUserLimits"/>, for series.</summary>
    public IReadOnlyList<UserSeriesLimit> GetUserSeriesLimits()
    {
        using var connection = database.Open();
        return connection.Query(
            "SELECT user_id, mode, seasons, days FROM user_series_limits",
            r => new UserSeriesLimit(
                r.GetGuid(0),
                Enum.Parse<UserLimitMode>(r.GetString(1)),
                r.IsDBNull(2) ? null : new SeasonLimit(r.GetInt32(2), r.GetInt32(3))));
    }

    public void SaveUserSeriesLimit(UserSeriesLimit limit)
    {
        using var connection = database.Open();
        if (limit.Mode == UserLimitMode.Global)
            connection.Execute("DELETE FROM user_series_limits WHERE user_id = $user", ("$user", limit.UserId));
        else
            connection.Execute(
                "INSERT OR REPLACE INTO user_series_limits (user_id, mode, seasons, days) VALUES ($user, $mode, $seasons, $days)",
                ("$user", limit.UserId), ("$mode", limit.Mode), ("$seasons", limit.Limit?.Seasons), ("$days", limit.Limit?.Days));
    }
}

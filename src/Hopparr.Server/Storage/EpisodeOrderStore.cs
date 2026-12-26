using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Hopparr.Server.Storage;

/// <summary>What decides in which order the site has the episodes of a series.</summary>
public sealed class EpisodeOrderStore(Database database)
{
    /// <returns>
    /// The type of the order that an admin chose, null for none, and the seasons that the site has, null when it was never asked.
    /// </returns>
    public (string? Choice, IReadOnlyList<int>? SiteSeasons) Get(int tvdbId)
    {
        using var connection = database.Open();
        return Read(connection, tvdbId);
    }

    /// <param name="choice">Null for none.</param>
    public void SaveChoice(int tvdbId, string? choice) => database.InTransaction(connection => connection.Execute(
        "INSERT INTO episode_orders (tvdb_id, choice) VALUES ($id, $choice) ON CONFLICT DO UPDATE SET choice = excluded.choice",
        ("$id", tvdbId), ("$choice", choice)));

    public void AddSiteSeasons(int tvdbId, IEnumerable<int> seasons) => database.InTransaction(connection =>
    {
        var known = Read(connection, tvdbId).SiteSeasons;
        var all = seasons.Union(known ?? []).Order().ToList();
        return all.Count == known?.Count ? 0 : connection.Execute(
            "INSERT INTO episode_orders (tvdb_id, site_seasons) VALUES ($id, $seasons) ON CONFLICT DO UPDATE SET site_seasons = excluded.site_seasons",
            ("$id", tvdbId), ("$seasons", JsonSerializer.Serialize(all)));
    });

    private static (string? Choice, IReadOnlyList<int>? SiteSeasons) Read(SqliteConnection connection, int tvdbId) => connection
        .Query(
            "SELECT choice, site_seasons FROM episode_orders WHERE tvdb_id = $id",
            r => (r.Text("choice"), r.Text("site_seasons") is null ? null : (IReadOnlyList<int>?)r.Json<int[]>("site_seasons")), ("$id", tvdbId))
        .SingleOrDefault();
}

using System.Text.Json;
using Hopparr.Server.Movies;
using Hopparr.Server.Shows;
using Hopparr.Server.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Hopparr.Tests.Storage;

public sealed class DatabaseTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("hopparr-test-database-");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        folder.Delete(recursive: true);
    }

    [Fact]
    public void Requests_from_the_schema_before_versions_are_kept()
    {
        var file = Path.Combine(folder.FullName, "hopparr.db");
        var movie = new Movie(100, "tt0000100", "Vasrét", "Iron Meadow", "Eredeti cím", "en", 2020, 100, null);
        Guid failed = Guid.NewGuid(), replacing = Guid.NewGuid(), ready = Guid.NewGuid();
        CreateSchema4(file, connection =>
        {
            Insert(connection, failed, 100, "Failed", "AlreadyInLibrary", replaces: null);
            Insert(connection, replacing, 101, "Downloading", null, replaces: "/media/movies/old.mkv");
            Insert(connection, ready, 100, "Ready", null, replaces: null);
        });

        var store = new RequestStore(new Database(file), alertText: null!);

        var request = store.Find(failed)!;
        Assert.Equal((RequestStatus.Failed, FailureReason.ImportFailed, ImportFailure.FileSystem), (request.Status, request.Failure, request.ImportFailure));
        Assert.Equal(("hash", "/downloads/movie", "/media/movies/new.mkv", "reason"), (request.TorrentHash, request.ContentPath, request.VideoPath, request.DenialReason));
        Assert.Equal((false, false, null), (request.IsExtra, request.IsWatchable, request.VideoFile));
        Assert.Equal((movie, "Béla"), (request.Movie, request.Requesters.Single().UserName));
        Assert.True(store.Find(replacing)!.IsExtra);
        Assert.Equal(3, store.GetAll().Count);

        // The new index lets an extra in beside the active request, but no second request.
        var requester = new Requester(Guid.NewGuid(), "Anna");
        var second = new Server.Requests.MovieRequest(Guid.NewGuid(), movie, [requester], DateTimeOffset.UnixEpoch, RequestStatus.Searching, null);
        Assert.Equal(failed, store.CreateOrJoin(second, limit: null).Id);
        Assert.True(store.Assign(second.Download("1", "x", DateTimeOffset.UnixEpoch) with { Requesters = [requester] }, isInLibrary: false) is { IsExtra: false });
        Assert.True(store.Assign(second.Download("2", "y", DateTimeOffset.UnixEpoch), isInLibrary: false) is { IsExtra: true });

        void Insert(SqliteConnection connection, Guid id, int tmdbId, string status, string? importFailure, string? replaces)
        {
            connection.Execute(
                """
                INSERT INTO requests VALUES ($id, 3, $tmdb, $movie, 1000, $status, NULL, 0, 'torrent', 'Torrent', 'hash', '/downloads/movie',
                    2000, NULL, $failure, $importFailure, 'detail', $replaces, '/media/movies/new.mkv', 'reason', NULL)
                """,
                ("$id", id), ("$tmdb", tmdbId), ("$movie", JsonSerializer.Serialize(movie with { TmdbId = tmdbId })), ("$status", status),
                ("$failure", importFailure is null ? null : "ImportFailed"), ("$importFailure", importFailure), ("$replaces", replaces));
            connection.Execute("INSERT INTO requesters VALUES ($id, $user, 'Béla', 1000)", ("$id", id), ("$user", Guid.NewGuid()));
        }
    }

    [Fact]
    public void Seasons_can_be_requested_after_an_update_from_the_schema_without_series()
    {
        var file = Path.Combine(folder.FullName, "hopparr.db");
        var movie = new Movie(100, "tt0000100", "Vasrét", "Iron Meadow", "Eredeti cím", "en", 2020, 100, null);
        var (user, now) = (new Requester(Guid.NewGuid(), "Béla"), DateTimeOffset.UnixEpoch.AddDays(1));
        var kept = new Server.Requests.MovieRequest(Guid.NewGuid(), movie, [user], now, RequestStatus.Searching, null);
        var limit = new UserLimit(user.UserId, UserLimitMode.Custom, new RequestLimit(2, 7));
        new RequestStore(new Database(file), alertText: null!).CreateOrJoin(kept, limit: null);
        new SettingsStore(new Database(file)).SaveUserLimit(limit);
        using (var connection = new SqliteConnection($"Data Source={file}"))
        {
            connection.Open();
            connection.Execute(
                "DROP TABLE season_requesters; DROP TABLE season_requests; DROP TABLE user_series_limits; PRAGMA user_version = 6");
        }

        var database = new Database(file);

        Assert.Equal((movie, now), (new RequestStore(database, alertText: null!).Find(kept.Id)!.Movie, kept.CreatedAt));
        Assert.Equal([limit], new SettingsStore(database).GetUserLimits());
        Assert.Empty(new SettingsStore(database).GetUserSeriesLimits());
        var store = new SeasonStore(database, alertText: null!);
        var series = new Series(42, null, "A sorozat", "The Show", "The Show", "en", null, null);
        var saved = Assert.Single(store.CreateOrJoin([new SeasonRequest(Guid.NewGuid(), series, 1, [user], now, SeasonStatus.Searching)], limit: null));
        var download = new SeasonTorrent("1", "The.Show.S01", IsPack: true, [1, 2])
        {
            Hash = "abc", LanguageTier = 1, IsStarted = true, Files = [new("a.mkv", 1)],
            Links = [new LinkedEpisode([1], "/media/a.mkv", "/downloads/a.mkv", IsComplete: true, IsListed: false)],
        };
        Assert.True(store.TrySave(saved with { Downloads = [download], RejectedTorrents = ["2"], AlertedEpisodes = [3], SearchedAt = now, FullScanAt = now }));
        Assert.False(store.TrySave(saved)); // It has been changed since.

        var read = store.Find(saved.Id)!;
        Assert.Equal((series, now, now, 1), (read.Series, read.SearchedAt, read.FullScanAt, read.Version));
        Assert.Equal(("abc", 1, true, "files of abc"), (read.Downloads[0].Hash, read.Downloads[0].LanguageTier, read.Downloads[0].IsPack, read.Downloads[0].Key));
        Assert.Equal([1], read.Downloads[0].Delivered);
        Assert.Equal([2], read.Downloads[0].Pending);
        Assert.Equal(["2"], read.RejectedTorrents);
        Assert.Equal([3], read.AlertedEpisodes);
    }

    /// <summary>What Hopparr made before downloads could be watched early and movies could have versions.</summary>
    private static void CreateSchema4(string file, Action<SqliteConnection> fill)
    {
        using var connection = new SqliteConnection($"Data Source={file}");
        connection.Open();
        connection.Execute(
            """
            CREATE TABLE requests (
                id TEXT PRIMARY KEY, version INTEGER NOT NULL, tmdb_id INTEGER NOT NULL, movie TEXT NOT NULL, created_at INTEGER NOT NULL,
                status TEXT NOT NULL, next_step_at INTEGER, problems INTEGER NOT NULL, torrent_id TEXT, torrent_name TEXT, torrent_hash TEXT,
                content_path TEXT, library_scan_at INTEGER, full_scan_at INTEGER, failure TEXT, import_failure TEXT, failure_detail TEXT
            ) STRICT;
            CREATE UNIQUE INDEX one_active_request ON requests (tmdb_id) WHERE status NOT IN ('Ready', 'Denied');
            CREATE TABLE requesters (
                request_id TEXT NOT NULL REFERENCES requests (id), user_id TEXT NOT NULL, user_name TEXT NOT NULL, counted_at INTEGER,
                PRIMARY KEY (request_id, user_id)
            ) STRICT;
            ALTER TABLE requests ADD COLUMN replaces TEXT;
            ALTER TABLE requests ADD COLUMN video_path TEXT;
            ALTER TABLE requests ADD COLUMN denial_reason TEXT;
            ALTER TABLE requests ADD COLUMN denied_at INTEGER;
            PRAGMA user_version = 4;
            """);
        fill(connection);
    }
}

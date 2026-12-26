using System.Reflection;
using System.Text.Json;
using Hopparr.Server.Movies;
using Hopparr.Server.Scan;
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

        var store = new MovieStore(new Database(file), alertText: null!);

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
        new MovieStore(new Database(file), alertText: null!).CreateOrJoin(kept, limit: null);
        using (var connection = new SqliteConnection($"Data Source={file}"))
        {
            connection.Open();
            connection.Execute(
                """
                DROP TABLE season_requesters; DROP TABLE season_requests; DROP TABLE user_limits; DROP TABLE alerts;
                CREATE TABLE alerts (id INTEGER PRIMARY KEY, source TEXT NOT NULL UNIQUE, status TEXT NOT NULL, text TEXT NOT NULL) STRICT;
                CREATE TABLE user_limits (user_id TEXT PRIMARY KEY, mode TEXT NOT NULL, movies INTEGER, days INTEGER) STRICT;
                INSERT INTO user_limits VALUES ($user, 'Custom', 2, 7);
                ALTER TABLE requests DROP COLUMN replaces;
                ALTER TABLE reports DROP COLUMN fix;
                DROP TABLE episode_orders;
                PRAGMA user_version = 6;
                """,
                ("$user", user.UserId));
        }

        var database = new Database(file);

        Assert.Equal((movie, now), (new MovieStore(database, alertText: null!).Find(kept.Id)!.Movie, kept.CreatedAt));
        var limits = new SettingsStore(database).GetLimits();
        Assert.Equal([limit], limits.Movies.Users);
        Assert.Empty(limits.Series.Users);
        var store = new SeasonStore(database, alertText: null!);
        var series = new Series(42, null, "A sorozat", "The Show", "The Show", "en", null, null);
        var saved = Assert.Single(store.CreateOrJoin([new SeasonRequest(Guid.NewGuid(), series, 1, [user], now, RequestStatus.Searching, null)], limit: null));
        var download = new SeasonRelease("1", "The.Show.S01", IsPack: true, [1, 2])
        {
            Hash = "abc", LanguageTier = 1, Stage = DownloadStage.Started,
            Links = [new LinkedEpisode([1], "/media/a.mkv", "/downloads/a.mkv", IsComplete: true, IsListed: false)],
        };
        var files = new SeasonFiles("abc", "The.Show.S01", [3], [new("a.mkv", 3)]);
        Assert.True(store.TrySave(saved with { Downloads = [download, files], RejectedTorrents = ["2"], AlertedEpisodes = [3], SearchedAt = now, FullScanAt = now }));
        Assert.False(store.TrySave(saved)); // It has been changed since.

        var read = store.Find(saved.Id)!;
        Assert.Equal((series, now, now, 1), (read.Series, read.SearchedAt, read.FullScanAt, read.Version));
        var release = Assert.IsType<SeasonRelease>(read.Downloads[0]);
        Assert.Equal(("abc", 1, true, "1", DownloadStage.Started), (release.Hash, release.LanguageTier, release.IsPack, release.Key, release.Stage));
        var assigned = Assert.IsType<SeasonFiles>(read.Downloads[1]);
        Assert.Equal(("abc", "files of abc", true, DownloadStage.Queued), (assigned.Hash, assigned.Key, assigned.IsChosen, assigned.Stage));
        Assert.Equal(files.Files, assigned.Files);
        Assert.Equal([1], read.Downloads[0].Delivered);
        Assert.Equal([2], read.Downloads[0].Pending);
        Assert.Equal(["2"], read.RejectedTorrents);
        Assert.Equal([3], read.AlertedEpisodes);
    }

    [Fact]
    public void Limits_are_kept_after_an_update_from_1_0()
    {
        var file = Path.Combine(folder.FullName, "hopparr.db");
        var (custom, blocked) = (Guid.NewGuid(), Guid.NewGuid());
        CreateVersion1(file, connection =>
        {
            connection.Execute("""INSERT INTO settings VALUES (1, '{"GlobalLimit":{"Movies":5,"Days":7},"RetryHours":9,"GlobalSeriesLimit":{"Seasons":2,"Days":30},"DenialDays":null}')""");
            connection.Execute("INSERT INTO user_limits VALUES ($user, 'Custom', 3, 14)", ("$user", custom));
            connection.Execute("INSERT INTO user_series_limits VALUES ($user, 'Blocked', NULL, NULL), ($other, 'Custom', 1, 60)", ("$user", blocked), ("$other", custom));
        });

        var settings = new SettingsStore(new Database(file));

        var limits = settings.GetLimits();
        Assert.Equal((new RequestLimit(5, 7), new RequestLimit(2, 30)), (limits.Movies.Global, limits.Series.Global));
        Assert.Equal([new UserLimit(custom, UserLimitMode.Custom, new RequestLimit(3, 14))], limits.Movies.Users);
        Assert.Equal(
            new[] { new UserLimit(blocked, UserLimitMode.Blocked, null), new UserLimit(custom, UserLimitMode.Custom, new RequestLimit(1, 60)) }.ToHashSet(),
            limits.Series.Users.ToHashSet());
        Assert.Equal((9, null), (settings.Get().RetryHours, settings.Get().DenialDays));
    }

    [Fact]
    public void No_limit_stays_no_limit_after_an_update_from_1_0()
    {
        var file = Path.Combine(folder.FullName, "hopparr.db");
        CreateVersion1(file, connection => connection.Execute("""INSERT INTO settings VALUES (1, '{"GlobalLimit":null,"RetryHours":6}')"""));

        var limits = new SettingsStore(new Database(file)).GetLimits();

        Assert.Equal((null, null), (limits.Movies.Global, limits.Series.Global));
    }

    [Fact]
    public void Waiting_alerts_are_sent_once_after_an_update_from_1_0()
    {
        var file = Path.Combine(folder.FullName, "hopparr.db");
        Guid movie = Guid.NewGuid(), approved = Guid.NewGuid(), report = Guid.NewGuid();
        Guid notFound = Guid.NewGuid(), downloading = Guid.NewGuid(), failed = Guid.NewGuid(), ready = Guid.NewGuid();
        CreateVersion1(file, connection =>
        {
            InsertMovie(movie, 1, "Failed");
            InsertMovie(approved, 2, "Searching");
            InsertSeason(notFound, 1, "NotFound");
            InsertSeason(downloading, 2, "Downloading");
            InsertSeason(failed, 3, "Failed");
            InsertSeason(ready, 4, "Ready");
            connection.Execute("INSERT INTO reports VALUES ($id, '{}', 'Other', NULL, 'user', 'Béla', 1000, 'Open')", ("$id", report));
            connection.Execute("INSERT INTO statuses VALUES ('series library', 'Broken'), ('a/b', 'Refused'), ('TMDB', 'Ok')");
            Wait($"{movie}", "Failed", "movie");
            Wait($"{approved}", "WaitingForApproval", "outdated");
            Wait($"{notFound}/1,2", "NotFound", "missing 1 and 2");
            Wait($"{notFound}/3", "NotFound", "missing 3");
            Wait($"{downloading}/4", "NotFound", "missing while others download");
            Wait($"{failed}/1", "NotFound", "outdated");
            Wait($"{failed}", "Failed", "season");
            Wait($"{ready}/1", "NotFound", "outdated");
            Wait($"{report}", "Open", "report");
            Wait("series library", "Broken", "library");
            Wait("a/b", "Refused", "a name with a slash");
            Wait("TMDB", "Unreachable", "outdated");

            void InsertMovie(Guid id, int tmdbId, string status) => connection.Execute(
                """
                INSERT INTO requests (id, version, tmdb_id, movie, created_at, status, problems) VALUES ($id, 0, $tmdb, '{}', 1000, $status, 0)
                """,
                ("$id", id), ("$tmdb", tmdbId), ("$status", status));
            void InsertSeason(Guid id, int season, string status) => connection.Execute(
                """
                INSERT INTO season_requests (id, version, tvdb_id, season, series, created_at, status, problems, downloads, rejected_torrents, alerted_episodes)
                VALUES ($id, 0, 42, $season, '{}', 1000, $status, 0, '[]', '[]', '[]')
                """,
                ("$id", id), ("$season", season), ("$status", status));
            void Wait(string source, string status, string text) => connection.Execute(
                "INSERT INTO alerts (source, status, text) VALUES ($source, $status, $text)", ("$source", source), ("$status", status), ("$text", text));
        });

        // Opened twice, as after a restart.
        _ = new Database(file);
        var database = new Database(file);
        // The alert about the same episodes is replaced, wherever it came from.
        database.InTransaction(connection =>
        {
            AlertStore.Add(connection, notFound, [RequestStatus.NotFound, RequestStatus.Downloading], "missing 3 again", [3]);
            return 0;
        });

        var alerts = new AlertStore(database);
        List<string> sent = [];
        while (alerts.Next() is { } alert)
        {
            sent.Add(alert.Text);
            alerts.Remove(alert.Id);
        }
        Assert.Equal(
            ["movie", "missing 1 and 2", "missing while others download", "season", "report", "library", "a name with a slash", "missing 3 again"],
            sent);
    }

    [Fact]
    public void Downloads_of_seasons_are_kept_after_an_update_from_1_0()
    {
        var file = Path.Combine(folder.FullName, "hopparr.db");
        var (filled, empty) = (Guid.NewGuid(), Guid.NewGuid());
        const string link = """{"Episodes":[1],"VideoPath":"/media/1.mkv","Target":"/downloads/1.mkv","IsComplete":true,"IsListed":true}""";
        CreateVersion1(file, connection =>
        {
            Insert(connection, empty, 1, "[]");
            // As 1.0 wrote them, with two lists that nothing reads.
            Insert(connection, filled, 2, $$"""
                [{"TorrentId":"queued","Name":"A","IsPack":true,"Episodes":[1,2],"Hash":null,"LanguageTier":1,"IsChosen":false,"Files":null,"IsStarted":false,"IsReplaced":false,"Links":[],"Delivered":[],"Pending":[1,2]},
                {"TorrentId":"again","Name":"B","IsPack":true,"Episodes":[1,2],"Hash":"b","LanguageTier":null,"IsChosen":true,"Files":null,"IsStarted":false,"IsReplaced":false,"Links":[{{link}}],"Delivered":[1],"Pending":[2]},
                {"TorrentId":"started","Name":"C","IsPack":false,"Episodes":[1],"Hash":"c","LanguageTier":0,"IsChosen":false,"Files":null,"IsStarted":true,"IsReplaced":false,"Links":[{{link}}],"Delivered":[1],"Pending":[]},
                {"TorrentId":"replaced","Name":"D","IsPack":false,"Episodes":[],"Hash":"d","LanguageTier":0,"IsChosen":false,"Files":null,"IsStarted":true,"IsReplaced":true,"Links":[],"Delivered":[],"Pending":[]},
                {"TorrentId":"never started","Name":"E","IsPack":false,"Episodes":[],"Hash":null,"LanguageTier":0,"IsChosen":false,"Files":null,"IsStarted":false,"IsReplaced":true,"Links":[],"Delivered":[],"Pending":[]},
                {"TorrentId":null,"Name":"F","IsPack":false,"Episodes":[1],"Hash":"f","LanguageTier":null,"IsChosen":true,"Files":[{"Path":"a.mkv","Episode":1}],"IsStarted":true,"IsReplaced":false,"Links":[{{link}}],"Delivered":[1],"Pending":[]},
                {"TorrentId":null,"Name":"G","IsPack":false,"Episodes":[2],"Hash":"g","LanguageTier":null,"IsChosen":true,"Files":[{"Path":"b.mkv","Episode":2}],"IsStarted":false,"IsReplaced":false,"Links":[],"Delivered":[],"Pending":[2]}]
                """);
        });

        var store = new SeasonStore(new Database(file), alertText: null!);

        Check(store.Find(filled)!);
        Assert.True(store.TrySave(store.Find(filled)!));
        Check(store.Find(filled)!);
        Assert.Empty(store.Find(empty)!.Downloads);

        static void Check(SeasonRequest request)
        {
            Assert.Equal(
                [
                    ("queued", "A", true, null, 1, false, DownloadStage.Queued), ("again", "B", true, "b", null, true, DownloadStage.Queued),
                    ("started", "C", false, "c", 0, false, DownloadStage.Started), ("replaced", "D", false, "d", 0, false, DownloadStage.Replaced),
                    ("never started", "E", false, null, 0, false, DownloadStage.Replaced),
                ],
                request.Downloads.OfType<SeasonRelease>().Select(d => (d.TorrentId, d.Name, d.IsPack, d.Hash, d.LanguageTier, d.IsChosen, d.Stage)));
            Assert.Equal(
                [
                    ("files of f", "F", false, "f", new EpisodeFileChoice("a.mkv", 1), true, DownloadStage.Started),
                    ("files of g", "G", false, "g", new EpisodeFileChoice("b.mkv", 2), true, DownloadStage.Queued),
                ],
                request.Downloads.OfType<SeasonFiles>().Select(d => (d.Key, d.Name, d.IsPack, d.Hash, d.Files.Single(), d.IsChosen, d.Stage)));
            Assert.All(request.Downloads.OfType<SeasonRelease>(), d => Assert.Null(d.Order));
            Assert.Equal(["A", "B", "C", "D", "E", "F", "G"], request.Downloads.Select(d => d.Name));
            Assert.Equal(["1,2", "1,2", "1", "", "", "1", "2"], request.Downloads.Select(d => string.Join(',', d.Episodes)));
            Assert.Equal(["", "1", "1", "", "", "1", ""], request.Downloads.Select(d => string.Join(',', d.Delivered)));
            var linked = request.Downloads[2].Links.Single();
            Assert.Equal(("/media/1.mkv", "/downloads/1.mkv", true, true), (linked.VideoPath, linked.Target, linked.IsComplete, linked.IsListed));
        }

        static void Insert(SqliteConnection connection, Guid id, int season, string downloads)
        {
            var series = JsonSerializer.Serialize(new Series(42, null, "A sorozat", "The Show", "The Show", "en", null, null));
            connection.Execute(
                """
                INSERT INTO season_requests VALUES ($id, 0, 42, $season, $series, 1000, 'Downloading', 2000, NULL, NULL, 0, $downloads, '[]', '[]',
                    NULL, NULL, NULL, NULL, NULL, NULL, NULL)
                """,
                ("$id", id), ("$season", season), ("$series", series), ("$downloads", downloads));
            connection.Execute("INSERT INTO season_requesters VALUES ($id, $user, 'Béla', 1000)", ("$id", id), ("$user", Guid.NewGuid()));
        }
    }

    [Fact]
    public void Reports_of_users_are_kept_after_an_update()
    {
        var file = Path.Combine(folder.FullName, "hopparr.db");
        var (id, user) = (Guid.NewGuid(), Guid.NewGuid());
        CreateVersion1(file, connection => connection.Execute(
            """
            INSERT INTO reports VALUES ($id, '{"ItemId":"00000000-0000-0000-0000-000000000001","Kind":"Movie","Title":"Vasrét","Year":2020,"Season":null,
                "Episode":null,"EpisodeTitle":null,"PosterItemId":"00000000-0000-0000-0000-000000000001","TmdbId":100,"ImdbId":null}',
                'Other', 'Rossz', $user, 'Béla', 1000, 'Open')
            """,
            ("$id", id), ("$user", user)));

        var (report, reporter, finding) = new ReportStore(new Database(file), alertText: null!).GetNewest(closed: 0).Reports.Single();

        Assert.Equal((id, "Vasrét", 100, null, "Rossz", ReportProblem.Other), (report.Id, report.Item.Title, report.Item.TmdbId, report.Item.TvdbId, report.Message, report.Problem));
        Assert.Equal((new Requester(user, "Béla"), null), (reporter, finding));
    }

    [Fact]
    public void Everything_is_kept_after_an_update_from_1_2()
    {
        var file = Path.Combine(folder.FullName, "hopparr.db");
        var (movie, season, report, user) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        Create(file, schema: 11, connection => connection.Execute(
            """
            INSERT INTO requests (id, version, tmdb_id, movie, created_at, status, problems)
                VALUES ($movie, 0, 100, '{"TmdbId":100,"ImdbId":"tt0000100","HungarianTitle":"Vasrét","EnglishTitle":"Iron Meadow","OriginalTitle":"Eredeti cím","OriginalLanguage":"en","Year":2020,"Runtime":100,"PosterUrl":null}', 1000, 'Ready', 0);
            INSERT INTO season_requests VALUES ($season, 0, 42, 1,
                '{"TvdbId":42,"ImdbId":null,"HungarianTitle":"A sorozat","EnglishTitle":"The Show","OriginalTitle":"The Show","OriginalLanguage":"en","Year":null,"PosterUrl":null}',
                1000, 'Airing', 2000, NULL, NULL, 0,
                '[{"Source":"Site","TorrentId":"t","LanguageTier":0,"Name":"The.Show.S01","IsPack":true,"Episodes":[1],"Hash":"h","IsChosen":false,"Stage":"Started","Links":[]}]',
                '[]', '[]', NULL, NULL, NULL, NULL, NULL, NULL, NULL);
            INSERT INTO reports VALUES ($report, '{"ItemId":"00000000-0000-0000-0000-000000000001","Kind":"Movie","Title":"Vasrét","Year":2020,"Season":null,
                "Episode":null,"EpisodeTitle":null,"PosterItemId":"00000000-0000-0000-0000-000000000001","TmdbId":100,"ImdbId":null}',
                'Quality', NULL, NULL, NULL, 1000, 'Open', '{"Numbers":[],"Files":["Iron.Meadow"],"Rejections":["BlockedWord"]}')
            """,
            ("$movie", movie), ("$season", season), ("$report", report), ("$user", user)));

        var database = new Database(file);

        Assert.Null(new MovieStore(database, alertText: null!).Find(movie)!.Replaces);
        var seasons = new SeasonStore(database, alertText: null!);
        var request = seasons.Find(season)!;
        Assert.Equal((RequestStatus.Airing, false), (request.Status, request.IsOneTime));
        // Its files are numbered in the default order.
        Assert.Equal(("t", null, "t"), (Assert.IsType<SeasonRelease>(request.Downloads.Single()).TorrentId, ((SeasonRelease)request.Downloads[0]).Order, request.Downloads[0].Key));
        Assert.True(seasons.TrySave(request with { IsOneTime = true }));
        Assert.True(seasons.Find(season)!.IsOneTime);
        var reports = new ReportStore(database, alertText: null!);
        var found = reports.GetNewest(closed: 0).Reports.Single();
        Assert.Equal((report, null, null, "Iron.Meadow", 0), (found.Report.Id, found.Fix, found.Finding!.Folder, found.Finding.Files.Single(), found.Finding.Blocked.Count));
        reports.SaveFix(report, new ProblemFix(FixStatus.Waiting, new Requester(user, "Béla"), OldVersions.Keep));
        Assert.Equal((FixStatus.Waiting, user), (reports.GetFixes().Single().Report.Fix, reports.GetFixes().Single().Fix.Admin.UserId));
    }

    /// <summary>A database as Hopparr 1.0 made it. Its scripts are never changed, so they are taken from where they are.</summary>
    private static void CreateVersion1(string file, Action<SqliteConnection> fill) => Create(file, schema: 7, fill);

    private static void Create(string file, int schema, Action<SqliteConnection> fill)
    {
        var scripts = (string[])typeof(Database).GetField("Migrations", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        using var connection = new SqliteConnection($"Data Source={file}");
        connection.Open();
        foreach (var script in scripts.Take(schema)) connection.Execute(script);
        connection.Execute($"PRAGMA user_version = {schema}");
        fill(connection);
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
            CREATE TABLE settings (id INTEGER PRIMARY KEY CHECK (id = 1), json TEXT NOT NULL) STRICT;
            CREATE TABLE user_limits (user_id TEXT PRIMARY KEY, mode TEXT NOT NULL, movies INTEGER, days INTEGER) STRICT;
            CREATE TABLE alerts (id INTEGER PRIMARY KEY, source TEXT NOT NULL UNIQUE, status TEXT NOT NULL, text TEXT NOT NULL) STRICT;
            PRAGMA user_version = 4;
            """);
        fill(connection);
    }
}

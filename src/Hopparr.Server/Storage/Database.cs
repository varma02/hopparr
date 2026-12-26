using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Hopparr.Server.Storage;

/// <summary>The SQLite file. Opens a pooled connection per operation; the schema version is PRAGMA user_version.</summary>
public sealed class Database
{
    /// <summary>Each script raises the version by one. Never change one that was released; add another.</summary>
    private static readonly string[] Migrations =
    [
        """
        CREATE TABLE requests (
            id TEXT PRIMARY KEY,
            version INTEGER NOT NULL,
            tmdb_id INTEGER NOT NULL,
            movie TEXT NOT NULL,
            created_at INTEGER NOT NULL,
            status TEXT NOT NULL,
            next_step_at INTEGER,
            problems INTEGER NOT NULL,
            torrent_id TEXT,
            torrent_name TEXT,
            torrent_hash TEXT,
            content_path TEXT,
            library_scan_at INTEGER,
            full_scan_at INTEGER,
            failure TEXT,
            import_failure TEXT,
            failure_detail TEXT
        ) STRICT;
        CREATE UNIQUE INDEX one_active_request ON requests (tmdb_id) WHERE status NOT IN ('Ready', 'Denied');
        CREATE TABLE requesters (
            request_id TEXT NOT NULL REFERENCES requests (id),
            user_id TEXT NOT NULL,
            user_name TEXT NOT NULL,
            counted_at INTEGER, -- When it was taken from this user's limit; null for someone who only joined.
            PRIMARY KEY (request_id, user_id)
        ) STRICT;
        CREATE TABLE settings (id INTEGER PRIMARY KEY CHECK (id = 1), json TEXT NOT NULL) STRICT;
        CREATE TABLE user_limits (user_id TEXT PRIMARY KEY, mode TEXT NOT NULL, movies INTEGER, days INTEGER) STRICT;
        CREATE TABLE statuses (subject TEXT PRIMARY KEY, status TEXT NOT NULL) STRICT;
        CREATE TABLE alerts (
            id INTEGER PRIMARY KEY,
            source TEXT NOT NULL UNIQUE, -- A request's ID or the subject of a status.
            status TEXT NOT NULL,        -- The source's status that the alert is about.
            text TEXT NOT NULL
        ) STRICT;
        CREATE TABLE site_credentials (site_id TEXT PRIMARY KEY, user_name TEXT NOT NULL, password TEXT NOT NULL) STRICT;
        CREATE TABLE discord (id INTEGER PRIMARY KEY CHECK (id = 1), webhook TEXT NOT NULL) STRICT;
        """,
        """
        ALTER TABLE requests ADD COLUMN replaces TEXT;
        ALTER TABLE requests ADD COLUMN video_path TEXT;
        """,
        "ALTER TABLE requests ADD COLUMN denial_reason TEXT",
        """
        ALTER TABLE requests ADD COLUMN denied_at INTEGER;
        UPDATE requests SET denied_at = created_at WHERE status = 'Denied'; -- The nearest time that is known.
        """,
        """
        ALTER TABLE requests ADD COLUMN is_extra INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE requests ADD COLUMN video_file TEXT;
        ALTER TABLE requests ADD COLUMN is_watchable INTEGER NOT NULL DEFAULT 0;
        UPDATE requests SET is_extra = 1 WHERE replaces IS NOT NULL; -- What was to replace a video now comes beside it.
        ALTER TABLE requests DROP COLUMN replaces;
        UPDATE requests SET import_failure = 'FileSystem' WHERE import_failure = 'AlreadyInLibrary';
        DROP INDEX one_active_request;
        CREATE UNIQUE INDEX one_active_request ON requests (tmdb_id) WHERE status NOT IN ('Ready', 'Denied') AND is_extra = 0;
        """,
        """
        CREATE TABLE reports (
            id TEXT PRIMARY KEY,
            item TEXT NOT NULL,
            problem TEXT NOT NULL,
            message TEXT,
            user_id TEXT NOT NULL,
            user_name TEXT NOT NULL,
            created_at INTEGER NOT NULL,
            status TEXT NOT NULL
        ) STRICT
        """,
        """
        CREATE TABLE season_requests (
            id TEXT PRIMARY KEY,
            version INTEGER NOT NULL,
            tvdb_id INTEGER NOT NULL,
            season INTEGER NOT NULL,
            series TEXT NOT NULL,
            created_at INTEGER NOT NULL,
            status TEXT NOT NULL,
            next_step_at INTEGER,
            next_search_at INTEGER,
            searched_at INTEGER,
            problems INTEGER NOT NULL,
            downloads TEXT NOT NULL,         -- JSON, because they are always read and saved together with their request.
            rejected_torrents TEXT NOT NULL, -- JSON
            alerted_episodes TEXT NOT NULL,  -- JSON
            library_scan_at INTEGER,
            full_scan_at INTEGER,
            failure TEXT,
            import_failure TEXT,
            failure_detail TEXT,
            denial_reason TEXT,
            denied_at INTEGER
        ) STRICT;
        CREATE UNIQUE INDEX one_active_season_request ON season_requests (tvdb_id, season) WHERE status NOT IN ('Ready', 'Denied');
        CREATE TABLE season_requesters (
            request_id TEXT NOT NULL REFERENCES season_requests (id),
            user_id TEXT NOT NULL,
            user_name TEXT NOT NULL,
            counted_at INTEGER, -- Like that of the requesters of movies.
            PRIMARY KEY (request_id, user_id)
        ) STRICT;
        CREATE TABLE user_series_limits (user_id TEXT PRIMARY KEY, mode TEXT NOT NULL, seasons INTEGER, days INTEGER) STRICT;
        """,
        // The limits for movies and for series, which counted "Movies" and "Seasons", become the same.
        """
        UPDATE settings SET json = json_set(json, '$.GlobalLimit',
            json_object('Count', json_extract(json, '$.GlobalLimit.Movies'), 'Days', json_extract(json, '$.GlobalLimit.Days')))
            WHERE json_type(json, '$.GlobalLimit') = 'object';
        UPDATE settings SET json = json_set(json, '$.GlobalSeriesLimit',
            json_object('Count', json_extract(json, '$.GlobalSeriesLimit.Seasons'), 'Days', json_extract(json, '$.GlobalSeriesLimit.Days')))
            WHERE json_type(json, '$.GlobalSeriesLimit') = 'object';
        CREATE TABLE limits (
            kind TEXT NOT NULL, -- Movies or Series.
            user_id TEXT NOT NULL,
            mode TEXT NOT NULL,
            count INTEGER,
            days INTEGER,
            PRIMARY KEY (kind, user_id)
        ) STRICT;
        INSERT INTO limits SELECT 'Movies', user_id, mode, movies, days FROM user_limits;
        INSERT INTO limits SELECT 'Series', user_id, mode, seasons, days FROM user_series_limits;
        DROP TABLE user_limits;
        DROP TABLE user_series_limits;
        ALTER TABLE limits RENAME TO user_limits;
        """,
        // The downloads of a season say where their torrent is from, and have one stage instead of two flags.
        """
        UPDATE season_requests SET downloads = (
            SELECT json_group_array(json_patch(
                json_object(
                    'Source', iif(value ->> 'TorrentId' IS NULL, 'Files', 'Site'), -- It has to come first.
                    'Stage', CASE WHEN value ->> 'IsReplaced' THEN 'Replaced' WHEN value ->> 'IsStarted' THEN 'Started' ELSE 'Queued' END),
                json_remove(value, '$.IsStarted', '$.IsReplaced')) ORDER BY key)
            FROM json_each(downloads));
        """,
        // The alert about missing episodes had them after a slash in its source.
        """
        ALTER TABLE alerts RENAME TO old_alerts;
        CREATE TABLE alerts (
            id INTEGER PRIMARY KEY,
            source TEXT NOT NULL,      -- The ID of a request or report, or the subject of a status.
            episodes TEXT NOT NULL,    -- JSON: the missing ones that the alert is about. Empty for all other alerts.
            holds_while TEXT NOT NULL, -- JSON: the statuses of the source in which the alert is still true.
            text TEXT NOT NULL,
            UNIQUE (source, episodes)
        ) STRICT;
        INSERT INTO alerts SELECT
            old_alerts.id,
            coalesce(season_requests.id, source),
            iif(season_requests.id IS NULL, '[]', '[' || substr(source, length(season_requests.id) + 2) || ']'),
            iif(season_requests.id IS NULL, json_array(old_alerts.status), json_array('NotFound', 'Downloading')),
            text
            FROM old_alerts LEFT JOIN season_requests ON source LIKE season_requests.id || '/%';
        DROP TABLE old_alerts;
        """,
        // The scan reports problems, too.
        """
        ALTER TABLE reports RENAME TO old_reports;
        CREATE TABLE reports (
            id TEXT PRIMARY KEY,
            item TEXT NOT NULL,
            problem TEXT NOT NULL,
            message TEXT,
            user_id TEXT, -- Null for what the scan found, like the name.
            user_name TEXT,
            created_at INTEGER NOT NULL,
            status TEXT NOT NULL,
            finding TEXT -- JSON: what exactly the scan found. Null for what a user reported.
        ) STRICT;
        INSERT INTO reports SELECT id, item, problem, message, user_id, user_name, created_at, status, NULL FROM old_reports;
        DROP TABLE old_reports;
        """,
        // An admin can have Hopparr fix what the scan found.
        """
        ALTER TABLE reports ADD COLUMN fix TEXT; -- JSON: how the latest one is going. Null when there was none.
        ALTER TABLE requests ADD COLUMN replaces TEXT; -- JSON: the old versions that go when this one is in the library. Null for none.
        ALTER TABLE season_requests ADD COLUMN is_one_time INTEGER NOT NULL DEFAULT 0;
        """,
        // The site can number the seasons of a series by another order than TVDB's default one.
        """
        CREATE TABLE episode_orders (
            tvdb_id INTEGER PRIMARY KEY,
            choice TEXT,      -- Of an admin; null when Hopparr finds it out.
            site_seasons TEXT -- JSON; null when the site was never asked.
        ) STRICT;
        """,
    ];

    private readonly string connectionString;

    public Database(string file)
    {
        CreatePrivateFile(file);
        connectionString = new SqliteConnectionStringBuilder { DataSource = file }.ToString();
        using (var connection = Open())
            connection.Execute("PRAGMA journal_mode = WAL");

        InTransaction(connection =>
        {
            var version = connection.Query("PRAGMA user_version", r => r.GetInt32(0)).Single();
            if (version > Migrations.Length)
                throw new InvalidOperationException($"{file} was written by a newer Hopparr (schema {version}).");
            foreach (var migration in Migrations.Skip(version))
                connection.Execute(migration);
            return connection.Execute($"PRAGMA user_version = {Migrations.Length}");
        });
    }

    /// <summary>It holds passwords. SQLite gives its extra files the same permissions.</summary>
    private static void CreatePrivateFile(string file)
    {
        if (OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("The database needs Unix permissions.");
        new FileStream(file, new FileStreamOptions
        {
            Mode = FileMode.OpenOrCreate,
            Access = FileAccess.ReadWrite,
            Share = FileShare.ReadWrite,
            UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
        }).Dispose();
    }

    public SqliteConnection Open()
    {
        var connection = new SqliteConnection(connectionString);
        connection.Open();
        return connection;
    }

    /// <summary>Everything in <paramref name="work"/> is saved, or nothing. Transactions run one at a time.</summary>
    public T InTransaction<T>(Func<SqliteConnection, T> work)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        var result = work(connection);
        transaction.Commit();
        return result;
    }
}

public static class SqliteExtensions
{
    /// <returns>The number of rows changed.</returns>
    public static int Execute(this SqliteConnection connection, string sql, params (string Name, object? Value)[] parameters)
    {
        using var command = Command(connection, sql, parameters);
        return command.ExecuteNonQuery();
    }

    public static List<T> Query<T>(
        this SqliteConnection connection, string sql, Func<SqliteDataReader, T> read, params (string Name, object? Value)[] parameters)
    {
        using var command = Command(connection, sql, parameters);
        using var reader = command.ExecuteReader();
        List<T> rows = [];
        while (reader.Read())
            rows.Add(read(reader));
        return rows;
    }

    public static string? Text(this SqliteDataReader row, string column) => row[column] as string;

    public static T? Name<T>(this SqliteDataReader row, string column) where T : struct, Enum =>
        row.Text(column) is { } name ? Enum.Parse<T>(name) : null;

    public static T Json<T>(this SqliteDataReader row, string column) => JsonSerializer.Deserialize<T>(row.Text(column)!)!;

    public static DateTimeOffset? Time(this SqliteDataReader row, string column) =>
        row[column] is long milliseconds ? DateTimeOffset.FromUnixTimeMilliseconds(milliseconds) : null;

    private static SqliteCommand Command(SqliteConnection connection, string sql, (string Name, object? Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value switch
            {
                null => DBNull.Value,
                Guid or Enum => value.ToString(),
                DateTimeOffset time => time.ToUnixTimeMilliseconds(),
                _ => value,
            });
        }
        return command;
    }
}

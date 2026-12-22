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
            user_id TEXT NOT NULL,
            user_name TEXT NOT NULL,
            created_at INTEGER NOT NULL,
            status TEXT NOT NULL,
            next_step_at INTEGER,
            problems INTEGER NOT NULL,
            torrent_id TEXT,
            torrent_name TEXT,
            torrent_hash TEXT,
            content_path TEXT,
            reported_at INTEGER,
            reports INTEGER NOT NULL,
            failure TEXT,
            import_failure TEXT,
            failure_detail TEXT
        ) STRICT;
        CREATE UNIQUE INDEX one_active_request ON requests (tmdb_id) WHERE status NOT IN ('Ready', 'Denied');
        CREATE TABLE settings (id INTEGER PRIMARY KEY CHECK (id = 1), json TEXT NOT NULL) STRICT;
        CREATE TABLE user_limits (user_id TEXT PRIMARY KEY, mode TEXT NOT NULL, movies INTEGER, days INTEGER) STRICT;
        CREATE TABLE sites (id TEXT PRIMARY KEY, status TEXT NOT NULL) STRICT;
        CREATE TABLE alerts (id INTEGER PRIMARY KEY, text TEXT NOT NULL) STRICT;
        """,
    ];

    private readonly string connectionString;

    public Database(string file)
    {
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

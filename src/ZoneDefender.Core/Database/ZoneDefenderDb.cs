using Microsoft.Data.Sqlite;

namespace ZoneDefender.Core.Database;

public static class ZoneDefenderDb
{
    public static string DefaultPath =>
        Path.Combine(@"C:\ProgramData\ZoneDefender", "rules.db");

    public static SqliteConnection Open(string? path = null)
    {
        var dbPath = path ?? DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        var conn = new SqliteConnection($"Data Source={dbPath}");
        conn.Open();
        Initialize(conn);
        using var walCmd = conn.CreateCommand();
        walCmd.CommandText = "PRAGMA journal_mode=WAL; PRAGMA busy_timeout=5000;";
        walCmd.ExecuteNonQuery();
        return conn;
    }

    public static void Initialize(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS Rules (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ProcessPath TEXT NOT NULL COLLATE NOCASE UNIQUE,
                Action TEXT NOT NULL,
                CreatedAt TEXT NOT NULL,
                UpdatedAt TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS UnansweredConnectionAttempts (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ProcessPath TEXT NOT NULL,
                ProcessName TEXT NOT NULL,
                RemoteAddress TEXT NOT NULL,
                RemotePort INTEGER NOT NULL,
                Protocol TEXT NOT NULL,
                Timestamp TEXT NOT NULL
            );
            """;
        cmd.ExecuteNonQuery();
    }
}

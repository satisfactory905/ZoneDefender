using Microsoft.Data.Sqlite;
using ZoneDefender.Core.Models;

namespace ZoneDefender.Core.Database;

public class AttemptRepository(SqliteConnection conn)
{
    private readonly Lock _lock = new();

    public void Add(UnansweredConnectionAttempt attempt)
    {
        lock (_lock)
        {
            if (attempt.Timestamp == DateTime.MinValue)
                attempt.Timestamp = DateTime.UtcNow;

            using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO UnansweredConnectionAttempts (ProcessPath, ProcessName, RemoteAddress, RemotePort, Protocol, Timestamp) VALUES ($path, $name, $addr, $port, $proto, $ts); SELECT last_insert_rowid();";
            cmd.Parameters.AddWithValue("$path", attempt.ProcessPath);
            cmd.Parameters.AddWithValue("$name", attempt.ProcessName);
            cmd.Parameters.AddWithValue("$addr", attempt.RemoteAddress);
            cmd.Parameters.AddWithValue("$port", attempt.RemotePort);
            cmd.Parameters.AddWithValue("$proto", attempt.Protocol.ToString());
            cmd.Parameters.AddWithValue("$ts", attempt.Timestamp.ToString("O"));
            attempt.Id = (int)(long)cmd.ExecuteScalar()!;
        }
    }

    public List<UnansweredConnectionAttempt> GetAll()
    {
        lock (_lock)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT Id, ProcessPath, ProcessName, RemoteAddress, RemotePort, Protocol, Timestamp FROM UnansweredConnectionAttempts ORDER BY Timestamp DESC";
            using var r = cmd.ExecuteReader();
            var list = new List<UnansweredConnectionAttempt>();
            while (r.Read()) list.Add(MapRow(r));
            return list;
        }
    }

    public bool ExistsByProcessPath(string processPath)
    {
        lock (_lock)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT COUNT(1) FROM UnansweredConnectionAttempts WHERE ProcessPath = $path COLLATE NOCASE";
            cmd.Parameters.AddWithValue("$path", processPath);
            return (long)cmd.ExecuteScalar()! > 0;
        }
    }

    public UnansweredConnectionAttempt? FindById(int id)
    {
        lock (_lock)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT Id, ProcessPath, ProcessName, RemoteAddress, RemotePort, Protocol, Timestamp FROM UnansweredConnectionAttempts WHERE Id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            return MapRow(r);
        }
    }

    public bool Delete(int id)
    {
        lock (_lock)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM UnansweredConnectionAttempts WHERE Id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            return cmd.ExecuteNonQuery() > 0;
        }
    }

    private static UnansweredConnectionAttempt MapRow(SqliteDataReader r) => new()
    {
        Id = r.GetInt32(0),
        ProcessPath = r.GetString(1),
        ProcessName = r.GetString(2),
        RemoteAddress = r.GetString(3),
        RemotePort = r.GetInt32(4),
        Protocol = Enum.TryParse<ConnectionProtocol>(r.GetString(5), out var proto) ? proto : ConnectionProtocol.TCP,
        Timestamp = DateTime.Parse(r.GetString(6)).ToUniversalTime()
    };
}

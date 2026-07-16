using Microsoft.Data.Sqlite;
using ZoneDefender.Core.Models;

namespace ZoneDefender.Core.Database;

public class RuleRepository(SqliteConnection conn)
{
    private readonly Lock _lock = new();

    public void Add(Rule rule)
    {
        lock (_lock)
        {
            if (rule.CreatedAt == DateTime.MinValue)
                rule.CreatedAt = DateTime.UtcNow;
            if (rule.UpdatedAt == DateTime.MinValue)
                rule.UpdatedAt = DateTime.UtcNow;

            using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO Rules (ProcessPath, Action, CreatedAt, UpdatedAt) VALUES ($path, $action, $created, $updated); SELECT last_insert_rowid();";
            cmd.Parameters.AddWithValue("$path", rule.ProcessPath);
            cmd.Parameters.AddWithValue("$action", rule.Action.ToString());
            cmd.Parameters.AddWithValue("$created", rule.CreatedAt.ToString("O"));
            cmd.Parameters.AddWithValue("$updated", rule.UpdatedAt.ToString("O"));
            rule.Id = (int)(long)cmd.ExecuteScalar()!;
        }
    }

    public Rule? Find(string processPath)
    {
        lock (_lock)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT Id, ProcessPath, Action, CreatedAt, UpdatedAt FROM Rules WHERE ProcessPath = $path COLLATE NOCASE";
            cmd.Parameters.AddWithValue("$path", processPath);
            using var r = cmd.ExecuteReader();
            return r.Read() ? MapRow(r) : null;
        }
    }

    public Rule? FindById(int id)
    {
        lock (_lock)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT Id, ProcessPath, Action, CreatedAt, UpdatedAt FROM Rules WHERE Id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            using var r = cmd.ExecuteReader();
            return r.Read() ? MapRow(r) : null;
        }
    }

    public List<Rule> GetAll()
    {
        lock (_lock)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT Id, ProcessPath, Action, CreatedAt, UpdatedAt FROM Rules ORDER BY ProcessPath";
            using var r = cmd.ExecuteReader();
            var list = new List<Rule>();
            while (r.Read()) list.Add(MapRow(r));
            return list;
        }
    }

    public void Update(Rule rule)
    {
        lock (_lock)
        {
            var now = DateTime.UtcNow;
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE Rules SET Action = $action, UpdatedAt = $updated WHERE Id = $id";
            cmd.Parameters.AddWithValue("$action", rule.Action.ToString());
            cmd.Parameters.AddWithValue("$updated", now.ToString("O"));
            cmd.Parameters.AddWithValue("$id", rule.Id);
            var affected = cmd.ExecuteNonQuery();
            if (affected == 0)
                throw new InvalidOperationException($"No rule found with Id={rule.Id} to update.");
            rule.UpdatedAt = now;
        }
    }

    public bool Delete(int id)
    {
        lock (_lock)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM Rules WHERE Id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            return cmd.ExecuteNonQuery() > 0;
        }
    }

    private static Rule MapRow(SqliteDataReader r) => new()
    {
        Id = r.GetInt32(0),
        ProcessPath = r.GetString(1),
        Action = Enum.TryParse<RuleAction>(r.GetString(2), out var action) ? action : RuleAction.Block,
        CreatedAt = DateTime.Parse(r.GetString(3)).ToUniversalTime(),
        UpdatedAt = DateTime.Parse(r.GetString(4)).ToUniversalTime()
    };
}

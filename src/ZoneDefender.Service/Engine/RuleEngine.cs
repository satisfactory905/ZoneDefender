using ZoneDefender.Core.Database;
using ZoneDefender.Core.Models;

namespace ZoneDefender.Service.Engine;

public class RuleEngine(RuleRepository repo)
{
    private readonly Dictionary<string, RuleAction> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _lock = new();

    /// <summary>Clears and repopulates the cache from the database.</summary>
    public void Reload()
    {
        lock (_lock)
        {
            _cache.Clear();
            foreach (var rule in repo.GetAll())
                _cache[rule.ProcessPath] = rule.Action;
        }
    }

    /// <summary>Returns the cached action for the process, or null if no rule exists.</summary>
    public RuleAction? Check(string processPath)
    {
        lock (_lock)
            return _cache.TryGetValue(processPath, out var action) ? action : null;
    }

    /// <summary>Adds an in-memory-only rule (not persisted to database).</summary>
    public void AddSessionRule(string processPath, RuleAction action)
    {
        lock (_lock) _cache[processPath] = action;
    }

    /// <summary>Adds or updates a persistent rule in both the cache and database.</summary>
    public void AddPersistentRule(string processPath, RuleAction action)
    {
        lock (_lock)
        {
            var existing = repo.Find(processPath);
            if (existing is not null)
            {
                existing.Action = action;
                repo.Update(existing);
            }
            else
            {
                repo.Add(new Rule { ProcessPath = processPath, Action = action });
            }
            _cache[processPath] = action;
        }
    }

    /// <summary>Changes the action of a saved rule (by ID) in both cache and database.</summary>
    public void UpdateRule(int id, RuleAction action)
    {
        lock (_lock)
        {
            var rule = repo.FindById(id);
            if (rule is null) return;
            rule.Action = action;
            repo.Update(rule);
            _cache[rule.ProcessPath] = action;
        }
    }

    /// <summary>Removes a saved rule (by ID) from both cache and database.</summary>
    public void DeleteRule(int id)
    {
        lock (_lock)
        {
            var rule = repo.FindById(id);
            if (rule is null) return;
            repo.Delete(id);
            _cache.Remove(rule.ProcessPath);
        }
    }
}

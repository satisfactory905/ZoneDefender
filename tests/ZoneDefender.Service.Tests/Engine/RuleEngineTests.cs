using Microsoft.Data.Sqlite;
using ZoneDefender.Core.Database;
using ZoneDefender.Core.Models;
using ZoneDefender.Service.Engine;

namespace ZoneDefender.Service.Tests.Engine;

public class RuleEngineTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly RuleRepository _repo;
    private readonly RuleEngine _engine;

    public RuleEngineTests()
    {
        _conn = new SqliteConnection("Data Source=:memory:");
        _conn.Open();
        ZoneDefenderDb.Initialize(_conn);
        _repo = new RuleRepository(_conn);
        _engine = new RuleEngine(_repo);
    }

    public void Dispose() => _conn.Dispose();

    [Fact]
    public void Check_ReturnsNull_ForUnknownProcess()
    {
        var result = _engine.Check(@"C:\unknown.exe");
        Assert.Null(result);
    }

    [Fact]
    public void Check_ReturnsAllow_WhenRuleExists()
    {
        _repo.Add(new Rule { ProcessPath = @"C:\app.exe", Action = RuleAction.Allow });
        _engine.Reload();
        Assert.Equal(RuleAction.Allow, _engine.Check(@"C:\app.exe"));
    }

    [Fact]
    public void Check_ReturnsBlock_WhenRuleExists()
    {
        _repo.Add(new Rule { ProcessPath = @"C:\app.exe", Action = RuleAction.Block });
        _engine.Reload();
        Assert.Equal(RuleAction.Block, _engine.Check(@"C:\app.exe"));
    }

    [Fact]
    public void Check_IsCaseInsensitive()
    {
        _repo.Add(new Rule { ProcessPath = @"C:\App.exe", Action = RuleAction.Allow });
        _engine.Reload();
        Assert.Equal(RuleAction.Allow, _engine.Check(@"c:\app.exe"));
    }

    [Fact]
    public void AddSessionRule_VisibleImmediately_NotPersisted()
    {
        _engine.AddSessionRule(@"C:\temp.exe", RuleAction.Allow);
        Assert.Equal(RuleAction.Allow, _engine.Check(@"C:\temp.exe"));
        Assert.Null(_repo.Find(@"C:\temp.exe")); // not in DB
    }

    [Fact]
    public void AddPersistentRule_SavedToDb()
    {
        _engine.AddPersistentRule(@"C:\app.exe", RuleAction.Block);
        Assert.Equal(RuleAction.Block, _engine.Check(@"C:\app.exe"));
        Assert.NotNull(_repo.Find(@"C:\app.exe"));
    }

    [Fact]
    public void AddPersistentRule_UpdatesExistingRule()
    {
        _repo.Add(new Rule { ProcessPath = @"C:\app.exe", Action = RuleAction.Allow });
        _engine.Reload();
        _engine.AddPersistentRule(@"C:\app.exe", RuleAction.Block);
        Assert.Equal(RuleAction.Block, _engine.Check(@"C:\app.exe"));
        Assert.Equal(RuleAction.Block, _repo.Find(@"C:\app.exe")!.Action);
    }

    [Fact]
    public void UpdateRule_ChangesActionInCacheAndDb()
    {
        _engine.AddPersistentRule(@"C:\app.exe", RuleAction.Allow);
        var rule = _repo.Find(@"C:\app.exe")!;
        _engine.UpdateRule(rule.Id, RuleAction.Block);
        Assert.Equal(RuleAction.Block, _engine.Check(@"C:\app.exe"));
        Assert.Equal(RuleAction.Block, _repo.Find(@"C:\app.exe")!.Action);
    }

    [Fact]
    public void DeleteRule_RemovesFromCacheAndDb()
    {
        _engine.AddPersistentRule(@"C:\app.exe", RuleAction.Allow);
        var rule = _repo.Find(@"C:\app.exe")!;
        _engine.DeleteRule(rule.Id);
        Assert.Null(_engine.Check(@"C:\app.exe"));
        Assert.Null(_repo.Find(@"C:\app.exe"));
    }

    [Fact]
    public void Reload_ClearsStaleEntries_AfterDbDelete()
    {
        _repo.Add(new Rule { ProcessPath = @"C:\app.exe", Action = RuleAction.Allow });
        _engine.Reload();
        Assert.Equal(RuleAction.Allow, _engine.Check(@"C:\app.exe")); // in cache

        // Delete from DB directly, then reload
        var rule = _repo.Find(@"C:\app.exe")!;
        _repo.Delete(rule.Id);
        _engine.Reload();
        Assert.Null(_engine.Check(@"C:\app.exe")); // should be gone from cache
    }

    [Fact]
    public void UpdateRule_NoOp_WhenIdDoesNotExist()
    {
        // Should not throw and should not affect other rules
        _engine.AddPersistentRule(@"C:\app.exe", RuleAction.Allow);
        _engine.UpdateRule(99999, RuleAction.Block); // non-existent ID
        Assert.Equal(RuleAction.Allow, _engine.Check(@"C:\app.exe")); // unchanged
    }

    [Fact]
    public void DeleteRule_NoOp_WhenIdDoesNotExist()
    {
        _engine.AddPersistentRule(@"C:\app.exe", RuleAction.Allow);
        _engine.DeleteRule(99999); // non-existent ID
        Assert.Equal(RuleAction.Allow, _engine.Check(@"C:\app.exe")); // still present
    }

    [Fact]
    public void Reload_RestoresPersistentRule_AfterSessionOverride()
    {
        // Persistent Allow rule in the DB.
        _engine.AddPersistentRule(@"C:\app.exe", RuleAction.Allow);

        // Session Block overrides it in memory (simulates the pre-fix timeout bug).
        _engine.AddSessionRule(@"C:\app.exe", RuleAction.Block);
        Assert.Equal(RuleAction.Block, _engine.Check(@"C:\app.exe")); // overwritten in-session

        // After service restart (Reload), the persistent DB value wins.
        _engine.Reload();
        Assert.Equal(RuleAction.Allow, _engine.Check(@"C:\app.exe"));
    }

    [Fact]
    public void AddSessionRule_DoesNotPersistToDb()
    {
        _engine.AddSessionRule(@"C:\temp.exe", RuleAction.Block);
        Assert.Equal(RuleAction.Block, _engine.Check(@"C:\temp.exe")); // visible in memory
        Assert.Null(_repo.Find(@"C:\temp.exe")); // not in DB
    }
}

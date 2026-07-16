using Microsoft.Data.Sqlite;
using ZoneDefender.Core.Database;
using ZoneDefender.Core.Models;

namespace ZoneDefender.Core.Tests.Database;

public class RuleRepositoryTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly RuleRepository _repo;

    public RuleRepositoryTests()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();
        ZoneDefenderDb.Initialize(_connection);
        _repo = new RuleRepository(_connection);
    }

    public void Dispose() => _connection.Dispose();

    [Fact]
    public void AddAndFind_ReturnsRule()
    {
        _repo.Add(new Rule { ProcessPath = @"C:\test\app.exe", Action = RuleAction.Allow });
        var found = _repo.Find(@"C:\test\app.exe");
        Assert.NotNull(found);
        Assert.Equal(RuleAction.Allow, found.Action);
    }

    [Fact]
    public void Find_CaseInsensitive()
    {
        _repo.Add(new Rule { ProcessPath = @"C:\test\app.exe", Action = RuleAction.Block });
        var found = _repo.Find(@"c:\test\app.exe");
        Assert.NotNull(found);
    }

    [Fact]
    public void Update_ChangesAction()
    {
        _repo.Add(new Rule { ProcessPath = @"C:\test\app.exe", Action = RuleAction.Allow });
        var rule = _repo.Find(@"C:\test\app.exe")!;
        rule.Action = RuleAction.Block;
        _repo.Update(rule);
        Assert.Equal(RuleAction.Block, _repo.Find(@"C:\test\app.exe")!.Action);
    }

    [Fact]
    public void Delete_RemovesRule()
    {
        _repo.Add(new Rule { ProcessPath = @"C:\test\app.exe", Action = RuleAction.Allow });
        var rule = _repo.Find(@"C:\test\app.exe")!;
        _repo.Delete(rule.Id);
        Assert.Null(_repo.Find(@"C:\test\app.exe"));
    }

    [Fact]
    public void GetAll_ReturnsAllRules()
    {
        _repo.Add(new Rule { ProcessPath = @"C:\a.exe", Action = RuleAction.Allow });
        _repo.Add(new Rule { ProcessPath = @"C:\b.exe", Action = RuleAction.Block });
        Assert.Equal(2, _repo.GetAll().Count);
    }

    [Fact]
    public void Add_SetsId_AfterInsert()
    {
        var rule = new Rule { ProcessPath = @"C:\test\app.exe", Action = RuleAction.Allow };
        _repo.Add(rule);
        Assert.True(rule.Id > 0);
    }

    [Fact]
    public void FindById_ReturnsRule_WhenExists()
    {
        _repo.Add(new Rule { ProcessPath = @"C:\test\app.exe", Action = RuleAction.Allow });
        var all = _repo.GetAll();
        var found = _repo.FindById(all[0].Id);
        Assert.NotNull(found);
        Assert.Equal(@"C:\test\app.exe", found.ProcessPath);
    }

    [Fact]
    public void Add_PersistsTimestamps_Correctly()
    {
        var before = DateTime.UtcNow.AddSeconds(-1);
        _repo.Add(new Rule { ProcessPath = @"C:\test\app.exe", Action = RuleAction.Allow, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
        var found = _repo.Find(@"C:\test\app.exe")!;
        Assert.True(found.CreatedAt > before);
        Assert.True(found.UpdatedAt > before);
    }
}

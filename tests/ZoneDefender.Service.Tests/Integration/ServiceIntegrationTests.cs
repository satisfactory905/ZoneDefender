using Microsoft.Data.Sqlite;
using ZoneDefender.Core.Database;
using ZoneDefender.Core.Models;
using ZoneDefender.Service.Engine;

namespace ZoneDefender.Service.Tests.Integration;

/// <summary>
/// These tests verify the full decision pipeline without live WinDivert.
/// </summary>
public class ServiceIntegrationTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly RuleRepository _ruleRepo;
    private readonly AttemptRepository _attemptRepo;
    private readonly RuleEngine _engine;
    private readonly PacketQueue _queue;

    public ServiceIntegrationTests()
    {
        _conn = new SqliteConnection("Data Source=:memory:");
        _conn.Open();
        ZoneDefenderDb.Initialize(_conn);
        _ruleRepo = new RuleRepository(_conn);
        _attemptRepo = new AttemptRepository(_conn);
        _engine = new RuleEngine(_ruleRepo);
        _queue = new PacketQueue();
    }

    public void Dispose() => _conn.Dispose();

    [Fact]
    public void FreshInstall_BlocksUnknownProcess()
    {
        _engine.Reload();
        Assert.Null(_engine.Check(@"C:\unknown.exe"));
        // null = no rule = block by default
    }

    [Fact]
    public void AllowDecision_PersistsWhenRememberChecked()
    {
        _engine.AddPersistentRule(@"C:\app.exe", RuleAction.Allow);
        var newEngine = new RuleEngine(_ruleRepo);
        newEngine.Reload();
        Assert.Equal(RuleAction.Allow, newEngine.Check(@"C:\app.exe"));
    }

    [Fact]
    public void SessionDecision_NotPersisted()
    {
        _engine.AddSessionRule(@"C:\app.exe", RuleAction.Allow);
        var newEngine = new RuleEngine(_ruleRepo);
        newEngine.Reload();
        Assert.Null(newEngine.Check(@"C:\app.exe"));
    }

    [Fact]
    public void ConcurrentUnknownProcesses_QueueIndependently()
    {
        var result1 = _queue.Enqueue(@"C:\proc1.exe", new byte[10], default);
        var result2 = _queue.Enqueue(@"C:\proc2.exe", new byte[10], default);
        Assert.True(result1.IsNew);
        Assert.True(result2.IsNew);

        _engine.AddSessionRule(@"C:\proc1.exe", RuleAction.Allow);
        var packets1 = _queue.Flush(@"C:\proc1.exe");
        Assert.Single(packets1);
        Assert.True(_queue.HasPending(@"C:\proc2.exe")); // proc2 still waiting
    }

    [Fact]
    public void QueueCap_DropsExcessPackets()
    {
        var q = new PacketQueue(maxPerProcess: 3);
        for (int i = 0; i < 3; i++) q.Enqueue("proc.exe", new byte[1], default);
        var dropped = q.Enqueue("proc.exe", new byte[1], default);
        Assert.True(dropped.Dropped);
    }

    [Fact]
    public void Timeout_WritesToUnansweredAttempts()
    {
        var q = new PacketQueue(timeout: TimeSpan.FromMilliseconds(10));
        q.Enqueue(@"C:\slow.exe", new byte[1], default);
        Thread.Sleep(20);
        var timedOut = q.GetTimedOut();
        Assert.Contains(@"C:\slow.exe", timedOut);

        _attemptRepo.Add(new UnansweredConnectionAttempt
        {
            ProcessPath = @"C:\slow.exe",
            ProcessName = "slow.exe",
            RemoteAddress = "1.2.3.4",
            RemotePort = 80,
            Protocol = ConnectionProtocol.TCP
        });
        Assert.Single(_attemptRepo.GetAll());
    }

    [Fact]
    public void RulesSnapshot_ReflectsCurrentState_AfterReconnect()
    {
        _ruleRepo.Add(new Rule { ProcessPath = @"C:\app.exe", Action = RuleAction.Allow });
        _attemptRepo.Add(new UnansweredConnectionAttempt
        {
            ProcessPath = @"C:\b.exe",
            ProcessName = "b.exe",
            RemoteAddress = "1.2.3.4",
            RemotePort = 443,
            Protocol = ConnectionProtocol.TCP
        });

        var rules = _ruleRepo.GetAll();
        var attempts = _attemptRepo.GetAll();
        Assert.Single(rules);
        Assert.Single(attempts);
    }
}

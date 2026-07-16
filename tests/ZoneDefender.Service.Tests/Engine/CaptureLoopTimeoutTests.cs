using System.Reflection;
using Microsoft.Data.Sqlite;
using Serilog.Core;
using ZoneDefender.Core.Database;
using ZoneDefender.Core.IPC;
using ZoneDefender.Core.Models;
using ZoneDefender.Service.Engine;
using ZoneDefender.Service.Pipe;
using ZoneDefender.Service.Settings;

namespace ZoneDefender.Service.Tests.Engine;

/// <summary>
/// Tests for CaptureLoop.TryApplyTimeout — the per-process timeout logic extracted from
/// TimeoutCheckerAsync. Covers the race condition where HandleDecision removes an attempt
/// from _pendingAttempts just before the timeout fires.
/// WinDivert is never initialized (Initialize() not called); all tests pass empty packet
/// lists so BlockPacket is never reached.
/// </summary>
public class CaptureLoopTimeoutTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly AttemptRepository _attemptRepo;
    private readonly RuleEngine _ruleEngine;
    private readonly CaptureLoop _capture;

    public CaptureLoopTimeoutTests()
    {
        _conn = new SqliteConnection("Data Source=:memory:");
        _conn.Open();
        ZoneDefenderDb.Initialize(_conn);

        var ruleRepo = new RuleRepository(_conn);
        _attemptRepo = new AttemptRepository(_conn);
        _ruleEngine  = new RuleEngine(ruleRepo);
        var queue    = new PacketQueue();
        var pipe     = new PipeServer("timeout-test-pipe-" + Guid.NewGuid(), skipIdentityCheck: true);
        var settings = new SettingsService(new LoggingLevelSwitch(), settingsPath: Path.GetTempFileName());

        _capture = new CaptureLoop(_ruleEngine, queue, _attemptRepo, pipe, "unused.exe", settings);
    }

    public void Dispose() => _conn.Dispose();

    private void InjectPending(int attemptId, ConnectionRequest req)
    {
        var field = typeof(CaptureLoop)
            .GetField("_pendingAttempts", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var dict = (Dictionary<int, ConnectionRequest>)field.GetValue(_capture)!;
        dict[attemptId] = req;
    }

    // --- Race condition: user responded before timeout fired ---

    [Fact]
    public void TryApplyTimeout_ReturnsFalse_WhenAttemptAlreadyResolved()
    {
        // Attempt was never added (or already removed by HandleDecision).
        var result = _capture.TryApplyTimeout(@"C:\test\app.exe", []);
        Assert.False(result);
    }

    [Fact]
    public void TryApplyTimeout_DoesNotAddSessionBlock_WhenAttemptAlreadyResolved()
    {
        // User said Allow — HandleDecision added a persistent Allow rule and removed the attempt.
        _ruleEngine.AddPersistentRule(@"C:\test\app.exe", RuleAction.Allow);

        _capture.TryApplyTimeout(@"C:\test\app.exe", []);

        // The Allow rule must survive — session Block must NOT overwrite it.
        Assert.Equal(RuleAction.Allow, _ruleEngine.Check(@"C:\test\app.exe"));
    }

    [Fact]
    public void TryApplyTimeout_DoesNotWriteToDb_WhenAttemptAlreadyResolved()
    {
        _capture.TryApplyTimeout(@"C:\test\app.exe", []);
        Assert.Empty(_attemptRepo.GetAll());
    }

    // --- Normal timeout path: attempt still pending ---

    [Fact]
    public void TryApplyTimeout_ReturnsTrue_WhenAttemptStillPending()
    {
        InjectPending(1, MakeRequest(1, @"C:\test\app.exe"));
        Assert.True(_capture.TryApplyTimeout(@"C:\test\app.exe", []));
    }

    [Fact]
    public void TryApplyTimeout_AddsSessionBlock_WhenAttemptStillPending()
    {
        InjectPending(1, MakeRequest(1, @"C:\test\app.exe"));
        _capture.TryApplyTimeout(@"C:\test\app.exe", []);
        Assert.Equal(RuleAction.Block, _ruleEngine.Check(@"C:\test\app.exe"));
    }

    [Fact]
    public void TryApplyTimeout_WritesToDb_WhenAttemptStillPending()
    {
        InjectPending(1, MakeRequest(1, @"C:\test\app.exe",
            remoteAddress: "1.2.3.4", remotePort: 443));

        _capture.TryApplyTimeout(@"C:\test\app.exe", []);

        var saved = Assert.Single(_attemptRepo.GetAll());
        Assert.Equal(@"C:\test\app.exe", saved.ProcessPath);
        Assert.Equal("app.exe", saved.ProcessName);
        Assert.Equal("1.2.3.4", saved.RemoteAddress);
        Assert.Equal(443, saved.RemotePort);
        Assert.Equal(ConnectionProtocol.TCP, saved.Protocol);
    }

    [Fact]
    public void TryApplyTimeout_RemovesAttemptFromPending()
    {
        InjectPending(1, MakeRequest(1, @"C:\test\app.exe"));
        _capture.TryApplyTimeout(@"C:\test\app.exe", []);

        // A second call should find nothing — attempt was consumed.
        Assert.False(_capture.TryApplyTimeout(@"C:\test\app.exe", []));
    }

    [Fact]
    public void TryApplyTimeout_IsCaseInsensitive_ForProcessPath()
    {
        InjectPending(1, MakeRequest(1, @"C:\Test\App.exe"));

        // Call with different casing — should still find and remove the attempt.
        var result = _capture.TryApplyTimeout(@"c:\test\app.exe", []);
        Assert.True(result);
    }

    private static ConnectionRequest MakeRequest(
        int id,
        string processPath,
        string remoteAddress = "1.2.3.4",
        int remotePort = 80,
        ConnectionProtocol protocol = ConnectionProtocol.TCP) => new()
    {
        AttemptId     = id,
        ProcessPath   = processPath,
        ProcessName   = Path.GetFileName(processPath),
        RemoteAddress = remoteAddress,
        RemotePort    = remotePort,
        Protocol      = protocol
    };
}

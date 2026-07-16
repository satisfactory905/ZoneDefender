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
/// Tests for CaptureLoop.DismissAttempt.
/// WinDivert is never initialized (Initialize() not called), so only the non-WinDivert
/// code paths are exercised. BlockPacket is unreachable when the packet queue is empty.
/// </summary>
public class CaptureLoopDismissTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly AttemptRepository _attemptRepo;
    private readonly CaptureLoop _capture;

    public CaptureLoopDismissTests()
    {
        _conn = new SqliteConnection("Data Source=:memory:");
        _conn.Open();
        ZoneDefenderDb.Initialize(_conn);

        var ruleRepo   = new RuleRepository(_conn);
        _attemptRepo   = new AttemptRepository(_conn);
        var ruleEngine = new RuleEngine(ruleRepo);
        var queue      = new PacketQueue();
        var pipe       = new PipeServer("dismiss-test-pipe-" + Guid.NewGuid(), skipIdentityCheck: true);
        var settings   = new SettingsService(new LoggingLevelSwitch(), settingsPath: Path.GetTempFileName());

        _capture = new CaptureLoop(ruleEngine, queue, _attemptRepo, pipe, "unused.exe", settings);
    }

    public void Dispose() => _conn.Dispose();

    // Helper to inject a pending attempt directly into the private dictionary.
    private void InjectPending(int attemptId, ConnectionRequest req)
    {
        var field = typeof(CaptureLoop)
            .GetField("_pendingAttempts", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var dict = (Dictionary<int, ConnectionRequest>)field.GetValue(_capture)!;
        dict[attemptId] = req;
    }

    [Fact]
    public void DismissAttempt_ReturnsFalse_WhenAttemptIdNotFound()
    {
        var result = _capture.DismissAttempt(999);
        Assert.False(result);
    }

    [Fact]
    public void DismissAttempt_ReturnsFalse_DoesNotWriteToDb_WhenNotFound()
    {
        _capture.DismissAttempt(999);
        Assert.Empty(_attemptRepo.GetAll());
    }

    [Fact]
    public void DismissAttempt_ReturnsTrue_AndWritesToDb_WhenFound()
    {
        InjectPending(42, new ConnectionRequest
        {
            AttemptId     = 42,
            ProcessPath   = @"C:\test\foo.exe",
            ProcessName   = "foo.exe",
            RemoteAddress = "1.2.3.4",
            RemotePort    = 443,
            Protocol      = ConnectionProtocol.TCP
        });

        var result = _capture.DismissAttempt(42);

        Assert.True(result);
        var saved = Assert.Single(_attemptRepo.GetAll());
        Assert.Equal(@"C:\test\foo.exe", saved.ProcessPath);
        Assert.Equal("foo.exe", saved.ProcessName);
        Assert.Equal("1.2.3.4", saved.RemoteAddress);
        Assert.Equal(443, saved.RemotePort);
    }

    [Fact]
    public void DismissAttempt_RemovesFromPending_WhenFound()
    {
        InjectPending(7, new ConnectionRequest
        {
            AttemptId   = 7,
            ProcessPath = @"C:\test\bar.exe",
            ProcessName = "bar.exe"
        });

        _capture.DismissAttempt(7);

        // Calling again should return false — removed from pending
        var second = _capture.DismissAttempt(7);
        Assert.False(second);
    }
}

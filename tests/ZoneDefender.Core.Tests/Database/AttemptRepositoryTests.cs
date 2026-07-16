using Microsoft.Data.Sqlite;
using ZoneDefender.Core.Database;
using ZoneDefender.Core.Models;

namespace ZoneDefender.Core.Tests.Database;

public class AttemptRepositoryTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly AttemptRepository _repo;

    public AttemptRepositoryTests()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();
        ZoneDefenderDb.Initialize(_connection);
        _repo = new AttemptRepository(_connection);
    }

    public void Dispose() => _connection.Dispose();

    [Fact]
    public void AddAndGetAll_ReturnsAttempt()
    {
        _repo.Add(new UnansweredConnectionAttempt
        {
            ProcessPath = @"C:\test\app.exe",
            ProcessName = "app.exe",
            RemoteAddress = "1.2.3.4",
            RemotePort = 443,
            Protocol = ConnectionProtocol.TCP,
            Timestamp = DateTime.UtcNow
        });
        Assert.Single(_repo.GetAll());
    }

    [Fact]
    public void Delete_RemovesAttempt()
    {
        _repo.Add(new UnansweredConnectionAttempt { ProcessPath = @"C:\a.exe", ProcessName = "a.exe", RemoteAddress = "1.2.3.4", RemotePort = 80, Protocol = ConnectionProtocol.TCP, Timestamp = DateTime.UtcNow });
        var attempt = _repo.GetAll().First();
        _repo.Delete(attempt.Id);
        Assert.Empty(_repo.GetAll());
    }

    [Fact]
    public void Add_SetsId_AfterInsert()
    {
        var attempt = new UnansweredConnectionAttempt { ProcessPath = @"C:\a.exe", ProcessName = "a.exe", RemoteAddress = "1.2.3.4", RemotePort = 80, Protocol = ConnectionProtocol.UDP, Timestamp = DateTime.UtcNow };
        _repo.Add(attempt);
        Assert.True(attempt.Id > 0);
    }

    [Fact]
    public void GetAll_PreservesProtocol()
    {
        _repo.Add(new UnansweredConnectionAttempt { ProcessPath = @"C:\a.exe", ProcessName = "a.exe", RemoteAddress = "1.2.3.4", RemotePort = 53, Protocol = ConnectionProtocol.UDP, Timestamp = DateTime.UtcNow });
        var attempt = _repo.GetAll().First();
        Assert.Equal(ConnectionProtocol.UDP, attempt.Protocol);
    }

    [Fact]
    public void GetAll_PreservesTimestamp()
    {
        var ts = new DateTime(2026, 1, 15, 10, 30, 0, DateTimeKind.Utc);
        _repo.Add(new UnansweredConnectionAttempt { ProcessPath = @"C:\a.exe", ProcessName = "a.exe", RemoteAddress = "1.2.3.4", RemotePort = 80, Protocol = ConnectionProtocol.TCP, Timestamp = ts });
        var attempt = _repo.GetAll().First();
        Assert.Equal(ts, attempt.Timestamp);
    }
}

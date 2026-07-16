using ZoneDefender.Core.WinDivert;
using ZoneDefender.Service.Engine;

namespace ZoneDefender.Service.Tests.Engine;

public class PacketQueueTests
{
    [Fact]
    public void Enqueue_ReturnsTrueFirstTime()
    {
        var q = new PacketQueue();
        var result = q.Enqueue("proc.exe", new byte[10], default);
        Assert.True(result.IsNew);
        Assert.False(result.Dropped);
    }

    [Fact]
    public void Enqueue_ReturnsFalse_SecondPacketSameProcess()
    {
        var q = new PacketQueue();
        q.Enqueue("proc.exe", new byte[10], default);
        var result = q.Enqueue("proc.exe", new byte[10], default);
        Assert.False(result.IsNew);
        Assert.False(result.Dropped);
    }

    [Fact]
    public void Enqueue_DropsPacket_WhenCapExceeded()
    {
        var q = new PacketQueue(maxPerProcess: 3);
        for (int i = 0; i < 3; i++) q.Enqueue("proc.exe", new byte[1], default);
        var result = q.Enqueue("proc.exe", new byte[1], default);
        Assert.True(result.Dropped);
        Assert.False(result.IsNew);
    }

    [Fact]
    public void Flush_ReturnsAllPackets_AndRemovesEntry()
    {
        var q = new PacketQueue();
        q.Enqueue("proc.exe", new byte[1], default);
        q.Enqueue("proc.exe", new byte[2], default);
        var packets = q.Flush("proc.exe");
        Assert.Equal(2, packets.Count);
        Assert.False(q.HasPending("proc.exe"));
    }

    [Fact]
    public void Flush_ReturnsEmpty_ForUnknownProcess()
    {
        var q = new PacketQueue();
        var packets = q.Flush("unknown.exe");
        Assert.Empty(packets);
    }

    [Fact]
    public void HasPending_ReturnsFalse_ForUnknownProcess()
    {
        var q = new PacketQueue();
        Assert.False(q.HasPending("nobody.exe"));
    }

    [Fact]
    public void GetTimedOut_ReturnsProcesses_AfterTimeout()
    {
        var q = new PacketQueue(timeout: TimeSpan.FromMilliseconds(50));
        q.Enqueue("proc.exe", new byte[1], default);
        Thread.Sleep(60);
        var timedOut = q.GetTimedOut();
        Assert.Contains("proc.exe", timedOut);
    }

    [Fact]
    public void GetTimedOut_DoesNotReturn_ProcessWithinTimeout()
    {
        var q = new PacketQueue(timeout: TimeSpan.FromSeconds(60));
        q.Enqueue("proc.exe", new byte[1], default);
        var timedOut = q.GetTimedOut();
        Assert.Empty(timedOut);
    }

    [Fact]
    public void TwoProcesses_QueueIndependently()
    {
        var q = new PacketQueue();
        var r1 = q.Enqueue("proc1.exe", new byte[1], default);
        var r2 = q.Enqueue("proc2.exe", new byte[1], default);
        Assert.True(r1.IsNew);
        Assert.True(r2.IsNew);
        var p1 = q.Flush("proc1.exe");
        Assert.Single(p1);
        Assert.True(q.HasPending("proc2.exe")); // proc2 still queued
    }

    [Fact]
    public void Enqueue_IsCaseInsensitive()
    {
        var q = new PacketQueue();
        q.Enqueue(@"C:\Windows\proc.exe", new byte[1], default);
        // Flush with different casing — should find the same queue entry
        var packets = q.Flush(@"c:\windows\proc.exe");
        Assert.Single(packets);
    }

    [Fact]
    public void GetTimedOut_DoesNotRemoveEntries()
    {
        var q = new PacketQueue(timeout: TimeSpan.FromMilliseconds(10));
        q.Enqueue("proc.exe", new byte[1], default);
        Thread.Sleep(20);
        var timedOut = q.GetTimedOut();
        Assert.Contains("proc.exe", timedOut);
        // Entry should still be there — caller is responsible for Flush
        Assert.True(q.HasPending("proc.exe"));
    }

    // --- FlushTimedOut ---

    [Fact]
    public void FlushTimedOut_ReturnsTimedOutEntries_AndRemovesThem()
    {
        var q = new PacketQueue(timeout: TimeSpan.FromMilliseconds(10));
        q.Enqueue("proc.exe", new byte[1], default);
        Thread.Sleep(20);

        var results = q.FlushTimedOut();

        Assert.Single(results);
        Assert.Equal("proc.exe", results[0].ProcessPath);
        Assert.Single(results[0].Packets);
        Assert.False(q.HasPending("proc.exe")); // removed atomically
    }

    [Fact]
    public void FlushTimedOut_DoesNotReturn_WithinTimeout()
    {
        var q = new PacketQueue(timeout: TimeSpan.FromSeconds(60));
        q.Enqueue("proc.exe", new byte[1], default);

        var results = q.FlushTimedOut();

        Assert.Empty(results);
        Assert.True(q.HasPending("proc.exe")); // still present
    }

    [Fact]
    public void FlushTimedOut_IsAtomicWithFlush_SubsequentFlushReturnsEmpty()
    {
        // Simulates the race: FlushTimedOut wins first, then HandleDecision calls Flush.
        var q = new PacketQueue(timeout: TimeSpan.FromMilliseconds(10));
        q.Enqueue("proc.exe", new byte[3], default);
        Thread.Sleep(20);

        var timedOut = q.FlushTimedOut(); // atomically removes
        var afterDecision = q.Flush("proc.exe"); // HandleDecision arrives late

        Assert.Single(timedOut);        // timeout got the packets
        Assert.Empty(afterDecision);    // nothing left for the decision handler
    }

    [Fact]
    public void FlushTimedOut_OnlyReturnsTimedOut_WhenMixed()
    {
        var q = new PacketQueue(timeout: TimeSpan.FromMilliseconds(10));
        q.Enqueue("old.exe", new byte[1], default);
        Thread.Sleep(20);
        q.Enqueue("new.exe", new byte[1], default); // added after timeout threshold

        var results = q.FlushTimedOut();

        Assert.Single(results);
        Assert.Equal("old.exe", results[0].ProcessPath);
        Assert.True(q.HasPending("new.exe")); // not yet timed out
    }
}

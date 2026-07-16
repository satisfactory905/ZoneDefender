using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using ZoneDefender.Core.IPC;
using ZoneDefender.Service.Pipe;

namespace ZoneDefender.Service.Tests.Pipe;

public class PipeServerTests
{
    [Fact(Timeout = 5000)]
    public async Task Server_ReceivesMessage_FromClient()
    {
        PipeMessage? received = null;
        var pipeName = "ZoneDefender-Test-" + Guid.NewGuid().ToString("N")[..8];
        var server = new PipeServer(pipeName, skipIdentityCheck: true);
        server.OnMessageReceived += msg => received = msg;

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        var serverTask = Task.Run(() => server.StartAsync(cts.Token), cts.Token);

        using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        while (!client.IsConnected)
        {
            try { await client.ConnectAsync(100, cts.Token); } catch { await Task.Delay(50, cts.Token); }
        }

        var msg = new GetRulesRequest();
        var json = JsonSerializer.Serialize<PipeMessage>(msg, PipeMessage.JsonOptions);
        var bytes = Encoding.UTF8.GetBytes(json + "\n");
        await client.WriteAsync(bytes, cts.Token);
        await client.FlushAsync(cts.Token);

        await Task.Delay(200);
        Assert.IsType<GetRulesRequest>(received);

        server.Stop();
        await serverTask;
    }

    [Fact(Timeout = 5000)]
    public async Task Server_RaisesOnClientConnected_WhenClientConnects()
    {
        bool connected = false;
        var pipeName = "ZoneDefender-Test-" + Guid.NewGuid().ToString("N")[..8];
        var server = new PipeServer(pipeName, skipIdentityCheck: true);
        server.OnClientConnected += () => connected = true;

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        _ = Task.Run(() => server.StartAsync(cts.Token), cts.Token);

        using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        while (!client.IsConnected)
        {
            try { await client.ConnectAsync(100, cts.Token); } catch { await Task.Delay(50, cts.Token); }
        }

        await Task.Delay(200);
        Assert.True(connected);

        server.Stop();
    }

    [Fact(Timeout = 5000)]
    public async Task Server_CanSend_MessageToClient()
    {
        string? receivedJson = null;
        var pipeName = "ZoneDefender-Test-" + Guid.NewGuid().ToString("N")[..8];
        var server = new PipeServer(pipeName, skipIdentityCheck: true);
        var connectedTcs = new TaskCompletionSource<bool>();
        server.OnClientConnected += () => connectedTcs.TrySetResult(true);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        _ = Task.Run(() => server.StartAsync(cts.Token), cts.Token);

        using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);

        // Poll until server is ready
        while (!client.IsConnected)
        {
            try { await client.ConnectAsync(100, cts.Token); } catch { await Task.Delay(50, cts.Token); }
        }

        await connectedTcs.Task;

        // Server sends a message to the client
        server.Send(new StatusUpdate { State = ServiceState.Active });

        // Read one line from the client side
        using var reader = new StreamReader(client, System.Text.Encoding.UTF8, leaveOpen: true);
        receivedJson = await reader.ReadLineAsync(cts.Token);

        Assert.NotNull(receivedJson);
        Assert.Contains("active", receivedJson, StringComparison.OrdinalIgnoreCase);

        server.Stop();
    }

    [Fact(Timeout = 10000)]
    public async Task Server_RaisesOnClientDisconnected_WhenClientDisconnects()
    {
        bool disconnected = false;
        var pipeName = "ZoneDefender-Test-" + Guid.NewGuid().ToString("N")[..8];
        var server = new PipeServer(pipeName, skipIdentityCheck: true);
        var connectedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var disconnectedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        server.OnClientConnected += () => connectedTcs.TrySetResult(true);
        server.OnClientDisconnected += () => { disconnected = true; disconnectedTcs.TrySetResult(true); };

        // serverCts drives the server loop; testCts is the overall test guard
        using var serverCts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var testCts = new CancellationTokenSource(TimeSpan.FromSeconds(9));
        _ = Task.Run(() => server.StartAsync(serverCts.Token), serverCts.Token);

        var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        while (!client.IsConnected)
        {
            try { await client.ConnectAsync(200, testCts.Token); } catch { await Task.Delay(50, testCts.Token); }
        }
        await connectedTcs.Task.WaitAsync(testCts.Token);

        // Disconnect the client — closing the pipe causes server ReadLineAsync to receive EOF/IOException,
        // then cancel the server CTS so ReadLineAsync is guaranteed to unblock and trigger the finally block.
        client.Dispose();
        serverCts.Cancel();

        await disconnectedTcs.Task.WaitAsync(testCts.Token);
        Assert.True(disconnected);
    }

    [Fact(Timeout = 6000)]
    public async Task Server_RejectsClient_WhenIdentityCheckEnabled_AndClientIsNotTheUi()
    {
        // Identity check ENABLED (skipIdentityCheck defaults to false). This test process is not
        // ZoneDefender.UI.exe at the expected install path, so VerifyClientIdentity must reject it
        // and the server must not accept the connection (OnClientConnected must never fire).
        var pipeName = "ZoneDefender-Test-" + Guid.NewGuid().ToString("N")[..8];
        var server = new PipeServer(pipeName); // identity check enabled
        var connectedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        server.OnClientConnected += () => connectedTcs.TrySetResult(true);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var serverTask = Task.Run(() => server.StartAsync(cts.Token), cts.Token);

        using (var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous))
        {
            // A successful OS-level connect proves the server's WaitForConnectionAsync returned and the
            // identity check ran; a denied connect is an even stronger rejection. Either is acceptable.
            try { await client.ConnectAsync(2500, cts.Token); } catch { /* denied/cancelled = rejected */ }

            // OnClientConnected fires only after a PASSING identity check. It must not fire for a non-UI client.
            var accepted = await Task.WhenAny(connectedTcs.Task, Task.Delay(1000)) == connectedTcs.Task;
            Assert.False(accepted, "server accepted a client that is not the UI binary — pipe identity check regressed");
        }

        server.Stop();
        try { await serverTask; } catch (OperationCanceledException) { }
    }
}

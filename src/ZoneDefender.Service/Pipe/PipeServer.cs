using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using ZoneDefender.Core.IPC;
using ZoneDefender.Core.WinDivert;
using Serilog;

namespace ZoneDefender.Service.Pipe;

public class PipeServer(string pipeName = "ZoneDefender", bool skipIdentityCheck = false)
{
    public string PipeName { get; } = pipeName;

    public event Action<PipeMessage>? OnMessageReceived;
    public event Action? OnClientConnected;
    public event Action? OnClientDisconnected;

    private readonly bool _skipIdentityCheck = skipIdentityCheck;

    private CancellationTokenSource? _cts;
    private StreamWriter? _writer;
    private readonly Lock _writeLock = new();
    private int _running; // 0 = not running, 1 = running (Interlocked)

    public async Task StartAsync(CancellationToken token)
    {
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
            throw new InvalidOperationException("PipeServer is already running.");
        try
        {
            _cts = CancellationTokenSource.CreateLinkedTokenSource(token);
            while (!_cts.Token.IsCancellationRequested)
            {
                try { await AcceptClientAsync(_cts.Token); }
                catch (OperationCanceledException) { break; }
                catch (Exception ex) { Log.Error(ex, "Pipe server loop error"); }
            }
        }
        finally
        {
            Interlocked.Exchange(ref _running, 0);
        }
    }

    public void Stop() => _cts?.Cancel();

    public void Send(PipeMessage message)
    {
        lock (_writeLock)
        {
            if (_writer is null) return;
            try
            {
                var json = JsonSerializer.Serialize<PipeMessage>(message, PipeMessage.JsonOptions);
                _writer.WriteLine(json);
                _writer.Flush();
                Log.Debug("Pipe → UI: {Type}", message.GetType().Name);
            }
            catch (Exception ex) { Log.Warning(ex, "Pipe send failed"); }
        }
    }

    private async Task AcceptClientAsync(CancellationToken token)
    {
        var pipe = CreatePipe();
        Log.Information("Pipe server waiting for connection on {Name}", PipeName);
        await pipe.WaitForConnectionAsync(token);

        if (!_skipIdentityCheck && !VerifyClientIdentity(pipe))
        {
            Log.Warning("Pipe client rejected — identity not verified");
            pipe.Disconnect();
            pipe.Dispose();
            return;
        }

        Log.Information("Pipe client connected");
        var writer = new StreamWriter(pipe, Encoding.UTF8, leaveOpen: true) { AutoFlush = false };
        lock (_writeLock) _writer = writer;
        OnClientConnected?.Invoke();

        // Register a callback to close the pipe handle when the token fires.
        // Closing the handle via SafePipeHandle forces the pending async read to
        // complete immediately, unblocking ReadLineAsync on Windows named pipes
        // where CancelIoEx via the CancellationToken alone may not be sufficient.
        using var reg = token.Register(() => { try { pipe.SafePipeHandle.Dispose(); } catch { /* ignore */ } });
        try
        {
            var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
            while (!token.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(token);
                if (line is null) break;
                try
                {
                    var msg = JsonSerializer.Deserialize<PipeMessage>(line, PipeMessage.JsonOptions);
                    if (msg is not null)
                    {
                        Log.Debug("Pipe ← UI: {Type}", msg.GetType().Name);
                        OnMessageReceived?.Invoke(msg);
                    }
                }
                catch (JsonException ex) { Log.Warning(ex, "Failed to parse pipe message"); }
            }
        }
        catch (OperationCanceledException) { /* token cancelled — normal shutdown */ }
        catch (IOException) { /* pipe broken — client disconnected */ }
        catch (ObjectDisposedException) { /* pipe handle closed — normal shutdown */ }
        finally
        {
            lock (_writeLock) _writer = null;
            try { writer.Dispose(); } catch { /* ignore disposal errors */ }
            try { pipe.Dispose(); } catch { /* ignore disposal errors */ }
            OnClientDisconnected?.Invoke();
            Log.Information("Pipe client disconnected");
        }
    }

    private NamedPipeServerStream CreatePipe()
    {
        // Get the logged-in user's SID via the active console session.
        // WindowsIdentity.GetCurrent() returns SYSTEM when running as a service,
        // which would block the UI (running as the normal user) from connecting.
        var security = new PipeSecurity();
        // Prefer the exact console-user SID (narrowest, just the logged-in user). If no console user is
        // resolvable yet (for example pre-login at boot), fall back to INTERACTIVE (S-1-5-4), accounts
        // logged on interactively, rather than AuthenticatedUsers (which also covers service, network,
        // and scheduled-task logons).
        var userSid = GetConsoleUserSid()
            ?? new SecurityIdentifier(WellKnownSidType.InteractiveSid, null);
        security.AddAccessRule(new PipeAccessRule(userSid, PipeAccessRights.FullControl, AccessControlType.Allow));

        return NamedPipeServerStreamAcl.Create(
            PipeName,
            PipeDirection.InOut,
            maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            inBufferSize: 65536,
            outBufferSize: 65536,
            security);
    }

    private static SecurityIdentifier? GetConsoleUserSid()
    {
        uint sessionId = WTSGetActiveConsoleSessionId();
        if (sessionId == 0xFFFFFFFF) return null;
        if (!WTSQueryUserToken(sessionId, out var token)) return null;
        try
        {
            using var identity = new WindowsIdentity(token);
            return identity.User;
        }
        catch { return null; }
        finally { CloseHandle(token); }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern uint WTSGetActiveConsoleSessionId();

    [System.Runtime.InteropServices.DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSQueryUserToken(uint sessionId, out IntPtr token);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    /// <summary>
    /// Verifies that the connecting process is the ZoneDefender UI executable in the expected install
    /// directory (the sibling "ui" folder relative to the service). Returns false, and the caller drops
    /// the connection, if the client cannot be positively identified.
    /// </summary>
    private static bool VerifyClientIdentity(NamedPipeServerStream pipe)
    {
        try
        {
            if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out int pid))
            {
                Log.Debug("Pipe identity: GetNamedPipeClientProcessId failed (err={Error}) — rejecting",
                    System.Runtime.InteropServices.Marshal.GetLastWin32Error());
                return false; // client could not be identified
            }
            var path = ProcessResolver.GetProcessPath(pid);
            if (path is null)
            {
                Log.Debug("Pipe identity: could not resolve image path for client PID {Pid} — rejecting", pid);
                return false; // image path unavailable
            }
            var expectedPath = Path.GetFullPath(
                Path.Combine(AppContext.BaseDirectory, "..", "ui", "ZoneDefender.UI.exe"));
            var match = string.Equals(Path.GetFullPath(path), expectedPath, StringComparison.OrdinalIgnoreCase);
            if (!match)
                Log.Debug("Pipe identity: client PID {Pid} path '{Path}' != expected '{Expected}' — rejecting",
                    pid, path, expectedPath);
            return match;
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Pipe identity: verification threw");
            return false;
        }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientProcessId(IntPtr handle, out int pid);
}

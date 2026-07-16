using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using ZoneDefender.Core.IPC;
using Serilog;

namespace ZoneDefender.UI.Pipe;

public class PipeClient
{
    public event Action<PipeMessage>? OnMessageReceived;

    private NamedPipeClientStream? _pipe;
    private StreamWriter? _writer;
    private readonly Lock _writeLock = new();

    public async Task ConnectAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                _pipe = new NamedPipeClientStream(".", "ZoneDefender", PipeDirection.InOut, PipeOptions.Asynchronous);
                await _pipe.ConnectAsync(5000, token);
                Log.Information("Connected to service pipe");

                Send(new GetRulesRequest()); // request snapshot on connect

                var reader = new StreamReader(_pipe, Encoding.UTF8);
                while (!token.IsCancellationRequested)
                {
                    var line = await reader.ReadLineAsync(token);
                    if (line is null) break;
                    try
                    {
                        var msg = JsonSerializer.Deserialize<PipeMessage>(line, PipeMessage.JsonOptions);
                        if (msg is not null)
                        {
                            if (msg is RulesSnapshot snap)
                                Log.Information("RulesSnapshot received: {RuleCount} rules, {AttemptCount} pending attempts", snap.Rules.Count, snap.UnansweredAttempts.Count);
                            else
                                Log.Debug("UI pipe received: {Type}", msg.GetType().Name);
                            OnMessageReceived?.Invoke(msg);
                        }
                    }
                    catch (Exception ex) { Log.Warning(ex, "Failed to parse message"); }
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                Log.Warning(ex, "Pipe disconnected, retrying in 3s");
                await Task.Delay(3000, token);
            }
        }
    }

    public void Send(PipeMessage message)
    {
        lock (_writeLock)
        {
            if (_pipe?.IsConnected != true) return;
            try
            {
                _writer ??= new StreamWriter(_pipe, Encoding.UTF8) { AutoFlush = true };
                var json = JsonSerializer.Serialize<PipeMessage>(message, PipeMessage.JsonOptions);
                _writer.WriteLine(json);
                Log.Debug("UI pipe sent: {Type}", message.GetType().Name);
            }
            catch (Exception ex) { Log.Warning(ex, "Pipe send failed"); }
        }
    }
}

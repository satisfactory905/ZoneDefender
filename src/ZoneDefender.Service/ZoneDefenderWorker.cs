using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Hosting;
using Serilog;
using Serilog.Core;
using ZoneDefender.Core.Database;
using ZoneDefender.Core.IPC;
using ZoneDefender.Core.Models;
using ZoneDefender.Service.Engine;
using ZoneDefender.Service.Pipe;
using ZoneDefender.Service.Settings;

namespace ZoneDefender.Service;

public class ZoneDefenderWorker(IHostApplicationLifetime lifetime, LoggingLevelSwitch levelSwitch) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken token)
    {
        Log.Information("ZoneDefender Service starting");

        SqliteConnection? conn = null;
        try
        {
            conn = ZoneDefenderDb.Open();
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Failed to open database");
            return;
        }

        try
        {
            var ruleRepo = new RuleRepository(conn);
            var attemptRepo = new AttemptRepository(conn);
            var ruleEngine = new RuleEngine(ruleRepo);
            var queue = new PacketQueue();
            var pipe = new PipeServer();

            var uiExePath = Path.Combine(AppContext.BaseDirectory, "..", "ZoneDefender.UI", "ZoneDefender.UI.exe");
            if (!File.Exists(uiExePath))
                uiExePath = Path.Combine(AppContext.BaseDirectory, "ZoneDefender.UI.exe");

            var settings = new SettingsService(levelSwitch);
            var capture = new CaptureLoop(ruleEngine, queue, attemptRepo, pipe, uiExePath, settings);

            // Handle UI requests for rules snapshot and attempt resolution
            pipe.OnMessageReceived += msg =>
            {
                if (msg is ShutdownRequest)
                {
                    Log.Information("Shutdown requested by UI — stopping service");
                    lifetime.StopApplication();
                }
                else if (msg is GetRulesRequest)
                {
                    var rules = ruleRepo.GetAll()
                        .Select(r => new RuleDto(r.Id, r.ProcessPath, r.Action, r.CreatedAt, r.UpdatedAt))
                        .ToList();
                    var pending = attemptRepo.GetAll()
                        .Select(a => new AttemptDto(a.Id, a.ProcessPath, a.ProcessName,
                            a.RemoteAddress, a.RemotePort, a.Protocol, a.Timestamp))
                        .ToList();
                    Log.Information("GetRulesRequest received — sending snapshot: {RuleCount} rules, {AttemptCount} pending attempts", rules.Count, pending.Count);
                    pipe.Send(new RulesSnapshot { Rules = rules, UnansweredAttempts = pending });
                }
                else if (msg is GetSettingsRequest)
                {
                    pipe.Send(settings.GetSnapshot());
                }
                else if (msg is UpdateLogLevelRequest logReq)
                {
                    settings.ApplyLogLevel(logReq.LogLevel);
                    Log.Information("Log level changed to {Level}", logReq.LogLevel);
                }
                else if (msg is UpdateBlockModeRequest bmReq)
                {
                    settings.ApplyBlockMode(bmReq.BlockMode);
                    Log.Information("Block mode changed to {Mode}", bmReq.BlockMode);
                }
                else if (msg is UpdateVpnPortsRequest vpnReq)
                {
                    settings.ApplyVpnPorts(vpnReq.VpnExcludedPorts);
                    capture.RestartFilter();
                    Log.Information("VPN excluded ports changed to '{Ports}' — restarting capture filter", vpnReq.VpnExcludedPorts);
                }
                else if (msg is UpdateIcmpBlockRequest icmpReq)
                {
                    settings.ApplyIcmpBlock(icmpReq.BlockIcmpOutbound);
                    Log.Information("Block ICMP outbound changed to {Block}", icmpReq.BlockIcmpOutbound);
                }
                else if (msg is UpdateLoopbackBlockRequest loopReq)
                {
                    settings.ApplyLoopbackBlock(loopReq.BlockLoopbackTraffic);
                    capture.RestartFilter();
                    Log.Information("Block loopback traffic changed to {Block} — restarting capture filter", loopReq.BlockLoopbackTraffic);
                }
                else if (msg is ResolveAttemptRequest r)
                {
                    var attempt = attemptRepo.FindById(r.AttemptId);
                    if (attempt is not null)
                    {
                        if (r.Remember)
                            ruleEngine.AddPersistentRule(attempt.ProcessPath, r.Action);
                        attemptRepo.Delete(r.AttemptId);
                    }
                    // Refresh UI
                    var rules = ruleRepo.GetAll()
                        .Select(x => new RuleDto(x.Id, x.ProcessPath, x.Action, x.CreatedAt, x.UpdatedAt))
                        .ToList();
                    var pending = attemptRepo.GetAll()
                        .Select(a => new AttemptDto(a.Id, a.ProcessPath, a.ProcessName,
                            a.RemoteAddress, a.RemotePort, a.Protocol, a.Timestamp))
                        .ToList();
                    pipe.Send(new RulesSnapshot { Rules = rules, UnansweredAttempts = pending });
                }
                else if (msg is DismissPopupRequest dismiss)
                {
                    capture.DismissAttempt(dismiss.AttemptId);
                    // Always send a fresh snapshot — if the attempt had already timed out it is
                    // already in the DB and the UI should see it now.
                    var rules = ruleRepo.GetAll()
                        .Select(x => new RuleDto(x.Id, x.ProcessPath, x.Action, x.CreatedAt, x.UpdatedAt))
                        .ToList();
                    var pending = attemptRepo.GetAll()
                        .Select(a => new AttemptDto(a.Id, a.ProcessPath, a.ProcessName,
                            a.RemoteAddress, a.RemotePort, a.Protocol, a.Timestamp))
                        .ToList();
                    Log.Information("DismissPopupRequest AttemptId={Id} — sending snapshot: {R} rules, {A} attempts",
                        dismiss.AttemptId, rules.Count, pending.Count);
                    pipe.Send(new RulesSnapshot { Rules = rules, UnansweredAttempts = pending });
                }
            };

            if (!capture.Initialize())
            {
                pipe.Send(new StatusUpdate { State = ServiceState.WinDivertFailed });
                Log.Fatal("WinDivert initialization failed — service cannot protect traffic");
                // Still start the pipe so the UI can show an error state
                await pipe.StartAsync(token);
                return;
            }

            pipe.OnClientConnected += () => pipe.Send(new StatusUpdate { State = ServiceState.Active });

            await Task.WhenAll(
                pipe.StartAsync(token),
                capture.RunAsync(token));
        }
        finally
        {
            conn.Dispose();
        }
        Log.Information("ZoneDefender Service stopped");
    }
}

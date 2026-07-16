using System.Collections.Concurrent;
using System.Net;
using System.Runtime.InteropServices;
using ZoneDefender.Core.Database;
using ZoneDefender.Core.IPC;
using ZoneDefender.Core.Models;
using ZoneDefender.Core.WinDivert;
using ZoneDefender.Service.Pipe;
using ZoneDefender.Service.Settings;
using Serilog;

namespace ZoneDefender.Service.Engine;

public class CaptureLoop(
    RuleEngine rules,
    PacketQueue queue,
    AttemptRepository attempts,
    PipeServer pipe,
    string uiExePath,
    SettingsService settings)
{
    private IntPtr _handle = WinDivertNative.InvalidHandle;
    private int _nextAttemptId;
    private readonly Dictionary<int, ConnectionRequest> _pendingAttempts = new();
    private readonly Lock _pendingLock = new();
    private volatile bool _restartingFilter;

    // Short-lived cache of (localAddress, localPort, protocol) -> PID so repeated packets from the
    // same socket do not each trigger a full kernel connection-table scan. Only successful lookups
    // are cached, and entries expire after PidCacheTtlMs.
    private readonly ConcurrentDictionary<(string, int, ConnectionProtocol), (int Pid, DateTime Expiry)>
        _pidCache = new();
    private const int PidCacheTtlMs = 500;

    private string BuildFilter()
    {
        var baseFilter = settings.BlockLoopbackTraffic
            ? "(ip or ipv6)"
            : "(ip or ipv6) and not loopback";
        var extra = settings.VpnExcludedPorts;
        if (string.IsNullOrWhiteSpace(extra))
            return baseFilter;

        var ports = new HashSet<int>();
        foreach (var part in extra.Split(','))
            if (int.TryParse(part.Trim(), out var p) && p is > 0 and <= 65535)
                ports.Add(p);

        if (ports.Count == 0)
            return baseFilter;

        // Exclude UDP traffic on the configured VPN ports so the tunnel is not disrupted.
        var portTests = string.Join(" and ", ports.OrderBy(p => p)
            .Select(p => $"(udp.DstPort != {p} and udp.SrcPort != {p})"));
        return baseFilter + $" and (not udp or ({portTests}))";
    }

    /// <summary>
    /// Signals the capture loop to close the current WinDivert handle and reopen it with
    /// the filter rebuilt from current SettingsService.VpnExcludedPorts. Call this after
    /// updating the VPN port settings. Traffic is blocked for under 1 second during the transition.
    /// </summary>
    public void RestartFilter()
    {
        _restartingFilter = true;
        if (_handle != WinDivertNative.InvalidHandle)
            WinDivertNative.WinDivertShutdown(_handle, WinDivertShutdownMode.Recv);
    }

    public bool Initialize()
    {
        var filter = BuildFilter();
        Log.Information("WinDivert filter: {Filter}", filter);
        _handle = WinDivertNative.WinDivertOpen(filter, WinDivertLayer.Network, 0, 0);

        if (_handle == WinDivertNative.InvalidHandle)
        {
            Log.Error("WinDivertOpen failed. Error: {Error}",
                System.Runtime.InteropServices.Marshal.GetLastWin32Error());
            return false;
        }

        Log.Information("WinDivert capture started");
        return true;
    }

    public async Task RunAsync(CancellationToken token)
    {
        rules.Reload();
        pipe.OnClientConnected += OnUiConnected;
        pipe.OnClientDisconnected += OnUiDisconnected;
        pipe.OnMessageReceived += OnMessageReceived;

        _ = Task.Run(() => TimeoutCheckerAsync(token), token);

        var buf = new byte[65535];
        var addr = new WinDivertAddress();

        try
        {
            // Register a cancellation callback that shuts down WinDivert so WinDivertRecv unblocks
            using var _ = token.Register(() =>
            {
                if (_handle != WinDivertNative.InvalidHandle)
                    WinDivertNative.WinDivertShutdown(_handle, WinDivertShutdownMode.Both);
            });

            while (!token.IsCancellationRequested)
            {
                if (!WinDivertNative.WinDivertRecv(_handle, buf, (uint)buf.Length, out uint len, ref addr))
                {
                    if (token.IsCancellationRequested) break;
                    if (_restartingFilter)
                    {
                        WinDivertNative.WinDivertClose(_handle);
                        var newFilter = BuildFilter();
                        _handle = WinDivertNative.WinDivertOpen(newFilter, WinDivertLayer.Network, 0, 0);
                        _restartingFilter = false;
                        if (_handle == WinDivertNative.InvalidHandle)
                        {
                            Log.Error("WinDivertOpen failed after filter restart (err={Error}) — stopping capture",
                                Marshal.GetLastWin32Error());
                            break;
                        }
                        Log.Information("Capture restarted with filter: {Filter}", newFilter);
                    }
                    continue;
                }

                var packet = buf[..(int)len];
                ProcessPacket(packet, addr);
            }
        }
        finally
        {
            if (_handle != WinDivertNative.InvalidHandle)
            {
                WinDivertNative.WinDivertClose(_handle);
                _handle = WinDivertNative.InvalidHandle;
            }
        }

        await Task.CompletedTask;
    }

    private void ProcessPacket(byte[] packet, WinDivertAddress addr)
    {
        try
        {
            ProcessPacketCore(packet, addr);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Unhandled exception in ProcessPacket — reinjecting packet to fail safe");
            try { Reinject(packet, addr); } catch { /* best-effort */ }
        }
    }

    private void ProcessPacketCore(byte[] packet, WinDivertAddress addr)
    {
        var rawInfo = ProcessResolver.ExtractIpPort(packet);
        if (rawInfo is null) { Reinject(packet, addr); return; }

        // ExtractIpPort always puts the IP source address in LocalAddress/LocalPort.
        // For inbound packets the source is the remote machine, so we swap the fields here
        // once so that LocalAddress/LocalPort always refer to the local machine throughout
        // the rest of this method (PID lookups, cache keys, logging, etc.).
        var info = addr.Outbound
            ? rawInfo
            : rawInfo with
            {
                LocalAddress  = rawInfo.RemoteAddress, LocalPort  = rawInfo.RemotePort,
                RemoteAddress = rawInfo.LocalAddress,  RemotePort = rawInfo.LocalPort
            };

        // ICMP: apply the global outbound ICMP setting; pass inbound through.
        if (info.Protocol == ConnectionProtocol.ICMP)
        {
            if (addr.Outbound && settings.BlockIcmpOutbound)
            {
                Log.Information("[ICMP{V}] BLOCK — {Src} → {Dst}",
                    info.IsIPv6 ? "v6" : "v4", info.LocalAddress, info.RemoteAddress);
                BlockPacket(packet, addr);
            }
            else
                Reinject(packet, addr);
            return;
        }

        // Only TCP and UDP carry per-process rules.
        if (info.Protocol != ConnectionProtocol.TCP && info.Protocol != ConnectionProtocol.UDP)
        { Reinject(packet, addr); return; }

        // Protocol label: "IPv4/TCP/out", "IPv6/UDP/in", etc.
        string proto = $"{(info.IsIPv6 ? "IPv6" : "IPv4")}/{info.Protocol}/{(addr.Outbound ? "out" : "in")}";
        bool verboseLog = info.Protocol == ConnectionProtocol.UDP || info.IsIPv6;

        if (verboseLog)
            Log.Information("[{Proto}] Intercepted: {Src}:{SrcPort} → {Dst}:{DstPort}",
                proto, info.LocalAddress, info.LocalPort, info.RemoteAddress, info.RemotePort);

        int? pid = ResolvePid(info, proto);
        string? processPath = pid.HasValue ? ProcessResolver.GetProcessPath(pid.Value) : null;

        // If the cached PID's process has since exited, drop the entry and re-run the lookup.
        if (processPath is null && pid.HasValue)
        {
            var staleKey = (info.LocalAddress, info.LocalPort, info.Protocol);
            if (_pidCache.TryRemove(staleKey, out _))
            {
                pid = ResolvePid(info, proto);
                processPath = pid.HasValue ? ProcessResolver.GetProcessPath(pid.Value) : null;
            }
        }

        if (verboseLog)
            Log.Information("[{Proto}] PID={Pid} Process={Path}", proto, pid?.ToString() ?? "null", processPath ?? "null");

        if (processPath is null)
        {
            if (verboseLog)
                Log.Information("[{Proto}] PID resolution failed — reinjecting (unattributable traffic)", proto);
            else
                Log.Debug("Could not resolve process for {Src}:{Port} — reinjecting", info.LocalAddress, info.LocalPort);
            Reinject(packet, addr);
            return;
        }

        var decision = rules.Check(processPath);
        if (verboseLog)
            Log.Information("[{Proto}] {Decision} — {Path}", proto, decision?.ToString() ?? "Unknown", processPath);
        // For TCP v4, Block decisions are always logged at Info so blocks are never invisible
        else if (decision == RuleAction.Block)
            Log.Information("[{Proto}] BLOCK — {Path}", proto, processPath);
        else
            Log.Debug("[{Proto}] {Decision} — {Path}", proto, decision?.ToString() ?? "Unknown", processPath);
        if (decision == RuleAction.Allow) { Reinject(packet, addr); return; }
        if (decision == RuleAction.Block)
        {
            // Outbound: send RST/ICMP back if in Reject mode.
            // Inbound: just drop — RST direction logic is outbound-specific.
            if (addr.Outbound) BlockPacket(packet, addr);
            return;
        }

        // Unknown process.
        // Outbound: queue the packet and show a popup.
        // Inbound: silently drop — popup text ("connecting to X") is outbound-specific,
        //          and holding inbound packets would cause the remote sender to time out anyway.
        if (!addr.Outbound)
        {
            Log.Debug("[{Proto}] Unknown inbound — silently blocking {Path}", proto, processPath);
            return;
        }

        // Queue outbound packet and show popup
        var result = queue.Enqueue(processPath, packet, addr);
        if (result.Dropped) return; // silently drop over-cap packets

        if (result.IsNew)
        {
            var attemptId = Interlocked.Increment(ref _nextAttemptId);
            var req = new ConnectionRequest
            {
                AttemptId = attemptId,
                Pid = pid!.Value,
                ProcessName = Path.GetFileName(processPath),
                ProcessPath = processPath,
                ProcessIcon = null, // icon extraction skipped (no System.Drawing dependency)
                RemoteAddress = info.RemoteAddress,
                RemotePort = info.RemotePort,
                Protocol = info.Protocol
            };
            lock (_pendingLock)
                _pendingAttempts[attemptId] = req;
            pipe.Send(req);
        }
    }

    /// <summary>
    /// Returns the PID for the socket described by <paramref name="info"/>, using a
    /// short-lived cache to avoid a redundant kernel table scan for repeated packets
    /// from the same socket. Returns null on lookup timeout or if no owner is found.
    /// </summary>
    private int? ResolvePid(ProcessResolver.PacketInfo info, string proto)
    {
        var key = (info.LocalAddress, info.LocalPort, info.Protocol);

        if (_pidCache.TryGetValue(key, out var cached) && cached.Expiry > DateTime.UtcNow)
        {
            Log.Debug("[{Proto}] PID cache hit: {Addr}:{Port} → PID {Pid}",
                proto, info.LocalAddress, info.LocalPort, cached.Pid);
            return cached.Pid;
        }

        // Cache miss — run the kernel table lookup on a dedicated OS thread.
        // LongRunning prevents .NET from inlining the task onto the calling thread,
        // which would cause Wait(timeout) to be ignored if the P/Invoke blocks.
        var pidLookup = new Task<int?>(() => (info.Protocol, info.IsIPv6) switch
        {
            (ConnectionProtocol.TCP, false) => ProcessResolver.FindTcpOwnerPid(info.LocalAddress, info.LocalPort),
            (ConnectionProtocol.TCP, true)  => ProcessResolver.FindTcpOwnerPidV6(info.LocalAddress, info.LocalPort),
            (ConnectionProtocol.UDP, false) => ProcessResolver.FindUdpOwnerPid(info.LocalAddress, info.LocalPort),
            (ConnectionProtocol.UDP, true)  => ProcessResolver.FindUdpOwnerPidV6(info.LocalAddress, info.LocalPort),
            _                               => null
        }, TaskCreationOptions.LongRunning);
        pidLookup.Start();

        if (!pidLookup.Wait(150))
        {
            Log.Warning("[{Proto}] PID lookup timed out — reinjecting {Src}:{Port}",
                proto, info.LocalAddress, info.LocalPort);
            return null;
        }

        var pid = pidLookup.Result;
        if (pid.HasValue)
            _pidCache[key] = (pid.Value, DateTime.UtcNow.AddMilliseconds(PidCacheTtlMs));

        return pid;
    }

    /// <summary>
    /// Called when the UI dismisses a popup without making a decision (user clicked X).
    /// Flushes and blocks queued packets, writes the attempt to UnansweredConnectionAttempts.
    /// Returns true if the attempt was found; false if it had already been cleared by the timeout.
    /// </summary>
    public bool DismissAttempt(int attemptId)
    {
        ConnectionRequest? req;
        lock (_pendingLock)
        {
            if (!_pendingAttempts.TryGetValue(attemptId, out req))
            {
                Log.Warning("DismissAttempt: AttemptId={Id} not found — may have already timed out", attemptId);
                return false;
            }
            _pendingAttempts.Remove(attemptId);
        }

        // Block future packets from this process so no new popup fires until the user
        // resolves the Unanswered entry. AddPersistentRule (called on resolution) overrides this.
        rules.AddSessionRule(req.ProcessPath, RuleAction.Block);

        var packets = queue.Flush(req.ProcessPath);
        foreach (var p in packets)
            BlockPacket(p.Data, p.Address);

        Log.Information("DismissAttempt: AttemptId={Id} {Process} — {Count} packet(s) blocked",
            attemptId, req.ProcessPath, packets.Count);

        try
        {
            // Guard against a race with TimeoutCheckerAsync writing the same process concurrently.
            if (!attempts.ExistsByProcessPath(req.ProcessPath))
            {
                attempts.Add(new UnansweredConnectionAttempt
                {
                    ProcessPath   = req.ProcessPath,
                    ProcessName   = req.ProcessName,
                    RemoteAddress = req.RemoteAddress,
                    RemotePort    = req.RemotePort,
                    Protocol      = req.Protocol,
                    Timestamp     = DateTime.UtcNow
                });
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "DismissAttempt: failed to record attempt for {Process}", req.ProcessPath);
        }

        return true;
    }

    private void OnUiConnected()
    {
        // Re-send any ConnectionRequests that were generated before the UI connected.
        // Without this, popups for processes that connected during the startup gap are lost.
        lock (_pendingLock)
        {
            if (_pendingAttempts.Count == 0) return;
            Log.Information("UI connected — resending {Count} pending ConnectionRequest(s)", _pendingAttempts.Count);
            foreach (var req in _pendingAttempts.Values)
            {
                Log.Information("Resending ConnectionRequest AttemptId={Id} for {Path}", req.AttemptId, req.ProcessPath);
                pipe.Send(req);
            }
        }
    }

    private void OnUiDisconnected()
    {
        Log.Warning("UI disconnected — flushing pending queues to UnansweredConnectionAttempts");
        lock (_pendingLock)
        {
            foreach (var (_, req) in _pendingAttempts)
            {
                queue.Flush(req.ProcessPath);
                try
                {
                    attempts.Add(new UnansweredConnectionAttempt
                    {
                        ProcessPath = req.ProcessPath,
                        ProcessName = req.ProcessName,
                        RemoteAddress = req.RemoteAddress,
                        RemotePort = req.RemotePort,
                        Protocol = req.Protocol,
                        Timestamp = DateTime.UtcNow
                    });
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Failed to write unanswered attempt for {Process}", req.ProcessPath);
                }
            }
            _pendingAttempts.Clear();
        }

        Task.Run(() => UiRelaunchHelper.LaunchUiAsCurrentUser(uiExePath));
    }

    private void OnMessageReceived(PipeMessage msg)
    {
        switch (msg)
        {
            case DecisionResponse r:
                HandleDecision(r);
                break;
            case AddRuleRequest a:
                if (!File.Exists(a.ProcessPath))
                {
                    Log.Warning("Rejected AddRuleRequest — file does not exist: {Path}", a.ProcessPath);
                    break;
                }
                rules.AddPersistentRule(a.ProcessPath, a.Action);
                break;
            case UpdateRuleRequest u:
                rules.UpdateRule(u.RuleId, u.Action);
                break;
            case DeleteRuleRequest d:
                rules.DeleteRule(d.RuleId);
                break;
        }
    }

    private void HandleDecision(DecisionResponse r)
    {
        Log.Information("Decision received: AttemptId={Id} Action={Action} Remember={Remember}",
            r.AttemptId, r.Action, r.Remember);

        ConnectionRequest? req;
        lock (_pendingLock)
        {
            if (!_pendingAttempts.TryGetValue(r.AttemptId, out req))
            {
                Log.Warning("Decision AttemptId={Id} not found in pending attempts — " +
                    "attempt may have timed out before user responded ({Count} pending)",
                    r.AttemptId, _pendingAttempts.Count);
                return;
            }
            _pendingAttempts.Remove(r.AttemptId);
        }

        Log.Information("Applying {Action} rule for {Path} (persistent={Remember})",
            r.Action, req.ProcessPath, r.Remember);

        if (r.Remember)
            rules.AddPersistentRule(req.ProcessPath, r.Action);
        else
            rules.AddSessionRule(req.ProcessPath, r.Action);

        var packets = queue.Flush(req.ProcessPath);
        Log.Information("Flushed {Count} queued packets for {Path}", packets.Count, req.ProcessPath);

        if (r.Action == RuleAction.Allow)
        {
            int ok = 0, fail = 0;
            foreach (var p in packets)
            {
                var addr = p.Address;
                if (WinDivertNative.WinDivertSend(_handle, p.Data, (uint)p.Data.Length, out _, ref addr))
                    ok++;
                else
                {
                    fail++;
                    Log.Warning("Reinject failed (err={Error}) for packet in {Path}",
                        System.Runtime.InteropServices.Marshal.GetLastWin32Error(), req.ProcessPath);
                }
            }
            Log.Information("Reinjected {Ok}/{Total} queued packets for {Path}", ok, packets.Count, req.ProcessPath);
        }
        else // Block
        {
            foreach (var p in packets)
                BlockPacket(p.Data, p.Address);
        }
    }

    private async Task TimeoutCheckerAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try { await Task.Delay(10_000, token); }
            catch (OperationCanceledException) { break; }

            foreach (var (processPath, timedPackets) in queue.FlushTimedOut())
                TryApplyTimeout(processPath, timedPackets);

            // Evict expired PID cache entries (runs every 10 s alongside the timeout check).
            var now = DateTime.UtcNow;
            foreach (var key in _pidCache.Keys.ToList())
                if (_pidCache.TryGetValue(key, out var entry) && entry.Expiry <= now)
                    _pidCache.TryRemove(key, out _);
        }
    }

    /// <summary>
    /// Applies the 2-minute popup timeout for a single process: adds a session block rule,
    /// blocks queued packets, and writes an UnansweredConnectionAttempt record.
    /// Returns false (and skips all of the above) if HandleDecision already removed the
    /// attempt from _pendingAttempts — i.e. the user responded just before the timeout fired.
    /// This prevents the race where a late timeout overwrites the user's Allow rule with a
    /// session Block.
    /// </summary>
    internal bool TryApplyTimeout(string processPath, List<QueuedPacket> timedPackets)
    {
        ConnectionRequest? req = null;
        int attemptId = -1;
        lock (_pendingLock)
        {
            foreach (var kv in _pendingAttempts)
            {
                if (kv.Value.ProcessPath.Equals(processPath, StringComparison.OrdinalIgnoreCase))
                {
                    attemptId = kv.Key;
                    req = kv.Value;
                    break;
                }
            }
            if (attemptId >= 0) _pendingAttempts.Remove(attemptId);
        }

        if (req is null)
        {
            // HandleDecision already ran — user's rule wins; do not overwrite.
            Log.Debug("Timeout: {Process} already resolved by user — skipping session block", processPath);
            return false;
        }

        Log.Information("Popup timeout: auto-blocking {Process}", processPath);
        rules.AddSessionRule(processPath, RuleAction.Block);
        foreach (var p in timedPackets)
            BlockPacket(p.Data, p.Address);

        try
        {
            attempts.Add(new UnansweredConnectionAttempt
            {
                ProcessPath   = processPath,
                ProcessName   = Path.GetFileName(processPath),
                RemoteAddress = req.RemoteAddress,
                RemotePort    = req.RemotePort,
                Protocol      = req.Protocol,
                Timestamp     = DateTime.UtcNow
            });
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to record unanswered attempt for {Process}", processPath);
        }

        return true;
    }

    private void BlockPacket(byte[] packet, WinDivertAddress addr)
    {
        if (settings.BlockMode == BlockMode.Reject)
        {
            bool isIPv6  = packet.Length > 0 && (packet[0] >> 4) == 6;
            byte ipProto = isIPv6 ? (packet.Length > 6 ? packet[6] : (byte)0)
                                  : (packet.Length > 9 ? packet[9] : (byte)0);
            if (ipProto == 6)
                SendRst(packet, addr);
            else if (ipProto == 17)
            {
                Log.Information("[UDP] BlockPacket: sending ICMP{V} Port Unreachable", isIPv6 ? "v6" : "");
                SendIcmpPortUnreachable(packet, addr);
            }
            else if (ipProto == 1 || ipProto == 58)
            {
                Log.Information("[ICMP{V}] BlockPacket: sending Destination Unreachable (admin prohibited)", isIPv6 ? "v6" : "v4");
                SendIcmpAdminProhibited(packet, addr);
            }
        }
        // else Drop: do nothing
    }

    /// <summary>
    /// Crafts a TCP RST+ACK packet (IPv4 or IPv6) and injects it inbound.
    /// The process receives WSAECONNREFUSED immediately.
    /// </summary>
    private void SendRst(byte[] original, WinDivertAddress addr)
    {
        try
        {
            if ((original[0] >> 4) == 6) { SendRstV6(original, addr); return; }

            int ihl = (original[0] & 0x0F) * 4;
            if (original.Length < ihl + 20) return;

            byte[] srcIp   = original[12..16];
            byte[] dstIp   = original[16..20];
            int    srcPort = (original[ihl]     << 8) | original[ihl + 1];
            int    dstPort = (original[ihl + 2] << 8) | original[ihl + 3];
            uint   seq     = ((uint)original[ihl + 4] << 24) | ((uint)original[ihl + 5] << 16)
                           | ((uint)original[ihl + 6] <<  8) |  (uint)original[ihl + 7];

            var rst = new byte[40]; // 20-byte IPv4 header + 20-byte TCP header
            rst[0] = 0x45;
            rst[2] = 0x00; rst[3] = 0x28;
            rst[8] = 128; rst[9] = 6;
            Array.Copy(dstIp, 0, rst, 12, 4);
            Array.Copy(srcIp, 0, rst, 16, 4);
            rst[20] = (byte)(dstPort >> 8); rst[21] = (byte)dstPort;
            rst[22] = (byte)(srcPort >> 8); rst[23] = (byte)srcPort;
            uint ack = seq + 1;
            rst[28] = (byte)(ack >> 24); rst[29] = (byte)(ack >> 16);
            rst[30] = (byte)(ack >>  8); rst[31] = (byte)ack;
            rst[32] = 0x50; rst[33] = 0x14;

            var rstAddr = addr;
            rstAddr.SetOutbound(false);
            WinDivertNative.WinDivertHelperCalcChecksums(rst, (uint)rst.Length, ref rstAddr, 0);
            if (!WinDivertNative.WinDivertSend(_handle, rst, (uint)rst.Length, out _, ref rstAddr))
                Log.Warning("SendRst(v4): WinDivertSend failed (err={Error})", Marshal.GetLastWin32Error());
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "SendRst failed — packet dropped instead");
        }
    }

    private void SendRstV6(byte[] original, WinDivertAddress addr)
    {
        if (original.Length < 60) return; // 40-byte IPv6 header + 20-byte TCP header

        byte[] srcIp   = original[8..24];
        byte[] dstIp   = original[24..40];
        int    srcPort = (original[40] << 8) | original[41];
        int    dstPort = (original[42] << 8) | original[43];
        uint   seq     = ((uint)original[44] << 24) | ((uint)original[45] << 16)
                       | ((uint)original[46] <<  8) |  (uint)original[47];

        var rst = new byte[60]; // 40-byte IPv6 header + 20-byte TCP header
        rst[0] = 0x60;                   // Version=6, TC=0, Flow=0
        rst[4] = 0x00; rst[5] = 0x14;   // Payload Length = 20 (TCP header only)
        rst[6] = 6; rst[7] = 128;        // Next Header=TCP, Hop Limit
        Array.Copy(dstIp, 0, rst, 8,  16); // src = original dst (remote)
        Array.Copy(srcIp, 0, rst, 24, 16); // dst = original src (local)
        rst[40] = (byte)(dstPort >> 8); rst[41] = (byte)dstPort;
        rst[42] = (byte)(srcPort >> 8); rst[43] = (byte)srcPort;
        uint ack = seq + 1;
        rst[48] = (byte)(ack >> 24); rst[49] = (byte)(ack >> 16);
        rst[50] = (byte)(ack >>  8); rst[51] = (byte)ack;
        rst[52] = 0x50; rst[53] = 0x14; // Data offset=5, RST|ACK

        var rstAddr = addr;
        rstAddr.SetOutbound(false);
        WinDivertNative.WinDivertHelperCalcChecksums(rst, (uint)rst.Length, ref rstAddr, 0);
        if (!WinDivertNative.WinDivertSend(_handle, rst, (uint)rst.Length, out _, ref rstAddr))
            Log.Warning("SendRst(v6): WinDivertSend failed (err={Error})", Marshal.GetLastWin32Error());
    }

    /// <summary>
    /// Crafts an ICMP/ICMPv6 Destination Unreachable / Port Unreachable packet and injects it inbound.
    /// For connected UDP sockets (e.g. QUIC), the process receives WSAECONNREFUSED immediately.
    /// </summary>
    private void SendIcmpPortUnreachable(byte[] original, WinDivertAddress addr)
    {
        try
        {
            if ((original[0] >> 4) == 6) { SendIcmpV6PortUnreachable(original, addr); return; }

            int ihl = (original[0] & 0x0F) * 4;
            if (original.Length < ihl + 8) return;

            // ICMPv4 Destination Unreachable (type 3, code 3 = Port Unreachable)
            var icmp = new byte[20 + 8 + ihl + 8];
            icmp[0] = 0x45;
            icmp[2] = (byte)(icmp.Length >> 8); icmp[3] = (byte)icmp.Length;
            icmp[8] = 128; icmp[9] = 1;
            Array.Copy(original, 16, icmp, 12, 4);
            Array.Copy(original, 12, icmp, 16, 4);
            icmp[20] = 3; icmp[21] = 3;
            Array.Copy(original, 0,   icmp, 28,       ihl);
            Array.Copy(original, ihl, icmp, 28 + ihl, 8);

            var icmpAddr = addr;
            icmpAddr.SetOutbound(false);
            WinDivertNative.WinDivertHelperCalcChecksums(icmp, (uint)icmp.Length, ref icmpAddr, 0);
            var sent = WinDivertNative.WinDivertSend(_handle, icmp, (uint)icmp.Length, out _, ref icmpAddr);
            Log.Information("[UDP] SendIcmpPortUnreachable(v4): WinDivertSend={Result} err={Error}",
                sent, sent ? 0 : Marshal.GetLastWin32Error());
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "SendIcmpPortUnreachable failed — packet dropped instead");
        }
    }

    private void SendIcmpV6PortUnreachable(byte[] original, WinDivertAddress addr)
    {
        if (original.Length < 48) return; // 40-byte IPv6 header + 8-byte UDP header

        // ICMPv6 Destination Unreachable (type 1, code 4 = Port Unreachable)
        // Outer IPv6 header + ICMPv6 header + original IPv6 header + first 8 bytes of UDP
        const int payloadLen = 8 + 40 + 8; // ICMPv6 header + original IPv6 header + 8 bytes UDP = 56
        var icmp = new byte[40 + payloadLen]; // 96 bytes total

        // Outer IPv6 header — src/dst swapped
        icmp[0] = 0x60;
        icmp[4] = (byte)(payloadLen >> 8); icmp[5] = (byte)payloadLen;
        icmp[6] = 58; icmp[7] = 128; // Next Header=ICMPv6, Hop Limit
        Array.Copy(original, 24, icmp, 8,  16); // src = original dst (remote)
        Array.Copy(original, 8,  icmp, 24, 16); // dst = original src (local)

        // ICMPv6 header at offset 40
        icmp[40] = 1; icmp[41] = 4; // Type=Dest Unreachable, Code=Port Unreachable
        // Checksum at [42-43] filled by WinDivert; Unused [44-47] = 0

        // ICMPv6 payload: original IPv6 header (40 bytes) + first 8 bytes of original UDP
        Array.Copy(original, 0,  icmp, 48, 40);
        Array.Copy(original, 40, icmp, 88,  8);

        var icmpAddr = addr;
        icmpAddr.SetOutbound(false);
        WinDivertNative.WinDivertHelperCalcChecksums(icmp, (uint)icmp.Length, ref icmpAddr, 0);
        var sent = WinDivertNative.WinDivertSend(_handle, icmp, (uint)icmp.Length, out _, ref icmpAddr);
        Log.Information("[UDP] SendIcmpV6PortUnreachable: WinDivertSend={Result} err={Error}",
            sent, sent ? 0 : Marshal.GetLastWin32Error());
    }

    /// <summary>
    /// Crafts an ICMP/ICMPv6 Destination Unreachable / Administratively Prohibited packet and injects
    /// it inbound. Used when blocking outbound ICMP (ping, tracert) in Reject mode.
    /// ICMPv4: type 3 code 13. ICMPv6: type 1 code 1.
    /// </summary>
    private void SendIcmpAdminProhibited(byte[] original, WinDivertAddress addr)
    {
        try
        {
            if ((original[0] >> 4) == 6) { SendIcmpV6AdminProhibited(original, addr); return; }

            int ihl = (original[0] & 0x0F) * 4;
            if (original.Length < ihl + 8) return;

            // ICMPv4 Destination Unreachable (type 3, code 13 = Administratively Prohibited)
            var icmp = new byte[20 + 8 + ihl + 8];
            icmp[0] = 0x45;
            icmp[2] = (byte)(icmp.Length >> 8); icmp[3] = (byte)icmp.Length;
            icmp[8] = 128; icmp[9] = 1;
            Array.Copy(original, 16, icmp, 12, 4); // src = original dst (remote)
            Array.Copy(original, 12, icmp, 16, 4); // dst = original src (local)
            icmp[20] = 3; icmp[21] = 13;           // type=3, code=13 (Admin Prohibited)
            Array.Copy(original, 0,   icmp, 28,       ihl);
            Array.Copy(original, ihl, icmp, 28 + ihl, 8);

            var icmpAddr = addr;
            icmpAddr.SetOutbound(false);
            WinDivertNative.WinDivertHelperCalcChecksums(icmp, (uint)icmp.Length, ref icmpAddr, 0);
            if (!WinDivertNative.WinDivertSend(_handle, icmp, (uint)icmp.Length, out _, ref icmpAddr))
                Log.Warning("SendIcmpAdminProhibited(v4): WinDivertSend failed (err={Error})", Marshal.GetLastWin32Error());
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "SendIcmpAdminProhibited failed — packet dropped instead");
        }
    }

    private void SendIcmpV6AdminProhibited(byte[] original, WinDivertAddress addr)
    {
        if (original.Length < 48) return; // 40-byte IPv6 header + 8-byte ICMPv6 header

        // ICMPv6 Destination Unreachable (type 1, code 1 = Admin Prohibited)
        const int payloadLen = 8 + 40 + 8; // ICMPv6 header + original IPv6 header + 8 bytes of original ICMPv6
        var icmp = new byte[40 + payloadLen];

        // Outer IPv6 header — src/dst swapped
        icmp[0] = 0x60;
        icmp[4] = (byte)(payloadLen >> 8); icmp[5] = (byte)payloadLen;
        icmp[6] = 58; icmp[7] = 128; // Next Header=ICMPv6, Hop Limit
        Array.Copy(original, 24, icmp, 8,  16); // src = original dst (remote)
        Array.Copy(original, 8,  icmp, 24, 16); // dst = original src (local)

        // ICMPv6 header at offset 40
        icmp[40] = 1; icmp[41] = 1; // Type=Dest Unreachable, Code=Admin Prohibited
        // Checksum at [42-43] filled by WinDivert; Unused [44-47] = 0

        // ICMPv6 payload: original IPv6 header (40 bytes) + first 8 bytes of original ICMPv6
        Array.Copy(original, 0,  icmp, 48, 40);
        Array.Copy(original, 40, icmp, 88,  8);

        var icmpAddr = addr;
        icmpAddr.SetOutbound(false);
        WinDivertNative.WinDivertHelperCalcChecksums(icmp, (uint)icmp.Length, ref icmpAddr, 0);
        if (!WinDivertNative.WinDivertSend(_handle, icmp, (uint)icmp.Length, out _, ref icmpAddr))
            Log.Warning("SendIcmpV6AdminProhibited: WinDivertSend failed (err={Error})", Marshal.GetLastWin32Error());
    }

    private void Reinject(byte[] packet, WinDivertAddress addr)
    {
        if (!WinDivertNative.WinDivertSend(_handle, packet, (uint)packet.Length, out _, ref addr))
            Log.Warning("WinDivertSend failed: {Error}",
                System.Runtime.InteropServices.Marshal.GetLastWin32Error());
    }
}

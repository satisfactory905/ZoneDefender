using System.Runtime.InteropServices;
using Serilog;

namespace ZoneDefender.Service.Engine;

public static class UiRelaunchHelper
{
    public static void LaunchUiAsCurrentUser(string uiExePath)
    {
        try
        {
            uint sessionId = WTSGetActiveConsoleSessionId();
            if (!WTSQueryUserToken(sessionId, out var token))
            {
                Log.Warning("Could not get user session token for UI relaunch (session {Session})", sessionId);
                return;
            }

            try
            {
                var si = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>() };
                if (!CreateProcessAsUser(token, uiExePath, null, IntPtr.Zero, IntPtr.Zero,
                        false, 0, IntPtr.Zero, null, ref si, out var pi))
                {
                    Log.Warning("CreateProcessAsUser failed: {Error}", Marshal.GetLastWin32Error());
                }
                else
                {
                    Log.Information("UI relaunched from {Path}", uiExePath);
                }
                // Close handles whether success or failure — CloseHandle(IntPtr.Zero) is a no-op
                if (pi.hProcess != IntPtr.Zero) CloseHandle(pi.hProcess);
                if (pi.hThread != IntPtr.Zero) CloseHandle(pi.hThread);
            }
            finally
            {
                CloseHandle(token);
            }
        }
        catch (Exception ex) { Log.Error(ex, "Failed to relaunch UI"); }
    }

    [DllImport("kernel32.dll")]
    private static extern uint WTSGetActiveConsoleSessionId();

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSQueryUserToken(uint sessionId, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CreateProcessAsUser(
        IntPtr token, string? lpApplicationName, string? lpCommandLine,
        IntPtr lpProcessAttributes, IntPtr lpThreadAttributes,
        bool bInheritHandles, uint dwCreationFlags,
        IntPtr lpEnvironment, string? lpCurrentDirectory,
        ref STARTUPINFO lpStartupInfo, out PROCESS_INFORMATION lpProcessInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb;
        public string? lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize;
        public int dwXCountChars, dwYCountChars;
        public int dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2;
        public IntPtr hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess, hThread;
        public int dwProcessId, dwThreadId;
    }
}

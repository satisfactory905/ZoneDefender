using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using ZoneDefender.UI.ViewModels;

namespace ZoneDefender.UI.Services;

public static class ThemeManager
{
    private static AppTheme _current = AppTheme.Light;

    private static readonly Uri LightUri = new("Themes/Light.xaml", UriKind.Relative);
    private static readonly Uri DarkUri  = new("Themes/Dark.xaml",  UriKind.Relative);

    // Used in the fallback path (UseCustomTitleBar = false) to hint dark mode to DWM.
    // On Windows 11 this darkens the title bar; on Windows 10 it only affects the caption
    // text and button colours when the OS is itself in Dark mode — not the background.
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    private const int DwmwaUseImmersiveDarkMode = 20;

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hwnd, string? appName, string? idList);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
    // WM_NCACTIVATE forces the OS to repaint the title bar immediately after the DWM
    // attribute change, without requiring a minimize/restore cycle.
    private const int WmNcactivate = 0x0086;

    public static void Apply(AppTheme theme)
    {
        _current = theme;

#pragma warning disable WPF0001 // ThemeMode is experimental in .NET 10 WPF
        Application.Current.ThemeMode = theme == AppTheme.Dark ? ThemeMode.Dark : ThemeMode.Light;
#pragma warning restore WPF0001

        var targetUri = theme == AppTheme.Dark ? DarkUri : LightUri;
        var dicts = Application.Current.Resources.MergedDictionaries;
        var existing = dicts.FirstOrDefault(d => d.Source?.OriginalString.StartsWith("Themes/") == true);
        var next = new ResourceDictionary { Source = targetUri };
        if (existing is not null)
            dicts[dicts.IndexOf(existing)] = next;
        else
            dicts.Add(next);

        // When the custom title bar is active the windows have no OS-drawn title bar,
        // so there is nothing for ApplyTitleBar to update — the WPF content repaints
        // automatically via DynamicResource. Only call it in the native title bar fallback.
        if (!ExperimentFlags.UseCustomTitleBar)
        {
            foreach (Window w in Application.Current.Windows)
                ApplyTitleBar(w);
        }
    }

    /// <summary>
    /// Call from each window's OnSourceInitialized when UseCustomTitleBar is false,
    /// to apply the DWM dark-mode hint to the native OS title bar.
    /// </summary>
    public static void ApplyTitleBar(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        int value = _current == AppTheme.Dark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref value, sizeof(int));
        SetWindowTheme(hwnd, _current == AppTheme.Dark ? "DarkMode_Explorer" : null, null);
        SendMessage(hwnd, WmNcactivate, new IntPtr(1), new IntPtr(-1));
    }
}

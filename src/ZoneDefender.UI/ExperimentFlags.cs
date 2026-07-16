namespace ZoneDefender.UI;

/// <summary>
/// Feature flags for experimental functionality. Toggle individual constants to enable/disable features.
/// </summary>
public static class ExperimentFlags
{
    /// <summary>
    /// Custom WPF title bar drawn via WindowChrome. Gives a properly themed title bar on Windows 10
    /// in both Light and Dark mode (native DWMWA_USE_IMMERSIVE_DARK_MODE only works when the OS itself
    /// is in Dark mode on Windows 10; DWMWA_CAPTION_COLOR for arbitrary colours is Windows 11+ only).
    /// Set to false to revert to the native OS title bar.
    /// </summary>
    public static readonly bool UseCustomTitleBar = true;
}

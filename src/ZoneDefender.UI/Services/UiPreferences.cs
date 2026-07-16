using System.IO;
using System.Text.Json;
using ZoneDefender.UI.ViewModels;

namespace ZoneDefender.UI.Services;

public record UiPrefs(AppTheme Theme = AppTheme.Light);

public static class UiPreferences
{
    private static readonly string FilePath = @"C:\ProgramData\ZoneDefender\ui-prefs.json";

    public static UiPrefs Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<UiPrefs>(File.ReadAllText(FilePath)) ?? new();
        }
        catch { }
        return new();
    }

    public static void Save(UiPrefs prefs)
    {
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(prefs)); }
        catch { }
    }
}

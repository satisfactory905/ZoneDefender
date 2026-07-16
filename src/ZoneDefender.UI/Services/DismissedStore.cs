using System.IO;
using System.Text.Json;

namespace ZoneDefender.UI.Services;

/// <summary>
/// Persists notification keys the user has already seen/dismissed.
/// Prevents re-prompting for one-time notifications across restarts.
/// </summary>
public class DismissedStore
{
    private static readonly string FilePath =
        @"C:\ProgramData\ZoneDefender\dismissed-notifications.json";

    private readonly HashSet<string> _dismissed;

    public DismissedStore()
    {
        _dismissed = Load();
    }

    public bool HasDismissed(string key) =>
        _dismissed.Contains(key);

    public void Dismiss(string key)
    {
        if (_dismissed.Add(key))
            Save();
    }

    private static HashSet<string> Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var keys = JsonSerializer.Deserialize<string[]>(File.ReadAllText(FilePath));
                if (keys != null)
                    return new HashSet<string>(keys, StringComparer.OrdinalIgnoreCase);
            }
        }
        catch { }
        return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    private void Save()
    {
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(_dismissed.ToArray())); }
        catch { }
    }
}

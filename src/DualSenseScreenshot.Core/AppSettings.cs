using System.Text.Json;
using System.Text.Json.Serialization;

namespace DualSenseScreenshot.Core;

/// <summary>Persisted user settings. The UI mutates the instance in place; the engine reads it per report.</summary>
public sealed class AppSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public bool EnableRightTouch { get; set; } = true;
    public bool EnableMute { get; set; } = true;
    public bool RequireSteamOverlay { get; set; } = true;
    public int RightTouchThresholdPercent { get; set; } = 50;
    public int CooldownMs { get; set; } = 300;
    public Hotkey Hotkey { get; set; } = Hotkey.Default;

    [JsonIgnore]
    public static string SettingsDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DualSenseScreenshot");

    [JsonIgnore]
    public static string SettingsPath => Path.Combine(SettingsDirectory, "settings.json");

    public AppSettings Normalize()
    {
        RightTouchThresholdPercent = Math.Clamp(RightTouchThresholdPercent, 10, 90);
        CooldownMs = Math.Clamp(CooldownMs, 0, 5000);
        Hotkey = Hotkey.Normalize(Hotkey);
        return this;
    }

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded != null) return loaded.Normalize();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            // A broken or unreadable settings file must never stop the tray app from starting.
        }

        return new AppSettings().Normalize();
    }

    public void Save()
    {
        try
        {
            Normalize();
            Directory.CreateDirectory(SettingsDirectory);
            var json = JsonSerializer.Serialize(this, JsonOptions);
            var temp = SettingsPath + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, SettingsPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Settings are a convenience; failure to save should not crash the running remapper.
            AppLog.Write($"Failed to save settings: {ex.Message}");
        }
    }
}

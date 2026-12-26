namespace DualSenseScreenshot.Core;

/// <summary>Small append-only diagnostic log next to the settings file.</summary>
public static class AppLog
{
    private const long MaxBytes = 1_000_000;
    private static readonly object Gate = new();

    public static string LogPath { get; set; } = Path.Combine(AppSettings.SettingsDirectory, "dualsensescreenshot.log");

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                var directory = Path.GetDirectoryName(LogPath);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                var info = new FileInfo(LogPath);
                if (info.Exists && info.Length > MaxBytes)
                {
                    var old = Path.Combine(directory ?? string.Empty, "dualsensescreenshot.old.log");
                    File.Move(LogPath, old, overwrite: true);
                }

                File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Logging is best effort only.
        }
    }
}

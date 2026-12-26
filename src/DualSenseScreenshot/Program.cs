using DualSenseScreenshot.Core;

namespace DualSenseScreenshot;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        bool startHidden = args.Any(arg =>
            string.Equals(arg, "--tray", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(arg, "--minimized", StringComparison.OrdinalIgnoreCase));

        using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\DualSenseScreenshot.ShowWindow");
        using var singleInstance = new Mutex(true, @"Local\DualSenseScreenshot.SingleInstance", out bool isFirstInstance);

        if (!isFirstInstance)
        {
            // Ask the already-running copy to surface its settings window, then exit.
            showEvent.Set();
            return;
        }

        var settings = AppSettings.Load();
        using var monitor = new Ds5Monitor();
        var engine = new ScreenshotEngine(() => settings, new WindowsScreenshotSender());
        using var form = new MainForm(settings, monitor, engine, showEvent, startHidden);

        Application.Run(form);
    }
}

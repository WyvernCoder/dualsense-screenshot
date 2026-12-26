using DualSenseScreenshot.Core;

internal static class Program
{
    private static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        string command = args.Length > 0 ? args[0].ToLowerInvariant() : "help";

        switch (command)
        {
            case "list":
                ListDevices();
                return 0;
            case "watch":
                return Watch(args.Length > 1 && int.TryParse(args[1], out int seconds) ? seconds : 15);
            case "foreground":
                PrintForeground();
                return 0;
            default:
                Console.WriteLine("Usage:");
                Console.WriteLine("  DualSenseScreenshot.Diag list        List connected DualSense HID interfaces");
                Console.WriteLine("  DualSenseScreenshot.Diag watch [s]  Stream touch/button changes without sending keys");
                Console.WriteLine("  DualSenseScreenshot.Diag foreground Show the foreground process and Steam overlay detection");
                return 0;
        }
    }

    private static void ListDevices()
    {
        var devices = Ds5Monitor.EnumerateDevices();
        Console.WriteLine($"DualSense gamepad interfaces: {devices.Count}");
        foreach (var device in devices)
        {
            Console.WriteLine($"  {device.ProductName}  VID={device.VendorId:X4} PID={device.ProductId:X4} input report={device.InputReportLength} bytes");
            Console.WriteLine($"    {device.Path}");
        }
    }

    private static int Watch(int seconds)
    {
        using var monitor = new Ds5Monitor();
        var lastByDevice = new Dictionary<string, string>();

        monitor.DevicesChanged += (_, e) =>
        {
            Console.WriteLine(e.Devices.Count == 0
                ? "[device] No DualSense detected"
                : "[device] Connected: " + string.Join(", ", e.Devices.Select(d => d.ProductName)));
        };

        monitor.DeviceDisconnected += (_, e) => Console.WriteLine($"[device] Disconnected: {e.Device.ProductName}");

        monitor.ReportReceived += (_, e) =>
        {
            if (!DualSenseReportParser.TryParse(e.Report, 50, out var state)) return;

            string summary = $"touchRight={state.TouchRight} touchAny={state.TouchAny} " +
                             $"mute={state.MutePressed} click={state.TouchpadClicked} ps={state.PsPressed} fingers={state.TouchCount}";
            if (lastByDevice.TryGetValue(e.Device.Path, out string? previous) && previous == summary) return;
            lastByDevice[e.Device.Path] = summary;

            Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] {summary}  ({e.Report.Length} bytes, report 0x{e.Report[0]:X2})");
        };

        monitor.Start();
        Console.WriteLine($"Watching for {seconds} seconds (no keys will be sent). Try the right touchpad and the MUTE button...");
        Thread.Sleep(seconds * 1000);
        Console.WriteLine("Watch finished.");
        return 0;
    }

    private static void PrintForeground()
    {
        var foreground = SteamIntegration.GetForegroundInfo();
        Console.WriteLine($"Steam process running: {SteamIntegration.IsSteamRunning()}");
        if (foreground.HasWindow)
        {
            Console.WriteLine($"Foreground process: {foreground.ProcessName} (PID {foreground.ProcessId})");
            Console.WriteLine($"Steam overlay loaded in foreground process: {foreground.SteamOverlayLoaded}");
        }
        else
        {
            Console.WriteLine("No foreground window");
        }
    }
}

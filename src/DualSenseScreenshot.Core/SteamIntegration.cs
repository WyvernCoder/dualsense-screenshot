using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DualSenseScreenshot.Core;

public readonly record struct ForegroundWindowInfo(bool HasWindow, int ProcessId, string ProcessName, bool SteamOverlayLoaded)
{
    public static ForegroundWindowInfo None => new(false, 0, string.Empty, false);
}

/// <summary>
/// Read-only helpers for the Steam process and the foreground window. Steam's screenshot API
/// (ISteamScreenshots) is only available inside a Steam game process, so an external tool has to
/// go through the same overlay shortcut the player would press. These checks make sure the
/// shortcut is only sent to a window that actually has Steam's overlay renderer loaded.
/// </summary>
public static class SteamIntegration
{
    private const uint TH32CS_SNAPMODULE = 0x00000008;
    private const uint TH32CS_SNAPMODULE32 = 0x00000010;

    public static bool IsSteamRunning()
    {
        try
        {
            var processes = Process.GetProcessesByName("steam");
            try
            {
                return processes.Length > 0;
            }
            finally
            {
                foreach (var process in processes) process.Dispose();
            }
        }
        catch
        {
            return false;
        }
    }

    public static ForegroundWindowInfo GetForegroundInfo()
    {
        IntPtr window = GetForegroundWindow();
        if (window == IntPtr.Zero) return ForegroundWindowInfo.None;

        _ = GetWindowThreadProcessId(window, out uint processId);
        if (processId == 0) return ForegroundWindowInfo.None;

        string name = string.Empty;
        try
        {
            using var process = Process.GetProcessById((int)processId);
            name = process.ProcessName;
        }
        catch
        {
            // Protected or already-exited process: keep the PID but leave the name empty.
        }

        bool overlay = IsModuleLoaded(processId, "gameoverlayrenderer");
        return new ForegroundWindowInfo(true, (int)processId, name, overlay);
    }

    private static bool IsModuleLoaded(uint processId, string moduleNameFragment)
    {
        IntPtr snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPMODULE | TH32CS_SNAPMODULE32, processId);
        if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1)) return false;

        try
        {
            var entry = new MODULEENTRY32W
            {
                dwSize = (uint)Marshal.SizeOf<MODULEENTRY32W>(),
                szModule = string.Empty,
                szExePath = string.Empty,
            };

            if (!Module32FirstW(snapshot, ref entry)) return false;
            do
            {
                if (entry.szModule.Contains(moduleNameFragment, StringComparison.OrdinalIgnoreCase)) return true;
            } while (Module32NextW(snapshot, ref entry));

            return false;
        }
        finally
        {
            CloseHandle(snapshot);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MODULEENTRY32W
    {
        public uint dwSize;
        public uint th32ModuleID;
        public uint th32ProcessID;
        public uint GlblcntUsage;
        public uint ProccntUsage;
        public IntPtr modBaseAddr;
        public uint modBaseSize;
        public IntPtr hModule;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szModule;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExePath;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Module32FirstW(IntPtr snapshot, ref MODULEENTRY32W entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Module32NextW(IntPtr snapshot, ref MODULEENTRY32W entry);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}

public sealed record SenderResult(ScreenshotOutcome Outcome, string Message);

public interface IScreenshotSender
{
    SenderResult Send(Hotkey hotkey, bool requireOverlay);
}

public sealed class WindowsScreenshotSender : IScreenshotSender
{
    public SenderResult Send(Hotkey hotkey, bool requireOverlay)
    {
        hotkey = Hotkey.Normalize(hotkey);

        if (!SteamIntegration.IsSteamRunning())
        {
            return new SenderResult(ScreenshotOutcome.Suppressed, "Steam is not running; screenshot hotkey not sent");
        }

        if (requireOverlay)
        {
            var foreground = SteamIntegration.GetForegroundInfo();
            if (!foreground.HasWindow)
            {
                return new SenderResult(ScreenshotOutcome.Suppressed, "No foreground window; screenshot hotkey not sent");
            }

            if (foreground.ProcessId == Environment.ProcessId)
            {
                return new SenderResult(ScreenshotOutcome.Suppressed, "DualSense Screenshot is in the foreground; screenshot hotkey not sent");
            }

            if (!foreground.SteamOverlayLoaded)
            {
                string name = string.IsNullOrEmpty(foreground.ProcessName) ? "foreground app" : foreground.ProcessName;
                return new SenderResult(ScreenshotOutcome.Suppressed,
                    $"{name} has no Steam overlay loaded; {hotkey.DisplayName} not sent (turn off the overlay-only option to retry)");
            }
        }

        if (!WindowsKeyboardSender.TrySend(hotkey, out string error))
        {
            return new SenderResult(ScreenshotOutcome.Failed, $"Failed to send {hotkey.DisplayName}: {error}");
        }

        return new SenderResult(ScreenshotOutcome.Sent, $"Sent {hotkey.DisplayName} to the Steam overlay");
    }
}

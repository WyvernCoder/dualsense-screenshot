using Microsoft.Win32.SafeHandles;

namespace DualSenseScreenshot.Core;

public sealed record Ds5DeviceInfo(
    string Path,
    string ProductName,
    ushort VendorId,
    ushort ProductId,
    ushort InputReportLength);

public sealed class Ds5ReportEventArgs : EventArgs
{
    public Ds5ReportEventArgs(Ds5DeviceInfo device, byte[] report, long timestampMs)
    {
        Device = device;
        Report = report;
        TimestampMs = timestampMs;
    }

    public Ds5DeviceInfo Device { get; }
    public byte[] Report { get; }
    public long TimestampMs { get; }
}

public sealed class Ds5DevicesChangedEventArgs : EventArgs
{
    public Ds5DevicesChangedEventArgs(IReadOnlyList<Ds5DeviceInfo> devices) => Devices = devices;
    public IReadOnlyList<Ds5DeviceInfo> Devices { get; }
}

public sealed class Ds5DeviceEventArgs : EventArgs
{
    public Ds5DeviceEventArgs(Ds5DeviceInfo device) => Device = device;
    public Ds5DeviceInfo Device { get; }
}

/// <summary>
/// Enumerates DualSense gamepad HID collections and reads their input reports directly.
/// It never opens the controller for writing, so rumble, lights and adaptive triggers keep
/// behaving exactly as the game configures them. No Steam Input or virtual controller is used.
/// </summary>
public sealed class Ds5Monitor : IDisposable
{
    private const int ConnectTimeoutMs = 1500;
    private const int ScanIntervalMs = 400;

    private readonly object _gate = new();
    private readonly Dictionary<string, ReaderSlot> _slots = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<Ds5DeviceInfo> _connected = Array.Empty<Ds5DeviceInfo>();
    private Thread? _scanThread;
    private volatile bool _running;
    private bool _disposed;

    public event EventHandler<Ds5ReportEventArgs>? ReportReceived;
    public event EventHandler<Ds5DevicesChangedEventArgs>? DevicesChanged;
    public event EventHandler<Ds5DeviceEventArgs>? DeviceDisconnected;

    public IReadOnlyList<Ds5DeviceInfo> ConnectedDevices
    {
        get
        {
            lock (_gate) return _connected;
        }
    }

    /// <summary>One-shot enumeration used by diagnostics and tests.</summary>
    public static IReadOnlyList<Ds5DeviceInfo> EnumerateDevices() => NativeHid.EnumerateDualSense();

    public void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_running) return;
            _running = true;
            _scanThread = new Thread(ScanLoop)
            {
                IsBackground = true,
                Name = "DualSense Screenshot device scanner",
            };
            _scanThread.Start();
        }
    }

    private void ScanLoop()
    {
        while (_running)
        {
            List<Ds5DeviceInfo> found;
            try
            {
                found = NativeHid.EnumerateDualSense();
            }
            catch (Exception ex)
            {
                AppLog.Write($"Failed to enumerate DualSense: {ex.Message}");
                found = new List<Ds5DeviceInfo>();
            }

            long now = Environment.TickCount64;
            var lost = new List<Ds5DeviceInfo>();
            IReadOnlyList<Ds5DeviceInfo> snapshot;
            bool devicesChanged;

            lock (_gate)
            {
                if (!_running) break;

                // Retire readers whose handle is gone, whose device went silent, or that never
                // produced a first report. Closing the handle also unblocks a stale ReadFile.
                foreach (var (path, slot) in _slots.ToArray())
                {
                    long lastReportMs = Volatile.Read(ref slot.LastReportMs);
                    bool recent = lastReportMs != 0 && now - lastReportMs <= ConnectTimeoutMs;
                    bool starting = lastReportMs == 0 && now - slot.CreatedMs <= ConnectTimeoutMs * 2;

                    if (!slot.Alive || (!recent && !starting))
                    {
                        if (slot.Connected)
                        {
                            slot.Connected = false;
                            lost.Add(slot.Device);
                        }

                        slot.Alive = false;
                        slot.Retired = true;
                        _slots.Remove(path);
                        var handle = slot.Handle;
                        slot.Handle = null;
                        try { handle?.Dispose(); } catch { /* ignore */ }
                        continue;
                    }

                    if (recent) slot.Connected = true;
                }

                foreach (var device in found)
                {
                    if (_slots.ContainsKey(device.Path)) continue;

                    var slot = new ReaderSlot(device);
                    _slots[device.Path] = slot;
                    var thread = new Thread(() => ReadLoop(slot))
                    {
                        IsBackground = true,
                        Name = $"DualSense Screenshot reader {device.ProductId:X4}",
                    };
                    thread.Start();
                }

                var connected = _slots.Values
                    .Where(s => s.Connected)
                    .Select(s => s.Device)
                    .OrderBy(d => d.Path, StringComparer.Ordinal)
                    .ToArray();

                devicesChanged = !SameDevices(_connected, connected);
                _connected = connected;
                snapshot = connected;
            }

            foreach (var device in lost)
            {
                AppLog.Write($"Controller disconnected: {device.ProductName}");
                try { DeviceDisconnected?.Invoke(this, new Ds5DeviceEventArgs(device)); }
                catch (Exception ex) { AppLog.Write($"Controller disconnect handling failed: {ex.Message}"); }
            }

            if (devicesChanged)
            {
                AppLog.Write(snapshot.Count == 0
                    ? "No DualSense detected"
                    : "Connected: " + string.Join(", ", snapshot.Select(d => d.ProductName)));
                try { DevicesChanged?.Invoke(this, new Ds5DevicesChangedEventArgs(snapshot)); }
                catch (Exception ex) { AppLog.Write($"Device status handling failed: {ex.Message}"); }
            }

            Thread.Sleep(ScanIntervalMs);
        }
    }

    private void ReadLoop(ReaderSlot slot)
    {
        SafeFileHandle? handle = null;
        try
        {
            handle = NativeHid.OpenRead(slot.Device.Path);
            if (handle.IsInvalid)
            {
                AppLog.Write($"Could not open controller (Win32 {System.Runtime.InteropServices.Marshal.GetLastWin32Error()}): {slot.Device.ProductName}");
                return;
            }

            lock (_gate)
            {
                // The scanner may have retired this slot while CreateFile was in flight.
                if (!_running || slot.Retired) return;
                slot.Handle = handle;
            }

            // 128 bytes covers USB (64), Bluetooth full (typically 78) and any extra padding.
            var buffer = new byte[128];
            while (_running && !slot.Retired)
            {
                if (!NativeHid.TryRead(handle, buffer, out int read)) break;

                long now = Environment.TickCount64;
                Volatile.Write(ref slot.LastReportMs, now);
                var copy = buffer.AsSpan(0, read).ToArray();

                try
                {
                    ReportReceived?.Invoke(this, new Ds5ReportEventArgs(slot.Device, copy, now));
                }
                catch (Exception ex)
                {
                    // A subscriber bug must not kill the HID reader.
                    AppLog.Write($"Input handling failed: {ex.Message}");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            // Device removal and process shutdown both end up here.
        }
        catch (Exception ex)
        {
            AppLog.Write($"Controller read failed: {ex.Message}");
        }
        finally
        {
            slot.Alive = false;
            try { handle?.Dispose(); } catch { /* ignore */ }
        }
    }

    private static bool SameDevices(IReadOnlyList<Ds5DeviceInfo> a, IReadOnlyList<Ds5DeviceInfo> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (!string.Equals(a[i].Path, b[i].Path, StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _running = false;
            foreach (var slot in _slots.Values)
            {
                slot.Retired = true;
                try { slot.Handle?.Dispose(); } catch { /* ignore */ }
            }
        }

        try { _scanThread?.Join(1000); } catch { /* ignore */ }
    }

    private sealed class ReaderSlot
    {
        public ReaderSlot(Ds5DeviceInfo device)
        {
            Device = device;
            CreatedMs = Environment.TickCount64;
        }

        public Ds5DeviceInfo Device { get; }
        public long CreatedMs { get; }
        public volatile bool Alive = true;
        public volatile bool Retired;
        public volatile bool Connected;
        public long LastReportMs;
        public SafeFileHandle? Handle;
    }
}

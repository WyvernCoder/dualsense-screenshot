namespace DualSenseScreenshot.Core;

public enum ScreenshotOutcome
{
    Sent,
    Suppressed,
    Failed,
}

public sealed record ScreenshotAttempt(
    TriggerKind Kind,
    Ds5DeviceInfo Device,
    ScreenshotOutcome Outcome,
    string Message,
    long TimestampMs)
{
    public string KindLabel => Kind == TriggerKind.RightTouch ? "Right touchpad" : "MUTE button";
}

/// <summary>
/// Decodes incoming HID reports, detects trigger edges, and asks the sender to press the
/// configured Steam screenshot shortcut. Safe to call from multiple HID reader threads.
/// </summary>
public sealed class ScreenshotEngine
{
    private readonly object _gate = new();
    private readonly Dictionary<string, TriggerDetector> _detectors = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<AppSettings> _settings;
    private readonly IScreenshotSender _sender;
    private long _lastAttemptMs = long.MinValue;
    private volatile bool _paused;

    public ScreenshotEngine(Func<AppSettings> settings, IScreenshotSender sender)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _sender = sender ?? throw new ArgumentNullException(nameof(sender));
    }

    public event Action<ScreenshotAttempt>? AttemptCompleted;

    public bool IsPaused
    {
        get => _paused;
        set => _paused = value;
    }

    public void OnDeviceDisconnected(Ds5DeviceInfo device)
    {
        lock (_gate)
        {
            _detectors.Remove(device.Path);
        }
    }

    public ScreenshotAttempt? OnReport(Ds5DeviceInfo device, ReadOnlySpan<byte> report, long timestampMs)
    {
        var settings = _settings();
        if (!DualSenseReportParser.TryParse(report, settings.RightTouchThresholdPercent, out var state))
        {
            return null;
        }

        var options = TriggerOptions.FromSettings(settings);
        TriggerKind? kind;

        lock (_gate)
        {
            if (!_detectors.TryGetValue(device.Path, out var detector))
            {
                detector = new TriggerDetector();
                _detectors[device.Path] = detector;
            }

            kind = detector.Update(state, timestampMs, options);
        }

        // The detector keeps tracking while paused, so unpausing while a control is held does
        // not cause a delayed screenshot. IsPaused is checked only after the edge was consumed.
        if (kind is null || IsPaused) return null;

        lock (_gate)
        {
            // Global guard across multiple controllers. Each detector also has its own cooldown,
            // but two controllers triggering together should not produce two screenshots.
            if (settings.CooldownMs > 0 && _lastAttemptMs != long.MinValue &&
                timestampMs - _lastAttemptMs < settings.CooldownMs)
            {
                return null;
            }

            _lastAttemptMs = timestampMs;
        }

        var result = _sender.Send(Hotkey.Normalize(settings.Hotkey), settings.RequireSteamOverlay);
        var attempt = new ScreenshotAttempt(kind.Value, device, result.Outcome, result.Message, timestampMs);

        AppLog.Write($"{attempt.KindLabel} ({device.ProductName}) → {attempt.Message}");

        try
        {
            AttemptCompleted?.Invoke(attempt);
        }
        catch (Exception ex)
        {
            AppLog.Write($"Screenshot event callback failed: {ex.Message}");
        }

        return attempt;
    }
}

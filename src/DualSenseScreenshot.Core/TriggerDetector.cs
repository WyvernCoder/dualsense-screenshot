namespace DualSenseScreenshot.Core;

public enum TriggerKind
{
    RightTouch,
    Mute,
}

public sealed record TriggerOptions(bool EnableRightTouch, bool EnableMute, int CooldownMs)
{
    public static TriggerOptions FromSettings(AppSettings settings) =>
        new(settings.EnableRightTouch, settings.EnableMute, settings.CooldownMs);
}

/// <summary>
/// Turns a stream of decoded controller states into screenshot trigger events.
/// Triggers are edge-based: holding a button or keeping a finger on the pad fires only once.
/// The first report primes the previous state without firing, so a control held during
/// connection/reconnection does not take an unexpected screenshot.
/// </summary>
public sealed class TriggerDetector
{
    private bool _previousRight;
    private bool _previousMute;
    private bool _primed;
    private long _lastTriggerMs = long.MinValue;

    public TriggerKind? Update(in DualSenseState state, long nowMs, TriggerOptions options)
    {
        bool rightEdge = state.TouchRight && !_previousRight;
        bool muteEdge = state.MutePressed && !_previousMute;

        _previousRight = state.TouchRight;
        _previousMute = state.MutePressed;

        if (!_primed)
        {
            _primed = true;
            return null;
        }

        TriggerKind? candidate = null;
        if (options.EnableRightTouch && rightEdge)
        {
            candidate = TriggerKind.RightTouch;
        }
        else if (options.EnableMute && muteEdge)
        {
            candidate = TriggerKind.Mute;
        }

        // If both changed in the same report, the right-touch edge wins and the mute edge is
        // consumed. That is preferable to firing two screenshots from one physical gesture.
        if (candidate is null) return null;

        if (options.CooldownMs > 0 && _lastTriggerMs != long.MinValue &&
            nowMs - _lastTriggerMs < options.CooldownMs)
        {
            return null;
        }

        _lastTriggerMs = nowMs;
        return candidate;
    }

    public void Reset()
    {
        _previousRight = false;
        _previousMute = false;
        _primed = false;
        _lastTriggerMs = long.MinValue;
    }
}

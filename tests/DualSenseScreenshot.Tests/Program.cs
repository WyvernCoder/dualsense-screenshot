using DualSenseScreenshot.Core;

namespace DualSenseScreenshot.Tests;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    private static int Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        AppLog.LogPath = Path.Combine(Path.GetTempPath(), "DualSenseScreenshot.Tests", $"test-{Environment.ProcessId}.log");
        Run("parser: idle USB report", ParserIdleUsb);
        Run("parser: left touch does not count as right", ParserLeftTouch);
        Run("parser: right-half boundary is x=960", ParserTouchBoundary);
        Run("parser: any finger in the right half wins", ParserSecondFingerRight);
        Run("parser: mute, click and PS bits", ParserButtonBits);
        Run("parser: Bluetooth full report (0x31) offsets", ParserBluetoothFull);
        Run("parser: Bluetooth short report (0x01) has no touch", ParserBluetoothShort);
        Run("parser: rejects wrong report IDs and short buffers", ParserRejectsInvalid);
        Run("parser: custom right threshold", ParserCustomThreshold);
        Run("detector: first report only primes", DetectorFirstReportPrimes);
        Run("detector: right-touch tap fires once", DetectorRightTouchEdge);
        Run("detector: mute press fires once", DetectorMuteEdge);
        Run("detector: control held at connection does not fire", DetectorHeldAtConnection);
        Run("detector: disabled feature can be enabled without a stale edge", DetectorEnableWhileHeld);
        Run("detector: cooldown suppresses rapid retaps", DetectorCooldown);
        Run("detector: simultaneous edges fire one screenshot", DetectorSimultaneousEdges);
        Run("hotkey: default and modifiers", HotkeyFormatting);
        Run("hotkey: F12 event sequence", HotkeyF12Sequence);
        Run("hotkey: Ctrl+Shift+F12 event sequence", HotkeyModifiedSequence);
        Run("hotkey: Delete is an extended key", HotkeyExtendedKey);
        Run("hotkey: capture helper normalizes modifier-only input", HotkeyCapture);
        Run("engine: sends configured hotkey and reports trigger", EngineSends);
        Run("engine: paused consumes edges without sending", EnginePaused);
        Run("engine: ignores non-DualSense reports", EngineIgnoresInvalid);
        Run("engine: virtual controller sender sees overlay requirement", EnginePassesSettings);
        Run("engine: two controllers in one instant produce one screenshot", EngineGlobalCooldown);
        Run("engine: disconnect resets detector state", EngineDisconnectReset);
        Run("engine: invalid stored hotkey falls back to F12", EngineNormalizesHotkey);
        Run("engine: both trigger features disabled sends nothing", EngineAllTriggersDisabled);
        Run("settings: normalize clamps values", SettingsNormalize);
        Run("settings: hotkey JSON omits computed properties", SettingsJsonShape);
        Run("Steam integration: module enumeration can see coreclr.dll", SteamModuleEnumeration);

        Console.WriteLine();
        Console.WriteLine($"Passed: {_passed}, Failed: {_failed}");
        return _failed == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.WriteLine($"PASS  {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine($"FAIL  {name}");
            Console.WriteLine($"      {ex.Message}");
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"{what}: expected {expected}, got {actual}");
    }

    // ---------- report builders ----------

    private static byte[] UsbReport(
        (bool active, int id, int x, int y)[]? touches = null,
        bool mute = false,
        bool click = false,
        bool ps = false)
    {
        var report = new byte[64];
        report[0] = 0x01;
        report[10] = (byte)((mute ? 0x04 : 0) | (click ? 0x02 : 0) | (ps ? 0x01 : 0));
        WriteTouchPair(report, 33, touches);
        return report;
    }

    private static byte[] BluetoothFullReport(
        (bool active, int id, int x, int y)[]? touches = null,
        bool mute = false)
    {
        var report = new byte[78];
        report[0] = 0x31;
        report[1] = 0x05; // sequence
        report[11] = (byte)(mute ? 0x04 : 0);
        WriteTouchPair(report, 34, touches);
        return report;
    }

    private static byte[] BluetoothShortReport(bool mute = false)
    {
        var report = new byte[10];
        report[0] = 0x01;
        report[7] = (byte)(mute ? 0x04 : 0);
        return report;
    }

    private static void WriteTouchPair(byte[] report, int offset, (bool active, int id, int x, int y)[]? touches)
    {
        for (int i = 0; i < 2; i++)
        {
            int p = offset + i * 4;
            report[p] = 0x80; // inactive
            report[p + 1] = 0;
            report[p + 2] = 0;
            report[p + 3] = 0;
        }

        if (touches is null) return;
        for (int i = 0; i < Math.Min(2, touches.Length); i++)
        {
            var t = touches[i];
            if (!t.active) continue;
            int p = offset + i * 4;
            // Active contacts have bit 7 clear; inactive slots keep the 0x80 written above.
            report[p] = (byte)(t.id & 0x7F);
            report[p + 1] = (byte)(t.x & 0xFF);
            report[p + 2] = (byte)(((t.x >> 8) & 0x0F) | ((t.y & 0x0F) << 4));
            report[p + 3] = (byte)((t.y >> 4) & 0xFF);
        }
    }

    // ---------- parser tests ----------

    private static void ParserIdleUsb()
    {
        Check(DualSenseReportParser.TryParse(UsbReport(), 50, out var state), "idle report should parse");
        Check(!state.TouchAny && !state.TouchRight && !state.MutePressed && !state.TouchpadClicked && !state.PsPressed, "idle flags");
        Equal(0, state.TouchCount, "touch count");
        Equal((byte)0x01, state.ReportId, "report id");
    }

    private static void ParserLeftTouch()
    {
        Check(DualSenseReportParser.TryParse(UsbReport(new[] { (true, 0, 400, 500) }), 50, out var state), "parse");
        Check(state.TouchAny, "any touch");
        Check(!state.TouchRight, "left touch must not be right");
        Equal(1, state.TouchCount, "count");
    }

    private static void ParserTouchBoundary()
    {
        Check(DualSenseReportParser.TryParse(UsbReport(new[] { (true, 0, 959, 100) }), 50, out var before), "parse 959");
        Check(!before.TouchRight, "959 is left of center");
        Check(DualSenseReportParser.TryParse(UsbReport(new[] { (true, 0, 960, 100) }), 50, out var at), "parse 960");
        Check(at.TouchRight, "960 belongs to the right half");
        Check(DualSenseReportParser.TryParse(UsbReport(new[] { (true, 0, 1919, 1079) }), 50, out var edge), "parse 1919");
        Check(edge.TouchRight, "1919 is right");
    }

    private static void ParserSecondFingerRight()
    {
        var report = UsbReport(new[] { (true, 3, 200, 200), (true, 7, 1500, 600) });
        Check(DualSenseReportParser.TryParse(report, 50, out var state), "parse");
        Check(state.TouchAny && state.TouchRight, "second finger on the right triggers right");
        Equal(2, state.TouchCount, "count");
    }

    private static void ParserButtonBits()
    {
        Check(DualSenseReportParser.TryParse(UsbReport(mute: true), 50, out var muteOnly), "parse mute");
        Check(muteOnly.MutePressed && !muteOnly.TouchpadClicked && !muteOnly.PsPressed, "only mute");
        Check(DualSenseReportParser.TryParse(UsbReport(click: true, ps: true), 50, out var others), "parse click+ps");
        Check(!others.MutePressed && others.TouchpadClicked && others.PsPressed, "click and ps");
    }

    private static void ParserBluetoothFull()
    {
        var report = BluetoothFullReport(new[] { (true, 1, 1200, 300) }, mute: true);
        Check(DualSenseReportParser.TryParse(report, 50, out var state), "parse BT full");
        Check(state.TouchRight && state.TouchAny && state.MutePressed, "BT full right + mute");
        Equal((byte)0x31, state.ReportId, "BT report id");
    }

    private static void ParserBluetoothShort()
    {
        Check(DualSenseReportParser.TryParse(BluetoothShortReport(mute: true), 50, out var state), "parse BT short");
        Check(state.MutePressed, "BT short mute");
        Check(!state.TouchAny && !state.TouchRight, "BT short has no touch");
    }

    private static void ParserRejectsInvalid()
    {
        Check(!DualSenseReportParser.TryParse(ReadOnlySpan<byte>.Empty, 50, out _), "empty buffer");
        Check(!DualSenseReportParser.TryParse(new byte[7], 50, out _), "too short");
        Check(!DualSenseReportParser.TryParse(new byte[] { 0x11, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, 50, out _), "wrong report id");
        Check(!DualSenseReportParser.TryParse(new byte[] { 0x31, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, 50, out _), "0x31 without buttons");
        var wrongId64 = UsbReport();
        wrongId64[0] = 0x05;
        Check(!DualSenseReportParser.TryParse(wrongId64, 50, out _), "64-byte report with unknown id");
    }

    private static void ParserCustomThreshold()
    {
        Check(DualSenseReportParser.TryParse(UsbReport(new[] { (true, 0, 1500, 0) }), 75, out var state), "parse");
        // 75% of 1920 is 1440, so 1500 is in the right region for this threshold.
        Check(state.TouchRight, "x=1500 is right of 75% threshold (1440)");
        Check(DualSenseReportParser.TryParse(UsbReport(new[] { (true, 0, 1400, 0) }), 75, out var left), "parse left");
        Check(!left.TouchRight, "x=1400 is left of 75% threshold");
    }

    // ---------- detector tests ----------

    private static DualSenseState State(bool right = false, bool mute = false) =>
        new(right, right, mute, false, false, right ? 1 : 0, 0x01);

    private static readonly TriggerOptions AllOn = new(true, true, 300);

    private static void DetectorFirstReportPrimes()
    {
        var detector = new TriggerDetector();
        Check(detector.Update(State(right: true), 0, AllOn) is null, "held right touch at attach must not fire");
        Check(detector.Update(State(right: true), 100, AllOn) is null, "holding must not repeat");
        Check(detector.Update(State(), 200, AllOn) is null, "release");
        Check(detector.Update(State(right: true), 500, AllOn) == TriggerKind.RightTouch, "fresh tap fires");
    }

    private static void DetectorRightTouchEdge()
    {
        var detector = new TriggerDetector();
        detector.Update(State(), 0, AllOn);
        Check(detector.Update(State(right: true), 50, AllOn) == TriggerKind.RightTouch, "rising edge");
        Check(detector.Update(State(right: true), 100, AllOn) is null, "still held");
        Check(detector.Update(State(), 150, AllOn) is null, "release");
        Check(detector.Update(State(right: true), 400, AllOn) == TriggerKind.RightTouch, "second tap after cooldown");
    }

    private static void DetectorMuteEdge()
    {
        var detector = new TriggerDetector();
        detector.Update(State(), 0, AllOn);
        Check(detector.Update(State(mute: true), 50, AllOn) == TriggerKind.Mute, "mute edge");
        Check(detector.Update(State(mute: true), 100, AllOn) is null, "mute held");
        Check(detector.Update(State(), 150, AllOn) is null, "mute release");
    }

    private static void DetectorHeldAtConnection()
    {
        var detector = new TriggerDetector();
        Check(detector.Update(State(mute: true), 0, AllOn) is null, "mute held at attach primes");
        Check(detector.Update(State(), 50, AllOn) is null, "release");
        Check(detector.Update(State(mute: true), 400, AllOn) == TriggerKind.Mute, "new press fires");
    }

    private static void DetectorEnableWhileHeld()
    {
        var detector = new TriggerDetector();
        detector.Update(State(), 0, AllOn);
        var rightDisabled = new TriggerOptions(false, true, 300);
        Check(detector.Update(State(right: true), 50, rightDisabled) is null, "disabled right touch");
        Check(detector.Update(State(right: true), 100, AllOn) is null, "enabling while held must not fire");
        Check(detector.Update(State(), 150, AllOn) is null, "release");
        Check(detector.Update(State(right: true), 400, AllOn) == TriggerKind.RightTouch, "new gesture fires");
    }

    private static void DetectorCooldown()
    {
        var detector = new TriggerDetector();
        detector.Update(State(), 0, AllOn);
        Check(detector.Update(State(right: true), 100, AllOn) == TriggerKind.RightTouch, "first");
        detector.Update(State(), 120, AllOn);
        Check(detector.Update(State(right: true), 200, AllOn) is null, "retap inside cooldown");
        detector.Update(State(), 220, AllOn);
        Check(detector.Update(State(right: true), 400, AllOn) == TriggerKind.RightTouch, "retap after cooldown");
    }

    private static void DetectorSimultaneousEdges()
    {
        var detector = new TriggerDetector();
        detector.Update(State(), 0, AllOn);
        Check(detector.Update(State(right: true, mute: true), 100, AllOn) == TriggerKind.RightTouch, "right wins");
        Check(detector.Update(State(right: true, mute: true), 150, AllOn) is null, "both still held");
        detector.Update(State(), 200, AllOn);
        Check(detector.Update(State(mute: true), 500, AllOn) == TriggerKind.Mute, "later mute press works");
    }

    // ---------- hotkey tests ----------

    private static void HotkeyFormatting()
    {
        Equal("F12", Hotkey.Default.DisplayName, "default display");
        var hotkey = new Hotkey(0x7B, HotkeyModifiers.Control | HotkeyModifiers.Shift);
        Equal("Ctrl+Shift+F12", hotkey.DisplayName, "modified display");
        Check(hotkey.IsValid, "modified F12 valid");
        Check(!new Hotkey(0xA2, HotkeyModifiers.None).IsValid, "modifier-only invalid");
        Equal(Hotkey.Default, Hotkey.Normalize(new Hotkey(0, HotkeyModifiers.None)), "invalid normalizes to default");
        Equal("Delete", Hotkey.VirtualKeyName(0x2E), "delete name");
        Equal("F9", Hotkey.VirtualKeyName(0x78), "F9 name");
    }

    private static void HotkeyF12Sequence()
    {
        var seq = HotkeySequence.Build(Hotkey.Default);
        Equal(2, seq.Length, "F12 down/up");
        Check(seq[0] == new KeyEventSpec(0x7B, false, false), "F12 down");
        Check(seq[1] == new KeyEventSpec(0x7B, true, false), "F12 up");
    }

    private static void HotkeyModifiedSequence()
    {
        var hotkey = new Hotkey(0x7B, HotkeyModifiers.Control | HotkeyModifiers.Shift);
        var seq = HotkeySequence.Build(hotkey);
        Equal(6, seq.Length, "two modifiers + key");
        Equal(HotkeySequence.VkControl, seq[0].VirtualKey, "ctrl down first");
        Check(!seq[0].KeyUp, "ctrl down");
        Equal(HotkeySequence.VkShift, seq[1].VirtualKey, "shift down second");
        Equal(0x7B, seq[2].VirtualKey, "key down");
        Equal(0x7B, seq[3].VirtualKey, "key up");
        Check(seq[3].KeyUp, "key up flag");
        Equal(HotkeySequence.VkShift, seq[4].VirtualKey, "shift up");
        Check(seq[4].KeyUp, "shift up flag");
        Equal(HotkeySequence.VkControl, seq[5].VirtualKey, "ctrl up last");
    }

    private static void HotkeyExtendedKey()
    {
        var seq = HotkeySequence.Build(new Hotkey(0x2E, HotkeyModifiers.None));
        Check(seq[0].Extended && seq[1].Extended, "Delete needs extended flag");
        Check(HotkeySequence.IsExtendedKey(0x27), "right arrow extended");
        Check(!HotkeySequence.IsExtendedKey(0x7B), "F12 not extended");
    }

    private static void HotkeyCapture()
    {
        var h = Hotkey.FromCapture(0x7B, control: true, alt: false, shift: true);
        Equal("Ctrl+Shift+F12", h.DisplayName, "captured display");
        Equal(Hotkey.Default, Hotkey.FromCapture(0xA2, false, false, false), "modifier-only capture falls back safely");
    }

    // ---------- engine tests ----------

    private sealed class FakeSender : IScreenshotSender
    {
        public int Calls;
        public Hotkey LastHotkey;
        public bool LastRequireOverlay;
        public SenderResult Result = new(ScreenshotOutcome.Sent, "sent");

        public SenderResult Send(Hotkey hotkey, bool requireOverlay)
        {
            Calls++;
            LastHotkey = hotkey;
            LastRequireOverlay = requireOverlay;
            return Result;
        }
    }

    private static readonly Ds5DeviceInfo Device = new(@"\\?\hid#test", "DualSense Wireless Controller", 0x054C, 0x0CE6, 64);

    private static AppSettings Settings(Action<AppSettings>? configure = null)
    {
        var settings = new AppSettings { CooldownMs = 300 };
        configure?.Invoke(settings);
        return settings.Normalize();
    }

    private static void EngineSends()
    {
        var settings = Settings(s => s.Hotkey = new Hotkey(0x2E, HotkeyModifiers.None));
        var sender = new FakeSender();
        var engine = new ScreenshotEngine(() => settings, sender);
        int events = 0;
        engine.AttemptCompleted += _ => events++;

        Check(engine.OnReport(Device, UsbReport(), 0) is null, "prime");
        var attempt = engine.OnReport(Device, UsbReport(new[] { (true, 0, 1200, 100) }), 100);
        Check(attempt != null, "attempt expected");
        Equal(TriggerKind.RightTouch, attempt!.Kind, "kind");
        Equal(ScreenshotOutcome.Sent, attempt.Outcome, "outcome");
        Equal(1, sender.Calls, "sender calls");
        Equal((Hotkey)new Hotkey(0x2E, HotkeyModifiers.None), sender.LastHotkey, "hotkey passed");
        Equal("sent", attempt.Message, "message passed through");
        Equal(1, events, "event count");
        Check(engine.OnReport(Device, UsbReport(new[] { (true, 0, 1200, 100) }), 200) is null, "held no retrigger");
        Equal(1, sender.Calls, "still one sender call");
    }

    private static void EnginePaused()
    {
        var settings = Settings();
        var sender = new FakeSender();
        var engine = new ScreenshotEngine(() => settings, sender) { IsPaused = true };

        engine.OnReport(Device, UsbReport(), 0);
        Check(engine.OnReport(Device, UsbReport(new[] { (true, 0, 1200, 100) }), 100) is null, "paused suppresses");
        Equal(0, sender.Calls, "no sender while paused");

        engine.IsPaused = false;
        Check(engine.OnReport(Device, UsbReport(new[] { (true, 0, 1200, 100) }), 150) is null, "edge consumed while paused");
        engine.OnReport(Device, UsbReport(), 160);
        Check(engine.OnReport(Device, UsbReport(new[] { (true, 0, 1200, 100) }), 500) != null, "new tap after unpause");
        Equal(1, sender.Calls, "one sender call after unpause");
    }

    private static void EngineIgnoresInvalid()
    {
        var settings = Settings();
        var sender = new FakeSender();
        var engine = new ScreenshotEngine(() => settings, sender);
        var vendor = new byte[64];
        vendor[0] = 0x11;
        Check(engine.OnReport(Device, vendor, 0) is null, "unknown report");
        Check(engine.OnReport(Device, new byte[] { 0x01, 0, 0, 0, 0, 0, 0 }, 100) is null, "short report");
        Check(engine.OnReport(Device, UsbReport(mute: true), 200) is null, "first valid mutes-only primes");
        Equal(0, sender.Calls, "never sent");
    }

    private static void EnginePassesSettings()
    {
        var settings = Settings(s => { s.RequireSteamOverlay = false; s.EnableMute = false; });
        var sender = new FakeSender { Result = new SenderResult(ScreenshotOutcome.Suppressed, "blocked") };
        var engine = new ScreenshotEngine(() => settings, sender);

        engine.OnReport(Device, UsbReport(), 0);
        Check(engine.OnReport(Device, UsbReport(mute: true), 100) is null, "mute disabled");
        Equal(0, sender.Calls, "disabled mute not sent");

        var attempt = engine.OnReport(Device, UsbReport(new[] { (true, 0, 1500, 0) }), 200);
        Check(attempt != null, "right touch sent");
        Equal(false, sender.LastRequireOverlay, "require overlay false");
        Equal(ScreenshotOutcome.Suppressed, attempt!.Outcome, "sender outcome passes through");
    }

    private static void EngineGlobalCooldown()
    {
        var device2 = Device with { Path = @"\\?\hid#test2" };
        var settings = Settings();
        var sender = new FakeSender();
        var engine = new ScreenshotEngine(() => settings, sender);

        var prime = UsbReport();
        var touch = UsbReport(new[] { (true, 0, 1200, 100) });
        engine.OnReport(Device, prime, 0);
        engine.OnReport(device2, prime, 0);
        Check(engine.OnReport(Device, touch, 100) != null, "first controller sends");
        Check(engine.OnReport(device2, touch, 105) is null, "second controller inside global cooldown is dropped");
        Equal(1, sender.Calls, "one screenshot total");
    }

    private static void EngineDisconnectReset()
    {
        var settings = Settings();
        var sender = new FakeSender();
        var engine = new ScreenshotEngine(() => settings, sender);

        engine.OnReport(Device, UsbReport(), 0);
        Check(engine.OnReport(Device, UsbReport(new[] { (true, 0, 1200, 100) }), 100) != null, "first touch sends");
        engine.OnReport(Device, UsbReport(), 150);
        engine.OnDeviceDisconnected(Device);

        Check(engine.OnReport(Device, UsbReport(new[] { (true, 0, 1200, 100) }), 1000) is null, "held touch at reconnect primes");
        Check(engine.OnReport(Device, UsbReport(), 1010) is null, "release");
        Check(engine.OnReport(Device, UsbReport(new[] { (true, 0, 1200, 100) }), 1400) != null, "new touch sends");
        Equal(2, sender.Calls, "two total sender calls");
    }

    private static void EngineNormalizesHotkey()
    {
        var settings = Settings(s => s.Hotkey = new Hotkey(0, HotkeyModifiers.None));
        // Bypass Normalize to simulate a hand-edited JSON file with an invalid shortcut.
        settings.Hotkey = new Hotkey(0, HotkeyModifiers.None);
        var sender = new FakeSender();
        var engine = new ScreenshotEngine(() => settings, sender);

        engine.OnReport(Device, UsbReport(), 0);
        Check(engine.OnReport(Device, UsbReport(mute: true), 100) != null, "mute sends");
        Equal((Hotkey)Hotkey.Default, sender.LastHotkey, "invalid hotkey falls back to F12");
    }

    private static void SteamModuleEnumeration()
    {
        // IsModuleLoaded is the overlay guard's low-level check. Probe the current process's
        // module list to make sure the Toolhelp struct layout works before trusting a "false"
        // result for a game to mean "Steam overlay not loaded".
        var method = typeof(SteamIntegration).GetMethod("IsModuleLoaded",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Check(method != null, "IsModuleLoaded not found");
        bool found = (bool)method!.Invoke(null, new object[] { (uint)Environment.ProcessId, "coreclr" })!;
        Check(found, "coreclr.dll should be in this process's module list");
        bool missing = (bool)method.Invoke(null, new object[] { (uint)Environment.ProcessId, "definitely-not-a-module" })!;
        Check(!missing, "fake module should not be found");
        var info = SteamIntegration.GetForegroundInfo();
        Check(info.ProcessId >= 0, "foreground query should not throw");
    }

    private static void EngineAllTriggersDisabled()
    {
        var settings = Settings(s => { s.EnableRightTouch = false; s.EnableMute = false; });
        var sender = new FakeSender();
        var engine = new ScreenshotEngine(() => settings, sender);

        engine.OnReport(Device, UsbReport(), 0);
        Check(engine.OnReport(Device, UsbReport(new[] { (true, 0, 1200, 0) }, mute: true), 100) is null, "both disabled");
        engine.OnReport(Device, UsbReport(), 150);
        Check(engine.OnReport(Device, UsbReport(new[] { (true, 0, 1200, 0) }), 500) is null, "right disabled");
        engine.OnReport(Device, UsbReport(), 550);
        Check(engine.OnReport(Device, UsbReport(mute: true), 900) is null, "mute disabled");
        Equal(0, sender.Calls, "never sent");
    }

    private static void SettingsJsonShape()
    {
        string json = System.Text.Json.JsonSerializer.Serialize(new Hotkey(0x7B, HotkeyModifiers.Control));
        Check(!json.Contains("IsValid", StringComparison.Ordinal), "computed IsValid must not be persisted");
        Check(!json.Contains("DisplayName", StringComparison.Ordinal), "computed DisplayName must not be persisted");
        var roundTrip = System.Text.Json.JsonSerializer.Deserialize<Hotkey>(json,
            new System.Text.Json.JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } });
        Equal((Hotkey)new Hotkey(0x7B, HotkeyModifiers.Control), roundTrip, "hotkey JSON round trip");
    }

    private static void SettingsNormalize()
    {
        var s = new AppSettings
        {
            RightTouchThresholdPercent = 5,
            CooldownMs = 99999,
            Hotkey = new Hotkey(0xA2, HotkeyModifiers.None),
        }.Normalize();
        Equal(10, s.RightTouchThresholdPercent, "threshold clamp low");
        Equal(5000, s.CooldownMs, "cooldown clamp high");
        Equal((Hotkey)Hotkey.Default, s.Hotkey, "invalid hotkey");
        var s2 = new AppSettings { RightTouchThresholdPercent = 200, CooldownMs = -1 }.Normalize();
        Equal(90, s2.RightTouchThresholdPercent, "threshold clamp high");
        Equal(0, s2.CooldownMs, "cooldown clamp low");
    }
}

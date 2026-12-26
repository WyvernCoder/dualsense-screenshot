namespace DualSenseScreenshot.Core;

/// <summary>Decoded values from one DualSense input report that matter for screenshot triggers.</summary>
public readonly record struct DualSenseState(
    bool TouchRight,
    bool TouchAny,
    bool MutePressed,
    bool TouchpadClicked,
    bool PsPressed,
    int TouchCount,
    byte ReportId);

/// <summary>
/// Parses DualSense HID input reports as delivered by the Windows HID class driver.
/// Layout reference: Linux hid-playstation and RetroArch's connect_ps5.c.
/// </summary>
public static class DualSenseReportParser
{
    public const int TouchpadWidth = 1920;
    public const int TouchpadHeight = 1080;

    // Report IDs and payload requirements.
    private const byte ReportUsb = 0x01;
    private const byte ReportBluetoothFull = 0x31;

    /// <summary>
    /// Tries to decode a report. Returns false for reports that are not DualSense input
    /// reports or that are too short to safely read.
    /// </summary>
    public static bool TryParse(ReadOnlySpan<byte> report, int rightThresholdPercent, out DualSenseState state)
    {
        state = default;
        if (report.Length < 8) return false;

        int buttonsOffset;
        int touchOffset = -1;

        switch (report[0])
        {
            case ReportUsb when report.Length >= 64:
                // USB full report: [0] report id, [8..10] buttons, [33..40] touch points.
                buttonsOffset = 8;
                touchOffset = 33;
                break;

            case ReportBluetoothFull when report.Length >= 12:
                // Bluetooth full report 0x31 has one extra sequence byte before the USB body.
                buttonsOffset = 9;
                if (report.Length >= 42) touchOffset = 34;
                break;

            case ReportUsb:
                // Short Bluetooth report 0x01: no motion and no touch data, buttons start earlier.
                buttonsOffset = 5;
                break;

            default:
                return false;
        }

        if (report.Length < buttonsOffset + 3) return false;

        var buttons2 = report[buttonsOffset + 2];
        bool mute = (buttons2 & 0x04) != 0;
        bool click = (buttons2 & 0x02) != 0;
        bool ps = (buttons2 & 0x01) != 0;

        bool touchAny = false;
        bool touchRight = false;
        int touchCount = 0;

        if (touchOffset >= 0 && report.Length >= touchOffset + 8)
        {
            int threshold = Math.Clamp(rightThresholdPercent, 0, 100) * TouchpadWidth / 100;

            for (int i = 0; i < 2; i++)
            {
                int p = touchOffset + i * 4;
                byte contact = report[p];
                // Bit 7 set means "inactive"; IDs with the high bit clear are active fingers.
                if ((contact & 0x80) != 0) continue;

                int x = report[p + 1] | ((report[p + 2] & 0x0F) << 8);
                touchCount++;
                touchAny = true;
                if (x >= threshold) touchRight = true;
            }
        }

        state = new DualSenseState(
            TouchRight: touchRight,
            TouchAny: touchAny,
            MutePressed: mute,
            TouchpadClicked: click,
            PsPressed: ps,
            TouchCount: touchCount,
            ReportId: report[0]);
        return true;
    }
}

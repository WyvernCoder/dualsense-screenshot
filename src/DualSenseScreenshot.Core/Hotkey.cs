using System.Text.Json.Serialization;

namespace DualSenseScreenshot.Core;

[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Control = 1,
    Alt = 2,
    Shift = 4,
}

/// <summary>The keyboard shortcut that Steam uses for screenshots.</summary>
public readonly record struct Hotkey(int VirtualKey, HotkeyModifiers Modifiers)
{
    public const int DefaultVirtualKey = 0x7B; // F12

    public static Hotkey Default => new(DefaultVirtualKey, HotkeyModifiers.None);

    [JsonIgnore]
    public bool IsValid
    {
        get
        {
            if (VirtualKey <= 0 || VirtualKey > 0xFE) return false;
            // Modifier-only keys, Windows keys and mouse buttons are not useful screenshot shortcuts.
            if (VirtualKey is >= 0x10 and <= 0x12 or >= 0xA0 and <= 0xA5 or 0x5B or 0x5C) return false;
            return (Modifiers & ~(HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift)) == 0;
        }
    }

    [JsonIgnore]
    public string DisplayName
    {
        get
        {
            var parts = new List<string>(4);
            if (Modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add("Ctrl");
            if (Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
            if (Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
            parts.Add(VirtualKeyName(VirtualKey));
            return string.Join("+", parts);
        }
    }

    public override string ToString() => DisplayName;

    public static Hotkey Normalize(Hotkey candidate) => candidate.IsValid ? candidate : Default;

    public static Hotkey FromCapture(int virtualKey, bool control, bool alt, bool shift)
    {
        var modifiers = HotkeyModifiers.None;
        if (control) modifiers |= HotkeyModifiers.Control;
        if (alt) modifiers |= HotkeyModifiers.Alt;
        if (shift) modifiers |= HotkeyModifiers.Shift;
        return Normalize(new Hotkey(virtualKey, modifiers));
    }

    public static string VirtualKeyName(int virtualKey) => virtualKey switch
    {
        >= 0x70 and <= 0x87 => $"F{virtualKey - 0x6F}",
        0x08 => "Backspace",
        0x09 => "Tab",
        0x0D => "Enter",
        0x13 => "Pause",
        0x1B => "Esc",
        0x20 => "Space",
        0x21 => "PageUp",
        0x22 => "PageDown",
        0x23 => "End",
        0x24 => "Home",
        0x25 => "Left",
        0x26 => "Up",
        0x27 => "Right",
        0x28 => "Down",
        0x2C => "PrintScreen",
        0x2D => "Insert",
        0x2E => "Delete",
        0x90 => "NumLock",
        0x91 => "ScrollLock",
        >= 0x30 and <= 0x39 => ((char)virtualKey).ToString(),
        >= 0x41 and <= 0x5A => ((char)virtualKey).ToString(),
        >= 0x60 and <= 0x69 => $"Num{virtualKey - 0x60}",
        _ => $"VK_{virtualKey:X2}",
    };
}

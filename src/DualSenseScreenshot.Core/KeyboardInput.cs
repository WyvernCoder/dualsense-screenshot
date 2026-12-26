using System.Runtime.InteropServices;

namespace DualSenseScreenshot.Core;

/// <summary>One keyboard event in a SendInput sequence.</summary>
public readonly record struct KeyEventSpec(int VirtualKey, bool KeyUp, bool Extended);

/// <summary>Builds the modifier-down / key / modifier-up sequence for the configured shortcut.</summary>
public static class HotkeySequence
{
    public const int VkShift = 0xA0;
    public const int VkControl = 0xA2;
    public const int VkAlt = 0xA4;

    public static KeyEventSpec[] Build(Hotkey hotkey)
    {
        if (!hotkey.IsValid) hotkey = Hotkey.Default;

        var modifiers = new List<int>(3);
        if (hotkey.Modifiers.HasFlag(HotkeyModifiers.Control)) modifiers.Add(VkControl);
        if (hotkey.Modifiers.HasFlag(HotkeyModifiers.Alt)) modifiers.Add(VkAlt);
        if (hotkey.Modifiers.HasFlag(HotkeyModifiers.Shift)) modifiers.Add(VkShift);

        var events = new List<KeyEventSpec>(modifiers.Count * 2 + 2);
        foreach (int modifier in modifiers)
        {
            events.Add(new KeyEventSpec(modifier, KeyUp: false, Extended: false));
        }

        events.Add(new KeyEventSpec(hotkey.VirtualKey, KeyUp: false, IsExtendedKey(hotkey.VirtualKey)));
        events.Add(new KeyEventSpec(hotkey.VirtualKey, KeyUp: true, IsExtendedKey(hotkey.VirtualKey)));

        for (int i = modifiers.Count - 1; i >= 0; i--)
        {
            events.Add(new KeyEventSpec(modifiers[i], KeyUp: true, Extended: false));
        }

        return events.ToArray();
    }

    public static bool IsExtendedKey(int virtualKey) => virtualKey is
        0x21 or 0x22 or 0x23 or 0x24 or // page up/down, end, home
        0x25 or 0x26 or 0x27 or 0x28 or // arrows
        0x2C or 0x2D or 0x2E or         // print screen, insert, delete
        0x5B or 0x5C or 0x5D or         // Windows / apps keys
        0x90 or 0xA3 or 0xA5;           // num lock, right control / alt
}

/// <summary>Injects the shortcut as a real keyboard input so Steam's overlay sees it like a physical F12.</summary>
public static class WindowsKeyboardSender
{
    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const uint MAPVK_VK_TO_VSC = 0;

    public static bool TrySend(Hotkey hotkey, out string error)
    {
        var sequence = HotkeySequence.Build(hotkey);
        var inputs = new INPUT[sequence.Length];

        for (int i = 0; i < sequence.Length; i++)
        {
            var spec = sequence[i];
            uint flags = 0;
            if (spec.KeyUp) flags |= KEYEVENTF_KEYUP;
            if (spec.Extended) flags |= KEYEVENTF_EXTENDEDKEY;

            inputs[i] = new INPUT
            {
                type = INPUT_KEYBOARD,
                U = new InputUnion
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = (ushort)spec.VirtualKey,
                        wScan = (ushort)MapVirtualKey((uint)spec.VirtualKey, MAPVK_VK_TO_VSC),
                        dwFlags = flags,
                        time = 0,
                        dwExtraInfo = IntPtr.Zero,
                    },
                },
            };
        }

        uint sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
        if (sent != inputs.Length)
        {
            int win32Error = Marshal.GetLastWin32Error();
            error = win32Error != 0
                ? $"SendInput wrote only {sent}/{inputs.Length} events (Win32 {win32Error})"
                : $"SendInput wrote only {sent}/{inputs.Length} events";
            return false;
        }

        error = string.Empty;
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint numberOfInputs, [In] INPUT[] inputs, int sizeOfInputStructure);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint code, uint mapType);
}

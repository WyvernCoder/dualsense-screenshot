# dualsense-screenshot

Use Steam Screenshot API directly while disabling Steam Controller Input function with your DualSense controller.

DualSense Screenshot is a Windows tray app that lets a PS5 DualSense trigger Steam screenshots from the **right touchpad** or the **MUTE button**, while the game keeps native DualSense support and Steam Input stays off.

![DualSense Screenshot settings window](docs/screenshot.png)

## How it works

Steamworks' `ISteamScreenshots` API is only callable from inside a Steam game process; Steam does not expose a screenshot API to external apps. DualSense Screenshot therefore uses the same screenshot path Steam's overlay uses:

1. Read DualSense HID input reports directly, bypassing Steam Input.
2. Detect the contact edge on the right half of the touchpad or the press edge of the MUTE button.
3. Send Steam's configured **screenshot hotkey** (default `F12`) to the foreground game with `SendInput`.
4. Steam's overlay captures the screenshot through its normal F12 flow and saves it to the Steam screenshot library.

The result is the same resolution, save location, Steam notification and screenshot manager behavior as pressing F12. The app does **not** inject into the game process to call `ISteamScreenshots::TakeScreenshot`; a game or anti-cheat that blocks synthetic keyboard input cannot be bypassed by an external tool.

The app opens the controller read-only, does not take over rumble, LEDs or adaptive triggers, does not create a virtual controller, does not modify Steam settings and does not inject into games. It reads the native DualSense HID interface, so Steam Input should be disabled for the game.

## Quick start

1. In Steam, open **Settings → In Game**, make sure **Enable the Steam Overlay while in-game** is on, and note the **Screenshot shortcut** (default `F12`).
2. Right-click the game → **Properties → Controller** and choose **Disable Steam Input** (or disable it globally).
3. Download `DualSenseScreenshot.exe` from the [latest release](https://github.com/WyvernCoder/dualsense-screenshot/releases/latest), or build it yourself with `.\build.ps1`, then run it.
4. Check the status lines:
   - `● Connected: DualSense Wireless Controller`
   - `● Steam: running`
   - After switching to the game: `● Steam overlay: loaded (game process name)`
5. If you changed Steam's screenshot shortcut, click **Record…** and press the same hotkey in DualSense Screenshot; press `Esc` to cancel. The default `F12` already matches Steam's default.
6. In the game:
   - **Right touchpad:** touch the right half of the touchpad (default `x ≥ 960`). No click is needed.
   - **MUTE button:** press it once. The controller firmware still toggles microphone mute at the same time; this is hardware behavior and is not blocked.
7. A Steam "screenshot saved" notification means it worked. For the first run, press F12 on the keyboard in the game once as a control.

Closing the settings window does not exit the app; it hides to the system tray. Double-click the tray icon to reopen it, or right-click it to **Pause triggers** or **Exit**. Launching the exe again while it is already in the tray surfaces the existing window instead of starting a second copy.

## Settings and behavior

- **Triggers:** right touchpad and MUTE button can be enabled independently; both are on by default.
- **Screenshot hotkey:** must match Steam's screenshot shortcut. Click the hotkey button or **Record…** to capture a new shortcut. Common keys such as `F1`–`F24`, `Delete`, `Insert`, `Home`/`End`, arrow keys, letters and digits are supported, with `Ctrl` / `Alt` / `Shift` combinations.
- **Only send when the foreground app has the Steam overlay (recommended):** on by default. The hotkey is sent only when the foreground process has `gameoverlayrenderer` loaded, avoiding stray F12 presses on the desktop, in browsers or in chat windows. Turn it off if a game cannot be detected; with it off, any foreground window receives the hotkey while Steam is running, so **a stray F12 in a browser can open developer tools**. Use that mode only while gaming.
- **Enabled:** master switch. Unchecking it pauses triggers for the current session; the state is not saved. The tray's **Pause triggers** item stays in sync.
- **Open log:** opens the diagnostic log for cases where a trigger is recognized but nothing is sent, or a key is sent but the game does not react.
- **Hide to tray:** hides the window immediately.

Settings are saved automatically:

```text
%APPDATA%\DualSenseScreenshot\settings.json
```

Log file:

```text
%APPDATA%\DualSenseScreenshot\dualsensescreenshot.log
```

Settings fields:

| Field | Default | Meaning |
| --- | --- | --- |
| `EnableRightTouch` | `true` | Trigger on the right half of the touchpad |
| `EnableMute` | `true` | Trigger on the MUTE button |
| `RequireSteamOverlay` | `true` | Send only when the foreground process has the Steam overlay loaded |
| `RightTouchThresholdPercent` | `50` | Start of the right region as a percentage of touchpad width; restart after changing |
| `CooldownMs` | `300` | Minimum interval between triggers, in milliseconds |
| `Hotkey` | `{"VirtualKey":123,"Modifiers":"None"}` | Screenshot hotkey to send; `123` is `F12` |

Triggers are **edge-triggered**: a finger contact or button press fires once, and holding it does not repeat. A control already held when the controller connects does not fire. Sliding a finger from the left side into the right half fires; leaving the right half and entering again fires again.

To start DualSense Screenshot in the tray at sign-in, place a shortcut in your Startup folder with this target:

```text
"C:\Path\To\DualSenseScreenshot.exe" --tray
```

## Compatibility and troubleshooting

**Supported**

- Windows 10 / 11 x64.
- DualSense (`054C:0CE6`) and DualSense Edge (`054C:0DF2`) native HID gamepad interface, over USB or Bluetooth. DualSense Edge and Bluetooth paths are implemented and covered by synthetic report tests; the live test in this repository was performed with a USB DualSense.
- `DualSenseScreenshot.exe` is a self-contained .NET 8 single-file app; the target machine does not need the .NET runtime. No administrator rights and no driver are required.

**Trigger recognized, but no screenshot**

1. Press the current Steam screenshot shortcut on the keyboard first to confirm the game shows the Steam screenshot notification; if the keyboard works but the controller does not, check the log.
2. Check the "Steam overlay" status in DualSense Screenshot. If the foreground window is not the game, or the game has not loaded the overlay, the default guard blocks the trigger; this is expected.
3. If the game runs as administrator, run DualSense Screenshot as administrator too. Windows otherwise blocks synthetic input into the elevated window, and module detection may fail.
4. Some games/anti-cheat block reading their loaded modules or ignore synthetic input. First try turning off **Only send when the foreground app has the Steam overlay (recommended)**. If it still fails, the game does not accept an external simulated F12 and would need an in-game plugin; DualSense Screenshot cannot bypass that.
5. Exclusive-fullscreen games may block the overlay or the key; try borderless windowed mode.
6. Make sure Steam and the game run in the same Windows user session and that the Steam process is running.
7. Non-Steam games have no Steam overlay and cannot be saved to the Steam screenshot library this way.

**Other notes**

- A game may also react to the native touchpad/MUTE input. For example, if the right side of the touchpad is bound to an action in the game, that action also fires when taking a screenshot; DualSense Screenshot does not suppress it.
- The MUTE button really toggles controller microphone mute. It is a good fit if that side effect is acceptable or useful.
- With multiple DualSense controllers connected, the window shows a count; any controller can trigger a screenshot, and the global 300 ms cooldown prevents two simultaneous triggers from taking two screenshots.
- If the controller is opened exclusively by another app, DualSense Screenshot shows it as disconnected; close the app holding it (some controller remappers, for example) and retry.

## Verification

Verified in this repository:

- 32 automated tests: USB/Bluetooth report parsing, left/right boundary, two-finger touches, button bits, edge triggering, hold suppression, cooldown, pause, multi-controller de-duplication, hotkey sequences, settings serialization, foreground-process module enumeration, and more.
- Local USB DualSense: idle input, right touchpad contact, sliding from the left into the right half, and the MUTE button were all recognized in real time.
- Hotkey capture and persistence (`F9`), then restoring `F12`; cross-process injection of `F9` / `F12` into the foreground window succeeded.
- Close-to-tray, re-launching to surface the existing window, and saving/restoring settings.
- UI layout at 250% DPI.

**Not verified here:** the final in-game Steam overlay screenshot step in a real Steam game, live Bluetooth, and live DualSense Edge. Those paths share the HID → hotkey → overlay flow. For the first game session, use the keyboard F12 control described in Quick start.

## Build and test from source

Requirements: Windows x64 and the .NET 8 SDK or newer.

```powershell
# Run 32 tests and publish a self-contained single file to dist\DualSenseScreenshot.exe
.\build.ps1

# Skip tests and publish directly
.\build.ps1 -SkipTests

# Build a smaller version that requires the .NET 8 Desktop Runtime
.\build.ps1 -FrameworkDependent
```

Run tests only:

```powershell
dotnet run --project tests\DualSenseScreenshot.Tests -c Release
```

Diagnostics (never sends screenshot hotkeys):

```powershell
# List connected DualSense HID interfaces
dotnet run --project tools\DualSenseScreenshot.Diag -c Release -- list

# Watch touch/button changes for 30 seconds
dotnet run --project tools\DualSenseScreenshot.Diag -c Release -- watch 30

# Show the foreground process and Steam overlay detection result
dotnet run --project tools\DualSenseScreenshot.Diag -c Release -- foreground
```

### Project layout

```text
src\DualSenseScreenshot\       WinForms tray UI, icons, single-instance entry point
src\DualSenseScreenshot.Core\  HID reader, report parser, trigger edges, overlay detection, keyboard injection
tests\DualSenseScreenshot.Tests\  Dependency-free test console
tools\DualSenseScreenshot.Diag\   Read-only diagnostic tool
tools\make_icon.py             Regenerates app.ico / app.png (requires Pillow)
build.ps1                      Test and publish script
docs\screenshot.png            UI screenshot
```

## References

- [Steam Screenshots (Steamworks documentation)](https://partner.steamgames.com/doc/features/screenshots)
- [ISteamScreenshots interface](https://partner.steamgames.com/doc/api/ISteamScreenshots)
- [Linux `hid-playstation.c`: DualSense input report and touch point layout](https://git.kernel.org/pub/scm/linux/kernel/git/torvalds/linux.git/tree/drivers/hid/hid-playstation.c)
- [RetroArch `connect_ps5.c`: USB / Bluetooth report offsets](https://github.com/libretro/RetroArch/blob/master/input/connect/connect_ps5.c)
- [PadShot: a similar tool that keeps native DualSense feedback and triggers Steam's screenshot shortcut](https://github.com/mu13zcs/PadShot)

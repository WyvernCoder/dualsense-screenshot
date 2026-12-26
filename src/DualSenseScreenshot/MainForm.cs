using System.Diagnostics;
using System.Reflection;
using DualSenseScreenshot.Core;

namespace DualSenseScreenshot;

public sealed class MainForm : Form
{
    private static readonly Color Green = Color.FromArgb(5, 150, 105);
    private static readonly Color Amber = Color.FromArgb(180, 83, 9);
    private static readonly Color Red = Color.FromArgb(185, 28, 28);
    private static readonly Color Muted = Color.FromArgb(100, 116, 139);
    private static readonly Color Ink = Color.FromArgb(15, 23, 42);
    private static readonly Color HeaderColor = Color.FromArgb(17, 24, 39);
    private static readonly Color HintColor = Color.FromArgb(71, 85, 105);

    private readonly AppSettings _settings;
    private readonly Ds5Monitor _monitor;
    private readonly ScreenshotEngine _engine;
    private readonly EventWaitHandle _showEvent;
    private readonly bool _startHidden;

    private readonly Icon _largeIcon;
    private readonly Icon _smallIcon;
    private readonly Image _headerImage;
    private NotifyIcon _notifyIcon = null!;
    private ContextMenuStrip _trayMenu = null!;
    private ToolStripMenuItem _pauseMenuItem = null!;
    private readonly System.Windows.Forms.Timer _statusTimer;

    private CheckBox _chkEnable = null!;
    private CheckBox _chkRightTouch = null!;
    private CheckBox _chkMute = null!;
    private CheckBox _chkOverlay = null!;
    private Button _btnHotkey = null!;
    private Button _btnCapture = null!;
    private Label _lblController = null!;
    private Label _lblSteam = null!;
    private Label _lblOverlay = null!;
    private Label _lblEvent = null!;
    private Label _lblCaptureHint = null!;
    private Label _lblSaveState = null!;

    private RegisteredWaitHandle? _showRegistration;
    private bool _capturing;
    private bool _updatingUi;
    private bool _exiting;
    private bool _minimizeBalloonShown;
    private bool _eventsWired;
    private DateTime _lastNoticeUtc = DateTime.MinValue;

    public MainForm(
        AppSettings settings,
        Ds5Monitor monitor,
        ScreenshotEngine engine,
        EventWaitHandle showEvent,
        bool startHidden)
    {
        _settings = settings;
        _monitor = monitor;
        _engine = engine;
        _showEvent = showEvent;
        _startHidden = startHidden;

        _largeIcon = LoadIcon(32);
        _smallIcon = LoadIcon(Math.Max(16, SystemInformation.SmallIconSize.Width));
        _headerImage = LoadHeaderImage();

        InitializeWindow();
        InitializeContent();
        InitializeTray();

        // Baseline for WinForms' automatic high-DPI scaling. It has to be assigned after
        // AutoScaleMode, otherwise the mode change resets the baseline to the current DPI.
        AutoScaleDimensions = new SizeF(96F, 96F);

        _statusTimer = new System.Windows.Forms.Timer { Interval = 1500 };
        _statusTimer.Tick += (_, _) => RefreshEnvironmentStatus();

        RefreshFromSettings();
        RefreshEnvironmentStatus();
        UpdateTrayText();
    }

    // ------------------------------------------------------------------ setup

    private void InitializeWindow()
    {
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        BackColor = Color.FromArgb(248, 250, 252);
        ForeColor = Ink;
        Text = "DualSense Screenshot";
        ClientSize = new Size(628, 548);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        Icon = _largeIcon;
        DoubleBuffered = true;

        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 82,
            BackColor = HeaderColor,
        };

        var picture = new PictureBox
        {
            Image = _headerImage,
            SizeMode = PictureBoxSizeMode.Zoom,
            Size = new Size(46, 46),
            Location = new Point(18, 18),
            BackColor = Color.Transparent,
        };

        var title = new Label
        {
            Text = "DualSense Screenshot",
            AutoSize = true,
            Font = new Font("Segoe UI", 16F, FontStyle.Bold, GraphicsUnit.Point),
            ForeColor = Color.White,
            BackColor = Color.Transparent,
            Location = new Point(78, 13),
        };

        var subtitle = new Label
        {
            Text = "Trigger Steam screenshots with your DualSense · Steam Input off",
            AutoSize = true,
            Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point),
            ForeColor = Color.FromArgb(203, 213, 225),
            BackColor = Color.Transparent,
            Location = new Point(80, 48),
        };

        header.Controls.Add(picture);
        header.Controls.Add(title);
        header.Controls.Add(subtitle);
        Controls.Add(header);
    }

    private void InitializeContent()
    {
        var gbStatus = MakeGroup("Status", 18, 94, 592, 120);
        _lblController = MakeStatusLabel("○ Detecting DualSense…", 16, 25);
        _lblSteam = MakeStatusLabel("○ Steam: checking…", 16, 48);
        _lblOverlay = MakeStatusLabel("○ Steam overlay: checking…", 16, 71);
        _lblEvent = new Label
        {
            Text = "Waiting for a controller trigger…",
            AutoSize = false,
            Location = new Point(16, 94),
            Size = new Size(556, 20),
            ForeColor = Muted,
            AutoEllipsis = true,
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
        };
        gbStatus.Controls.AddRange(new Control[] { _lblController, _lblSteam, _lblOverlay, _lblEvent });

        var gbTrigger = MakeGroup("Triggers", 18, 226, 592, 112);
        // AutoSize checkboxes are avoided on purpose: with manual layout plus high-DPI
        // autoscaling they can be measured at the current DPI and then scaled again, growing
        // tall enough to cover the hint label underneath. Explicit bounds scale exactly once.
        _chkRightTouch = new CheckBox
        {
            Text = "Right touchpad",
            AutoSize = false,
            Location = new Point(16, 16),
            Size = new Size(540, 24),
        };
        var rightHint = MakeHint("Touch the right half of the touchpad (x ≥ 960) — no click needed", 34, 40);
        _chkMute = new CheckBox
        {
            Text = "MUTE button",
            AutoSize = false,
            Location = new Point(16, 56),
            Size = new Size(540, 24),
        };
        var muteHint = MakeHint("Fires on press; it still toggles the controller microphone mute", 34, 80);
        gbTrigger.Controls.AddRange(new Control[] { _chkRightTouch, rightHint, _chkMute, muteHint });

        var gbSteam = MakeGroup("Steam screenshot", 18, 350, 592, 134);
        var hotkeyCaption = new Label
        {
            Text = "Screenshot hotkey",
            AutoSize = true,
            Location = new Point(16, 29),
            ForeColor = Ink,
        };
        _btnHotkey = new Button
        {
            Text = "F12",
            Location = new Point(126, 24),
            Size = new Size(130, 28),
            Font = new Font("Segoe UI", 10F, FontStyle.Bold, GraphicsUnit.Point),
            TextAlign = ContentAlignment.MiddleCenter,
            TabStop = false,
            UseVisualStyleBackColor = true,
        };
        _btnCapture = new Button
        {
            Text = "Record…",
            Location = new Point(264, 24),
            Size = new Size(80, 28),
            UseVisualStyleBackColor = true,
        };
        _lblCaptureHint = MakeHint("Press a new hotkey. Esc cancels.", 352, 29, 224);
        var hotkeyHint = MakeHint("Must match Steam › Settings › In Game › Screenshot shortcut.", 16, 56);
        _chkOverlay = new CheckBox
        {
            Text = "Only send when the foreground app has the Steam overlay (recommended)",
            AutoSize = false,
            Location = new Point(16, 77),
            Size = new Size(540, 24),
        };
        var overlayHint = MakeHint("Avoids stray F12 presses in browsers; turn off if a game is not detected.", 34, 101, 540);
        gbSteam.Controls.AddRange(new Control[]
        {
            hotkeyCaption, _btnHotkey, _btnCapture, _lblCaptureHint, hotkeyHint, _chkOverlay, overlayHint,
        });

        _chkEnable = new CheckBox
        {
            Text = "Enabled",
            AutoSize = false,
            Location = new Point(22, 500),
            Size = new Size(86, 24),
            Checked = true,
        };

        var lnkLog = new LinkLabel
        {
            Text = "Open log",
            AutoSize = true,
            Location = new Point(111, 503),
            LinkColor = Color.FromArgb(37, 99, 235),
            ActiveLinkColor = Color.FromArgb(29, 78, 216),
            LinkBehavior = LinkBehavior.HoverUnderline,
        };

        _lblSaveState = new Label
        {
            Text = "Auto-saved · keeps running in the tray",
            AutoSize = false,
            Location = new Point(188, 503),
            Size = new Size(294, 20),
            ForeColor = Muted,
            Font = new Font("Segoe UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point),
            AutoEllipsis = true,
        };

        var btnHide = new Button
        {
            Text = "Hide to tray",
            Location = new Point(494, 495),
            Size = new Size(112, 32),
            UseVisualStyleBackColor = true,
        };

        Controls.AddRange(new Control[]
        {
            gbStatus, gbTrigger, gbSteam, _chkEnable, lnkLog, _lblSaveState, btnHide,
        });

        _btnHotkey.Click += (_, _) => BeginHotkeyCapture();
        _btnCapture.Click += (_, _) =>
        {
            if (_capturing) CancelHotkeyCapture();
            else BeginHotkeyCapture();
        };

        _chkRightTouch.CheckedChanged += (_, _) => OnToggleSetting();
        _chkMute.CheckedChanged += (_, _) => OnToggleSetting();
        _chkOverlay.CheckedChanged += (_, _) => OnToggleSetting();

        _chkEnable.CheckedChanged += (_, _) =>
        {
            _engine.IsPaused = !_chkEnable.Checked;
            _pauseMenuItem.Checked = _engine.IsPaused;
            UpdateTrayText();
        };

        lnkLog.LinkClicked += (_, _) => OpenLog();
        btnHide.Click += (_, _) => HideToTray();
    }

    private void InitializeTray()
    {
        _trayMenu = new ContextMenuStrip();
        var openItem = new ToolStripMenuItem("Open settings");
        openItem.Font = new Font(_trayMenu.Font, FontStyle.Bold);
        openItem.Click += (_, _) => ShowFromTray();

        _pauseMenuItem = new ToolStripMenuItem("Pause triggers");
        _pauseMenuItem.Click += (_, _) =>
        {
            // Toggling the master checkbox also flips the engine and updates the tray text.
            _chkEnable.Checked = !_chkEnable.Checked;
        };

        var exitItem = new ToolStripMenuItem("Exit");
        exitItem.Click += (_, _) => ExitApplication();

        _trayMenu.Items.Add(openItem);
        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayMenu.Items.Add(_pauseMenuItem);
        _trayMenu.Items.Add(exitItem);
        _trayMenu.Opening += (_, _) => _pauseMenuItem.Checked = _engine.IsPaused;

        _notifyIcon = new NotifyIcon
        {
            Icon = _smallIcon,
            Text = "DualSense Screenshot",
            ContextMenuStrip = _trayMenu,
            Visible = true,
        };
        _notifyIcon.DoubleClick += (_, _) => ShowFromTray();
        _notifyIcon.BalloonTipClicked += (_, _) => ShowFromTray();
    }

    private GroupBox MakeGroup(string title, int x, int y, int width, int height) => new()
    {
        Text = title,
        Location = new Point(x, y),
        Size = new Size(width, height),
        ForeColor = Ink,
        BackColor = Color.Transparent,
    };

    private Label MakeStatusLabel(string text, int x, int y) => new()
    {
        Text = text,
        AutoSize = true,
        Location = new Point(x, y),
        ForeColor = Muted,
    };

    private Label MakeHint(string text, int x, int y, int width = 540) => new()
    {
        Text = text,
        AutoSize = false,
        Location = new Point(x, y),
        Size = new Size(width, 19),
        ForeColor = HintColor,
        Font = new Font("Segoe UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point),
        AutoEllipsis = true,
    };

    private static Icon LoadIcon(int size)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("DualSenseScreenshot.app.ico");
        if (stream != null) return new Icon(stream, new Size(size, size));
        return (Icon)SystemIcons.Application.Clone();
    }

    private static Image LoadHeaderImage()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("DualSenseScreenshot.app.png");
        if (stream == null) return new Bitmap(46, 46);
        using var image = Image.FromStream(stream);
        return new Bitmap(image);
    }

    // ------------------------------------------------------------------ lifecycle

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);

        _engine.AttemptCompleted += OnAttemptCompleted;
        _monitor.ReportReceived += OnReportReceived;
        _monitor.DevicesChanged += OnDevicesChanged;
        _monitor.DeviceDisconnected += OnDeviceDisconnected;
        _eventsWired = true;

        _monitor.Start();
        _statusTimer.Start();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);

        _showRegistration = ThreadPool.RegisterWaitForSingleObject(
            _showEvent,
            (_, _) => RunOnUi(ShowFromTray),
            null,
            Timeout.Infinite,
            executeOnlyOnce: false);

        if (_startHidden)
        {
            HideToTray();
        }
        else
        {
            Activate();
        }
    }

    protected override void OnDeactivate(EventArgs e)
    {
        if (_capturing) CancelHotkeyCapture();
        base.OnDeactivate(e);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        AppLog.Write($"Window close requested: {e.CloseReason}, exiting={_exiting}");

        if (!_exiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }

        _exiting = true;
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (_eventsWired)
        {
            _eventsWired = false;
            _engine.AttemptCompleted -= OnAttemptCompleted;
            _monitor.ReportReceived -= OnReportReceived;
            _monitor.DevicesChanged -= OnDevicesChanged;
            _monitor.DeviceDisconnected -= OnDeviceDisconnected;
        }

        _statusTimer.Stop();
        _statusTimer.Dispose();

        try { _showRegistration?.Unregister(null); } catch { /* ignore */ }

        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _trayMenu.Dispose();
        _largeIcon.Dispose();
        _smallIcon.Dispose();
        _headerImage.Dispose();

        base.OnFormClosed(e);
    }

    // ------------------------------------------------------------------ tray / window

    private void HideToTray()
    {
        AppLog.Write("Hidden to tray");
        Hide();
        if (_minimizeBalloonShown) return;
        _minimizeBalloonShown = true;
        _notifyIcon.ShowBalloonTip(
            2500,
            "DualSense Screenshot is still running",
            "Double-click the tray icon to reopen settings. Right-click to pause or exit.",
            ToolTipIcon.Info);
    }

    private void ShowFromTray()
    {
        if (IsDisposed || _exiting) return;
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        TopMost = true;
        TopMost = false;
        BringToFront();
    }

    private void ExitApplication()
    {
        _exiting = true;
        Close();
    }

    private void UpdateTrayText()
    {
        if (_notifyIcon == null) return;
        string state = _engine.IsPaused
            ? "Paused"
            : _monitor.ConnectedDevices.Count > 0 ? "Connected" : "Disconnected";
        string text = $"DualSense Screenshot · {state}";
        _notifyIcon.Text = text.Length <= 63 ? text : text[..63];
    }

    // ------------------------------------------------------------------ status

    private void RefreshFromSettings()
    {
        // Setting Checked raises CheckedChanged. Without this guard the first checkbox would
        // write the still-uninitialized values of the other checkboxes into the settings.
        _updatingUi = true;
        try
        {
            _chkRightTouch.Checked = _settings.EnableRightTouch;
            _chkMute.Checked = _settings.EnableMute;
            _chkOverlay.Checked = _settings.RequireSteamOverlay;
            _btnHotkey.Text = Hotkey.Normalize(_settings.Hotkey).DisplayName;
        }
        finally
        {
            _updatingUi = false;
        }
    }

    private void OnToggleSetting()
    {
        if (_updatingUi) return;
        _settings.EnableRightTouch = _chkRightTouch.Checked;
        _settings.EnableMute = _chkMute.Checked;
        _settings.RequireSteamOverlay = _chkOverlay.Checked;
        _settings.Save();
    }

    private void RefreshEnvironmentStatus()
    {
        bool steamRunning = SteamIntegration.IsSteamRunning();
        _lblSteam.Text = steamRunning ? "● Steam: running" : "○ Steam: not running";
        _lblSteam.ForeColor = steamRunning ? Green : Red;

        var foreground = SteamIntegration.GetForegroundInfo();
        if (!foreground.HasWindow)
        {
            _lblOverlay.Text = "○ Steam overlay: no foreground window";
            _lblOverlay.ForeColor = Muted;
        }
        else if (foreground.ProcessId == Environment.ProcessId)
        {
            _lblOverlay.Text = "○ Steam overlay: settings window is in front — switch to the game";
            _lblOverlay.ForeColor = Muted;
        }
        else if (foreground.SteamOverlayLoaded)
        {
            string name = string.IsNullOrEmpty(foreground.ProcessName) ? "game" : foreground.ProcessName;
            _lblOverlay.Text = $"● Steam overlay: loaded ({name})";
            _lblOverlay.ForeColor = Green;
        }
        else
        {
            string name = string.IsNullOrEmpty(foreground.ProcessName) ? "foreground app" : foreground.ProcessName;
            _lblOverlay.Text = $"○ Steam overlay: not loaded in {name}";
            _lblOverlay.ForeColor = Muted;
        }
    }

    // ------------------------------------------------------------------ monitor / engine events

    private void OnReportReceived(object? sender, Ds5ReportEventArgs e)
    {
        // Called on an HID reader thread. The engine is thread-safe; UI work is marshalled
        // separately by AttemptCompleted.
        _engine.OnReport(e.Device, e.Report, e.TimestampMs);
    }

    private void OnDeviceDisconnected(object? sender, Ds5DeviceEventArgs e)
    {
        _engine.OnDeviceDisconnected(e.Device);
    }

    private void OnDevicesChanged(object? sender, Ds5DevicesChangedEventArgs e)
    {
        var devices = e.Devices;
        RunOnUi(() =>
        {
            if (devices.Count == 0)
            {
                _lblController.Text = "○ No DualSense connected";
                _lblController.ForeColor = Muted;
            }
            else
            {
                string names = string.Join(", ", devices.Select(d => d.ProductName).Distinct());
                _lblController.Text = devices.Count == 1
                    ? $"● Connected: {names}"
                    : $"● Connected: {names} ×{devices.Count}";
                _lblController.ForeColor = Green;
            }

            UpdateTrayText();
        });
    }

    private void OnAttemptCompleted(ScreenshotAttempt attempt)
    {
        RunOnUi(() =>
        {
            _lblEvent.Text = $"{DateTime.Now:HH:mm:ss}  {attempt.KindLabel} → {attempt.Message}";
            _lblEvent.ForeColor = attempt.Outcome switch
            {
                ScreenshotOutcome.Sent => Green,
                ScreenshotOutcome.Suppressed => Amber,
                _ => Red,
            };

            if (attempt.Outcome == ScreenshotOutcome.Sent) return;

            // Tell the player when a gesture was recognized but nothing could be sent. Success
            // is already confirmed by Steam's own screenshot notification, so no extra toast.
            if (DateTime.UtcNow - _lastNoticeUtc < TimeSpan.FromSeconds(10)) return;
            _lastNoticeUtc = DateTime.UtcNow;
            _notifyIcon.ShowBalloonTip(3000, "DualSense Screenshot: screenshot not sent", attempt.Message, ToolTipIcon.Warning);
        });
    }

    private void RunOnUi(Action action)
    {
        if (IsDisposed || Disposing || !IsHandleCreated) return;
        try
        {
            if (InvokeRequired) BeginInvoke(action);
            else action();
        }
        catch (InvalidOperationException)
        {
            // Window is closing, or it was disposed between the checks and BeginInvoke.
        }
    }

    // ------------------------------------------------------------------ hotkey capture / log

    private void BeginHotkeyCapture()
    {
        if (_capturing) return;
        _capturing = true;
        _btnHotkey.Enabled = false;
        _btnHotkey.Text = "…";
        _btnCapture.Text = "Cancel";
        _lblCaptureHint.Text = "Press the new hotkey. Esc cancels.";
        _lblCaptureHint.ForeColor = Amber;
        Focus();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (!_capturing) return base.ProcessCmdKey(ref msg, keyData);

        Keys keyCode = keyData & Keys.KeyCode;
        if (keyCode == Keys.Escape)
        {
            CancelHotkeyCapture();
            return true;
        }

        if (keyCode == Keys.None || IsModifierKey(keyCode)) return true;

        Keys modifiers = keyData & Keys.Modifiers;
        var hotkey = Hotkey.FromCapture(
            (int)keyCode,
            control: (modifiers & Keys.Control) != 0,
            alt: (modifiers & Keys.Alt) != 0,
            shift: (modifiers & Keys.Shift) != 0);

        _settings.Hotkey = hotkey;
        _settings.Save();
        EndHotkeyCapture();
        AppLog.Write($"Screenshot hotkey set to {hotkey.DisplayName}");
        return true;
    }

    private static bool IsModifierKey(Keys key) => key is
        Keys.ShiftKey or Keys.ControlKey or Keys.Menu or Keys.LWin or Keys.RWin or
        Keys.LShiftKey or Keys.RShiftKey or Keys.LControlKey or Keys.RControlKey or
        Keys.LMenu or Keys.RMenu;

    private void CancelHotkeyCapture()
    {
        if (!_capturing) return;
        EndHotkeyCapture();
    }

    private void EndHotkeyCapture()
    {
        _capturing = false;
        _btnHotkey.Enabled = true;
        _btnHotkey.Text = Hotkey.Normalize(_settings.Hotkey).DisplayName;
        _btnCapture.Text = "Record…";
        _lblCaptureHint.Text = "Press a new hotkey. Esc cancels.";
        _lblCaptureHint.ForeColor = HintColor;
    }

    private void OpenLog()
    {
        try
        {
            Directory.CreateDirectory(AppSettings.SettingsDirectory);
            if (!File.Exists(AppLog.LogPath)) File.WriteAllText(AppLog.LogPath, string.Empty);
            Process.Start(new ProcessStartInfo(AppLog.LogPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not open the log: {ex.Message}", "DualSense Screenshot", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}

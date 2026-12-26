using ApoSwitcher.Apo;
using ApoSwitcher.Online;

namespace ApoSwitcher.UI;

/// <summary>
/// Runs the app from the notification area: quick preset switching from the tray menu, a health check
/// every minute, and a Windows notification when the EQ stops working.
/// </summary>
internal sealed class TrayApp : ApplicationContext
{
    private const int MaxMenuPresets = 10;
    private static readonly TimeSpan HealthInterval = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan UpdateInterval = TimeSpan.FromDays(1);
    private static readonly TimeSpan FirstUpdateCheck = TimeSpan.FromSeconds(30);

    private readonly EqController _c;
    private readonly AutoEqClient _autoEq;
    private readonly Updater _updater = new();
    private readonly GlobalHotkeys _hotkeys = new();
    private readonly System.Windows.Forms.Timer _updateTimer = new();
    private bool _promptPending;
    private readonly EventWaitHandle _showSignal;
    private readonly NotifyIcon _tray;
    private readonly System.Windows.Forms.Timer _healthTimer = new();
    private readonly SynchronizationContext _ui = new WindowsFormsSynchronizationContext();
    private readonly RegisteredWaitHandle _showWait;
    private HashSet<string> _lastProblems = new();
    private MainForm? _form;
    private bool _exiting;

    /// <param name="controller">App state and actions.</param>
    /// <param name="startHidden">Start in the tray without opening the window (used at Windows startup).</param>
    /// <param name="showSignal">Set by a second launch of the app to bring this instance's window up.</param>
    public TrayApp(EqController controller, bool startHidden, EventWaitHandle showSignal)
    {
        _c = controller;
        _showSignal = showSignal;
        _autoEq = new AutoEqClient(controller.DataDir);

        _tray = new NotifyIcon
        {
            Icon = AppIcon.Get(SystemInformation.SmallIconSize),
            Text = "APO Switcher",
            ContextMenuStrip = new FlatMenu(softCorners: true),
            Visible = true,
        };
        _tray.ContextMenuStrip.Opening += (_, e) =>
        {
            BuildMenu();
            e.Cancel = false; // Set when the menu was still empty.
        };
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowMain(); };
        _tray.BalloonTipClicked += (_, _) => ShowMain();

        _healthTimer.Interval = (int)HealthInterval.TotalMilliseconds;
        _healthTimer.Tick += (_, _) => CheckHealth(notify: true);
        _healthTimer.Start();
        // A second launch sets the signal; wait for it on the thread pool instead of polling.
        _showWait = ThreadPool.RegisterWaitForSingleObject(_showSignal, (_, _) => _ui.Post(_ => ShowMain(), null),
            null, Timeout.Infinite, executeOnlyOnce: false);
        _c.ResetDone += (_, _) => _ui.Post(_ => ExitApp(), null);

        _hotkeys.Pressed += SwitchByShortcut;
        _hotkeys.Register(_c.Shortcuts());
        _c.ShortcutsChanged += (_, _) => _hotkeys.Register(_c.Shortcuts());

        if (Environment.ProcessPath is { } exe) Updater.CleanUp(exe);
        // Shortly after startup, then hourly; a check only runs when the last one is a day old.
        _updateTimer.Interval = (int)FirstUpdateCheck.TotalMilliseconds;
        _updateTimer.Tick += async (_, _) => { _updateTimer.Interval = (int)TimeSpan.FromHours(1).TotalMilliseconds; await CheckForUpdateAsync(); };
        _updateTimer.Start();

        // Re-assert our config at startup: another tool (or an older Peace autostart) may have changed it.
        TryApply("startup_apply");
        CheckHealth(notify: true);
        if (!startHidden) ShowMain();
    }

    private void ShowMain()
    {
        if (_form is null || _form.IsDisposed)
        {
            _form = new MainForm(_c, _autoEq, _updater, _hotkeys);
            _form.FormClosing += OnFormClosing;
            _form.FormClosed += (_, _) => _form = null;
            _form.ThemeChanged += (_, _) => _ui.Post(_ => RecreateMain(), null);
        }
        _form.Populate();
        _form.Show();
        if (_form.WindowState == FormWindowState.Minimized) _form.WindowState = FormWindowState.Normal;
        _form.Activate();
        if (_promptPending) _ui.Post(_ => ShowUpdatePrompt(), null);
    }

    private void SwitchByShortcut(string preset)
    {
        if (!_c.Presets.Exists(preset)) return; // Removed in Explorer since it was registered.
        Run("shortcut_select_preset", () => _c.SelectPreset(preset));
        if (_form is { IsDisposed: false, Visible: true }) _form.Populate();
    }

    private async Task CheckForUpdateAsync()
    {
        var last = _c.Settings.LastUpdateCheck;
        if (!_c.Settings.CheckForUpdates || (last is { } l && DateTime.UtcNow - l < UpdateInterval)) return;
        try
        {
            _c.AvailableUpdate = await _updater.CheckAsync(CancellationToken.None);
            _c.Settings.LastUpdateCheck = DateTime.UtcNow;
            _c.SaveSettings();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or FormatException or IOException)
        {
            Log.Warn("update_check_failed", ("error", ex.Message)); // Tried again in an hour.
            return;
        }
        if (_c.AvailableUpdate is not { } update) return;
        if (_form is { IsDisposed: false, Visible: true }) _form.Populate();
        // Only releases marked important ask; others show as a dot on the settings button and in the menus.
        if (update.Important && update.Version.ToString() != _c.Settings.SkippedVersion)
        {
            _promptPending = true;
            if (_form is { IsDisposed: false, Visible: true }) ShowUpdatePrompt();
        }
    }

    private void ShowUpdatePrompt()
    {
        // Not on top of another dialog, such as the preset editor; it comes up the next time the window opens.
        if (!_promptPending || _form is not { IsDisposed: false, Visible: true } || !_form.CanFocus) return;
        _promptPending = false;
        _form.ShowUpdate(prompt: true);
    }

    /// <summary>Opens a fresh window so a new theme applies to every control.</summary>
    private void RecreateMain()
    {
        Theme.Apply(_c.Settings.Theme);
        var bounds = _form?.Bounds;
        _form?.Dispose();
        _form = null;
        ShowMain();
        if (bounds is { } b) _form!.Bounds = b;
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        // Closing the window disposes it, so the tray process stays small; the next Open builds a new one.
        if (_exiting || e.CloseReason != CloseReason.UserClosing) return;
        if (!_c.Settings.CloseToTray)
            _ui.Post(_ => ExitApp(), null); // After the window has closed.
    }

    private void BuildMenu()
    {
        var menu = _tray.ContextMenuStrip!;
        menu.Items.Clear();

        var names = _c.RecentFavorites(MaxMenuPresets);
        foreach (var name in names)
        {
            var item = new ToolStripMenuItem(name.Replace("&", "&&"))
            {
                Checked = string.Equals(name, _c.Settings.Preset, StringComparison.OrdinalIgnoreCase),
                ShortcutKeyDisplayString = _c.ShortcutOf(name) is var keys && keys != Keys.None ? Shortcut.Format(keys) : null,
            };
            item.Click += (_, _) => Run("tray_select_preset", () => _c.SelectPreset(name));
            menu.Items.Add(item);
        }
        if (names.Count == 0)
            menu.Items.Add(new ToolStripMenuItem("Star a preset to show it here") { Enabled = false });

        menu.Items.Add(new ToolStripSeparator());
        var enabled = new ToolStripMenuItem("EQ on") { Checked = _c.Settings.Enabled };
        enabled.Click += (_, _) => Run("tray_toggle_enabled", () => _c.SetEnabled(!_c.Settings.Enabled));
        menu.Items.Add(enabled);
        var open = new ToolStripMenuItem("Open APO Switcher") { Font = new Font(menu.Font, FontStyle.Bold) };
        open.Click += (_, _) => ShowMain();
        menu.Items.Add(open);
        if (_c.AvailableUpdate is { } update)
            menu.Items.Add(new ToolStripMenuItem($"Update to version {update.Version}…", null, (_, _) => { ShowMain(); _form?.ShowUpdate(prompt: false); }));
        menu.Items.Add(new ToolStripMenuItem("Exit", null, (_, _) => ExitApp()));
    }

    /// <summary>Checks the EQ and, when <paramref name="notify"/> is set, raises a notification for each new problem.</summary>
    private void CheckHealth(bool notify)
    {
        _c.RefreshDevices();
        var report = _c.CheckHealth();

        var tip = !report.Healthy ? "APO Switcher: not working"
            : !_c.Settings.Enabled ? "APO Switcher: off"
            : $"APO Switcher: {_c.Settings.Preset ?? "no preset"}";
        _tray.Text = tip.Length > 127 ? tip[..127] : tip;

        var current = report.Problems.ToHashSet();
        var fresh = current.Except(_lastProblems).ToList();
        _lastProblems = current;
        if (fresh.Count > 0)
        {
            Log.Warn("health_problem", ("problems", string.Join(" | ", fresh)));
            if (notify && _c.Settings.Notifications)
            {
                var more = fresh.Count > 1 ? $" (+{fresh.Count - 1} more)" : "";
                _tray.ShowBalloonTip(10_000, "Your EQ is not working", fresh[0] + more, ToolTipIcon.Warning);
            }
        }

        if (_form is { IsDisposed: false, Visible: true })
            _form.ShowReport(report);
    }

    private void Run(string action, Action work)
    {
        if (!TryRun(action, work))
            ShowMain(); // The window shows the error state and what to do about it.
        CheckHealth(notify: false);
    }

    private void TryApply(string action) => TryRun(action, _c.Apply);

    private static bool TryRun(string action, Action work)
    {
        try
        {
            work();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or InvalidOperationException)
        {
            Log.Error(action + "_failed", ex);
            return false;
        }
    }

    private void ExitApp()
    {
        _exiting = true;
        _tray.Visible = false;
        _form?.Close();
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _healthTimer.Dispose();
            _updateTimer.Dispose();
            _updater.Dispose();
            _hotkeys.Dispose();
            _showWait.Unregister(null);
            _tray.Dispose();
            _form?.Dispose();
            _autoEq.Dispose();
        }
        base.Dispose(disposing);
    }
}

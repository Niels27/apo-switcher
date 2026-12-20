using ApoSwitcher.Apo;
using ApoSwitcher.Online;

namespace ApoSwitcher.UI;

/// <summary>
/// Runs the app from the notification area: quick preset switching from the tray menu, a health check
/// every minute, and a Windows notification when the EQ stops working.
/// </summary>
internal sealed class TrayApp : ApplicationContext
{
    private static readonly TimeSpan HealthInterval = TimeSpan.FromSeconds(60);

    private readonly EqController _c;
    private readonly AutoEqClient _autoEq;
    private readonly EventWaitHandle _showSignal;
    private readonly NotifyIcon _tray;
    private readonly System.Windows.Forms.Timer _healthTimer = new();
    private readonly SynchronizationContext _ui = new WindowsFormsSynchronizationContext();
    private readonly RegisteredWaitHandle _showWait;
    private HashSet<string> _lastProblems = new();
    private MainForm? _form;
    private bool _exiting;
    private bool _toldAboutTray;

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
            ContextMenuStrip = new FlatMenu(),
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

        // Re-assert our config at startup: another tool (or an older Peace autostart) may have changed it.
        TryApply("startup_apply");
        CheckHealth(notify: true);
        if (!startHidden) ShowMain();
    }

    private void ShowMain()
    {
        if (_form is null || _form.IsDisposed)
        {
            _form = new MainForm(_c, _autoEq);
            _form.FormClosing += OnFormClosing;
            _form.FormClosed += (_, _) => _form = null;
            _form.ThemeChanged += (_, _) => _ui.Post(_ => RecreateMain(), null);
        }
        _form.Populate();
        _form.Show();
        if (_form.WindowState == FormWindowState.Minimized) _form.WindowState = FormWindowState.Normal;
        _form.Activate();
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
        {
            _ui.Post(_ => ExitApp(), null); // After the window has closed.
            return;
        }
        if (!_toldAboutTray && _c.Settings.Notifications)
        {
            _toldAboutTray = true;
            _tray.ShowBalloonTip(4000, "APO Switcher is still running", "It stays in the tray to switch presets and warn you if the EQ stops working. Right-click the icon to exit. Settings has an option to exit on close.", ToolTipIcon.Info);
        }
    }

    private void BuildMenu()
    {
        var menu = _tray.ContextMenuStrip!;
        menu.Items.Clear();

        var names = _c.OrderedPresetNames();
        foreach (var name in names)
        {
            var item = new ToolStripMenuItem(name.Replace("&", "&&"))
            {
                Checked = string.Equals(name, _c.Settings.Preset, StringComparison.OrdinalIgnoreCase),
                ShortcutKeyDisplayString = _c.IsFavorite(name) ? Theme.Star : null, // Shown at the right edge.
            };
            item.Click += (_, _) => Run("tray_select_preset", () => _c.SelectPreset(name));
            menu.Items.Add(item);
        }
        if (names.Count == 0)
            menu.Items.Add(new ToolStripMenuItem("No presets yet") { Enabled = false });

        menu.Items.Add(new ToolStripSeparator());
        var enabled = new ToolStripMenuItem("EQ on") { Checked = _c.Settings.Enabled };
        enabled.Click += (_, _) => Run("tray_toggle_enabled", () => _c.SetEnabled(!_c.Settings.Enabled));
        menu.Items.Add(enabled);
        var open = new ToolStripMenuItem("Open APO Switcher") { Font = new Font(menu.Font, FontStyle.Bold) };
        open.Click += (_, _) => ShowMain();
        menu.Items.Add(open);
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
            _showWait.Unregister(null);
            _tray.Dispose();
            _form?.Dispose();
            _autoEq.Dispose();
        }
        base.Dispose(disposing);
    }
}

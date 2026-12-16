using System.ComponentModel;
using System.Diagnostics;
using ApoSwitcher.Apo;
using ApoSwitcher.Online;

namespace ApoSwitcher.UI;

/// <summary>
/// The only window: pick a preset, see its curve, tick the devices it applies to, see whether it is working.
/// Every change is applied to Equalizer APO immediately; there is no Save button.
/// </summary>
internal sealed class MainForm : Form
{
    private const string SetupLinkText = "Set up devices in Equalizer APO…";

    private readonly EqController _c;
    private readonly AutoEqClient _autoEq;
    private readonly ToolTip _tips = new();
    private readonly PresetComboBox _preset = new() { Dock = DockStyle.Fill, Margin = new Padding(0, 3, 6, 3) };
    private readonly ToggleSwitch _enabled = new() { OnText = "EQ on", OffText = "EQ off", AccessibleName = "EQ", Margin = new Padding(0, 2, 0, 2) };
    private readonly EqCurveView _curve = new() { Dock = DockStyle.Fill, Margin = new Padding(0, 6, 0, 2) };
    private readonly Label _summary = new() { AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(0, 0, 0, 4) };
    private readonly ListView _devices = new()
    {
        View = View.Details, CheckBoxes = true, FullRowSelect = true, Dock = DockStyle.Fill,
        HeaderStyle = ColumnHeaderStyle.Nonclickable, MultiSelect = false, ShowItemToolTips = true,
    };
    private readonly LinkLabel _setup = new() { AutoSize = true, Margin = new Padding(0, 6, 0, 0), Visible = false };
    private readonly Label _status = new() { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 8, 6, 0) };
    private readonly Button _repair = new() { Text = "Repair", AutoSize = true, Visible = false, Margin = new Padding(0, 4, 0, 0) };
    private readonly CheckBox _startup = new() { Text = "Start with Windows", AutoSize = true, Margin = new Padding(0, 8, 16, 0) };
    private readonly CheckBox _startMinimized = new() { Text = "Start minimized to tray", AutoSize = true, Margin = new Padding(0, 8, 0, 0) };
    private bool _populating;
    private bool _deviceSyncQueued;
    private bool _favoritesChanged;

    /// <summary>Raised after the theme setting changed; the window must be recreated to use it.</summary>
    public event EventHandler? ThemeChanged;

    public MainForm(EqController controller, AutoEqClient autoEq)
    {
        _c = controller;
        _autoEq = autoEq;

        // Sizes are given for 100% scaling. WinForms scales them to the monitor when layout resumes, so layout
        // stays suspended until every size is set.
        SuspendLayout();
        Text = "APO Switcher";
        Icon = AppIcon.Get(SystemInformation.IconSize);
        Font = Theme.UiFont;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Theme.CreateOnPointerScreen(this);
        ClientSize = new Size(790, 576);
        MinimumSize = new Size(620, 500);
        Padding = new Padding(16, 12, 16, 14);

        _devices.Columns.Add("Playback device", 500);
        _devices.Columns.Add("Status", 140);
        _setup.Text = "A device is missing or not set up? " + SetupLinkText;
        _setup.LinkArea = new LinkArea(_setup.Text.Length - SetupLinkText.Length, SetupLinkText.Length);
        _tips.SetToolTip(_setup, "Opens Equalizer APO's own Configurator (asks for admin rights). Tick your devices there, then restart Windows.");
        _tips.SetToolTip(_startup, "Runs APO Switcher when you sign in, so it can warn you when the EQ stops working.");
        _tips.SetToolTip(_startMinimized, "At sign-in, start hidden in the tray instead of opening this window.");
        _tips.SetToolTip(_repair, "Point Equalizer APO's config back to APO Switcher's preset.");

        var rows = new[]
        {
            HeaderRow(Theme.Caption("Preset"), _enabled),
            PresetRow(),
            _curve,
            _summary,
            HeaderRow(Theme.Caption("Apply to"), Theme.IconButton(Theme.RefreshGlyph, "Refresh the device list", _tips, (_, _) => Populate())),
            _devices,
            _setup,
            StatusRow(),
            StartupRow(),
        };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1 };
        foreach (var row in rows)
        {
            layout.Controls.Add(row);
            // The curve and the device list share the spare height; everything else takes what it needs.
            layout.RowStyles.Add(row == _curve || row == _devices ? new RowStyle(SizeType.Percent, 50) : new RowStyle(SizeType.AutoSize));
        }
        Controls.Add(layout);

        _preset.IsFavorite = _c.IsFavorite;
        _preset.FavoriteClicked += (_, name) => ToggleFavorite(name);
        _preset.DeleteClicked += (_, name) => DeletePreset(name);
        _preset.DropDownClosed += (_, _) => { if (_favoritesChanged) { _favoritesChanged = false; Populate(); } };
        _tips.SetToolTip(_preset, "Open the list to star presets (starred ones stay on top) or remove them with ✕.");
        _preset.SelectedIndexChanged += (_, _) => { if (!_populating) Do("select_preset", () => _c.SelectPreset(_preset.SelectedItem as string)); };
        _enabled.CheckedChanged += (_, _) => { if (!_populating) Do("toggle_enabled", () => _c.SetEnabled(_enabled.Checked)); };
        _devices.ItemChecked += (_, _) => QueueDeviceSync();
        _devices.Resize += (_, _) => FitColumns();
        _setup.LinkClicked += async (_, _) => await SetUpDevicesAsync();
        _repair.Click += (_, _) => Do("repair", _c.Apply);
        _startup.CheckedChanged += (_, _) => { if (!_populating) Do("toggle_startup", () => Startup.Set(_startup.Checked, _startMinimized.Checked)); };
        _startMinimized.CheckedChanged += (_, _) => { if (!_populating) Do("toggle_start_minimized", () => Startup.Set(_startup.Checked, _startMinimized.Checked)); };
        FormClosed += (_, _) => _tips.Dispose();
        ResumeLayout(false);
        PerformLayout();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Theme.CenterOn(this, Screen.FromControl(this).WorkingArea);
    }

    /// <summary>Reloads everything shown from the controller (presets, curve, devices, status).</summary>
    public void Populate()
    {
        _populating = true;
        try
        {
            _c.RefreshDevices();

            _preset.BeginUpdate();
            _preset.Items.Clear();
            foreach (var name in _c.OrderedPresetNames())
                _preset.Items.Add(name);
            _preset.SelectedItem = _c.Settings.Preset;
            _preset.EndUpdate();

            _enabled.Checked = _c.Settings.Enabled;
            ShowCurve();
            ShowDevices();
            _startup.Checked = Startup.IsEnabled;
            // Minimized is the default for a new startup entry; the box only means something once startup is on.
            _startMinimized.Checked = !Startup.IsEnabled || Startup.IsMinimized;
            _startMinimized.Enabled = Startup.IsEnabled;
            ShowReport(_c.CheckHealth());
        }
        finally
        {
            _populating = false;
        }
    }

    /// <summary>Shows a health report in the status line.</summary>
    public void ShowReport(HealthReport report)
    {
        _repair.Visible = report.ConfigChanged;
        if (report.WaitingForRestart)
        {
            var pending = _c.VisibleDevices.Where(d => _c.IsSelected(d.Id) && HealthCheck.WaitingForRestart(d)).Select(d => d.Name).Distinct();
            _status.ForeColor = Theme.Warn;
            _status.Text = $"Restart Windows to activate the EQ on {string.Join(", ", pending)}.";
        }
        else if (!report.Healthy)
        {
            _status.ForeColor = Theme.Bad;
            _status.Text = "Not working:\n• " + string.Join("\n• ", report.Problems);
        }
        else if (!_c.Settings.Enabled)
        {
            _status.ForeColor = SystemColors.GrayText;
            _status.Text = "EQ is off.";
        }
        else if (_c.Settings.Preset is null)
        {
            _status.ForeColor = SystemColors.GrayText;
            _status.Text = "Choose a preset, or add one with Import or Find online.";
        }
        else
        {
            var targets = _c.VisibleDevices.Where(d => _c.IsSelected(d.Id) && d.IsActive).Select(d => d.Name).Distinct().ToList();
            _status.ForeColor = Theme.Good;
            _status.Text = targets.Count > 0
                ? $"✓ Working: {_c.Settings.Preset} on {string.Join(", ", targets)}"
                : $"✓ Ready: {_c.Settings.Preset} applies as soon as a ticked device is plugged in";
        }
    }

    private void ShowCurve()
    {
        var preset = _c.LoadSelectedPreset();
        _curve.Preset = preset;
        _curve.Dimmed = !_c.Settings.Enabled;
        _curve.EmptyText = _preset.Items.Count == 0 ? "Add a preset with Import or Find online" : "No preset selected";
        _summary.Text = preset is null ? "" : Theme.Summary(preset) + (_c.Settings.Enabled ? "" : " · EQ is off");
    }

    private void ShowDevices()
    {
        _devices.BeginUpdate();
        _devices.Items.Clear();
        foreach (var device in _c.VisibleDevices)
        {
            var problem = HealthCheck.DeviceProblem(device);
            var item = new ListViewItem(new[] { device.DisplayName, HealthCheck.DeviceStatus(device) })
            {
                Tag = device.Id,
                Checked = _c.IsSelected(device.Id),
                UseItemStyleForSubItems = false,
                ToolTipText = problem ?? "",
            };
            item.SubItems[1].ForeColor = !device.IsActive ? SystemColors.GrayText
                : problem is null ? Theme.Good
                : HealthCheck.WaitingForRestart(device) ? Theme.Warn
                : Theme.Bad;
            _devices.Items.Add(item);
        }
        _devices.EndUpdate();
        FitColumns();
        _setup.Visible = _c.Apo is not null;
    }

    private static Control HeaderRow(Control left, Control right)
    {
        var row = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Margin = Padding.Empty };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        left.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
        right.Anchor = AnchorStyles.Right;
        row.Controls.Add(left);
        row.Controls.Add(right);
        return row;
    }

    private Control PresetRow()
    {
        var row = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, Margin = Padding.Empty };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.Controls.Add(_preset);
        row.Controls.Add(Theme.TextButton("Import…", ImportClicked));
        row.Controls.Add(Theme.TextButton("Find online…", FindOnlineClicked));
        return row;
    }

    /// <summary>Startup options on the left; help and the settings menu on the right.</summary>
    private Control StartupRow()
    {
        var options = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty, WrapContents = false, Anchor = AnchorStyles.Left };
        options.Controls.Add(_startup);
        options.Controls.Add(_startMinimized);

        var icons = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 4, 0, 0), WrapContents = false };
        icons.Controls.Add(Theme.IconButton(Theme.HelpGlyph, "How it works", _tips, (_, _) => ShowHelp()));
        var settings = Theme.IconButton(Theme.SettingsGlyph, "Settings", _tips, null);
        settings.Click += (_, _) => SettingsMenu().Show(settings, new Point(settings.Width, settings.Height), ToolStripDropDownDirection.AboveLeft);
        icons.Controls.Add(settings);

        return HeaderRow(options, icons);
    }

    /// <summary>The settings menu, rebuilt each time so its checkmarks are current.</summary>
    private ContextMenuStrip SettingsMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);

        var notify = new ToolStripMenuItem("Notify me when the EQ stops working") { Checked = _c.Settings.Notifications };
        notify.Click += (_, _) => Do("toggle_notifications", () => { _c.Settings.Notifications = !_c.Settings.Notifications; _c.SaveSettings(); });
        menu.Items.Add(notify);

        var theme = new ToolStripMenuItem("Theme");
        foreach (var mode in Enum.GetValues<ThemeMode>())
        {
            var item = new ToolStripMenuItem(mode == ThemeMode.System ? "Same as Windows" : mode.ToString()) { Checked = _c.Settings.Theme == mode };
            item.Click += (_, _) => SetTheme(mode);
            theme.DropDownItems.Add(item);
        }
        menu.Items.Add(theme);

        menu.Items.Add(new ToolStripMenuItem("Open presets folder", null, (_, _) => OpenFolder(_c.Presets.Folder)));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Reset APO Switcher…", null, (_, _) => ResetClicked()));
        return menu;
    }

    private void SetTheme(ThemeMode mode)
    {
        if (mode == _c.Settings.Theme) return;
        Do("set_theme", () => { _c.Settings.Theme = mode; _c.SaveSettings(); });
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ShowHelp()
    {
        using var help = new HelpForm(() => OpenFolder(_c.Presets.Folder));
        help.ShowDialog(this);
    }

    private void OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            Log.Error("open_folder_failed", ex, ("folder", folder));
            MessageBox.Show(this, $"Could not open {folder}: {ex.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ResetClicked()
    {
        var answer = MessageBox.Show(this,
            "Reset APO Switcher?\n\n" +
            "Equalizer APO's config goes back to how it was before APO Switcher, the startup entry is removed and " +
            "your settings are cleared. Your presets are kept.\n\nAPO Switcher closes afterwards.",
            Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.OK) return;
        try
        {
            _c.Reset();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("reset_failed", ex);
            MessageBox.Show(this, $"Reset did not finish: {ex.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            Populate();
        }
    }

    private Control StatusRow()
    {
        var row = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Margin = Padding.Empty };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.Controls.Add(_status);
        row.Controls.Add(_repair);
        return row;
    }

    /// <summary>
    /// Device checkboxes are reconciled after the event, not inside it. The native ListView also raises
    /// ItemChecked when it creates its window (briefly reporting items unchecked), and rebuilding the list
    /// inside its own notification crashes it. Deferring and comparing the final check states with the
    /// settings applies only real user changes.
    /// </summary>
    private void QueueDeviceSync()
    {
        if (_populating || _deviceSyncQueued) return;
        _deviceSyncQueued = true;
        _devices.BeginInvoke(SyncDevices);
    }

    private void SyncDevices()
    {
        _deviceSyncQueued = false;
        var changes = _devices.Items.Cast<ListViewItem>()
            .Select(item => (Id: (string)item.Tag!, item.Checked))
            .Where(d => d.Checked != _c.IsSelected(d.Id))
            .ToList();
        if (changes.Count > 0)
            Do("toggle_device", () => _c.SetDevicesSelected(changes));
    }

    private void ImportClicked(object? sender, EventArgs e)
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Import presets",
            Filter = "Presets (*.peace; *.txt)|*.peace;*.txt|All files (*.*)|*.*",
            Multiselect = true,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        var imported = new List<string>();
        var errors = new List<string>();
        foreach (var file in dialog.FileNames)
        {
            try
            {
                imported.Add(_c.ImportFile(file));
            }
            catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
            {
                Log.Error("import_failed", ex, ("file", file));
                errors.Add($"{Path.GetFileName(file)}: {ex.Message}");
            }
        }
        if (errors.Count > 0)
            MessageBox.Show(this, "Some files could not be imported:\n\n" + string.Join("\n\n", errors), Text,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        if (imported.Count > 0)
            Do("select_preset", () => _c.SelectPreset(imported[^1]));
    }

    private void FindOnlineClicked(object? sender, EventArgs e)
    {
        using var dialog = new OnlineSearchForm(_autoEq);
        if (dialog.ShowDialog(this) == DialogResult.OK && dialog.Result is { } preset)
            Do("add_online_preset", () => _c.SelectPreset(_c.AddPreset(preset)));
    }

    /// <summary>
    /// Stars or unstars a preset from the open dropdown. The list is re-sorted when it closes, so rows do not
    /// jump under the pointer while it is open.
    /// </summary>
    private void ToggleFavorite(string name)
    {
        try
        {
            _c.SetFavorite(name, !_c.IsFavorite(name));
            _favoritesChanged = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("toggle_favorite_failed", ex, ("name", name));
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void DeletePreset(string name)
    {
        var answer = MessageBox.Show(this, $"Remove the preset \"{name}\" from the list?\n\nIts file goes to the Recycle Bin, so you can restore it.",
            Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
        if (answer == DialogResult.OK)
            Do("delete_preset", () => _c.DeletePreset(name));
    }

    /// <summary>
    /// Opens Equalizer APO's Configurator (the only place devices can be added to APO; it needs admin rights)
    /// and refreshes when it closes, so newly ticked devices show up as "Restart needed".
    /// </summary>
    private async Task SetUpDevicesAsync()
    {
        if (_c.Apo is null) return;
        try
        {
            using var process = _c.Apo.LaunchConfigurator();
            Log.Info("configurator_opened");
            if (process is not null)
                await process.WaitForExitAsync();
            Log.Info("configurator_closed");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            Log.Info("configurator_cancelled"); // The user declined the admin prompt.
            return;
        }
        catch (Win32Exception ex)
        {
            Log.Error("configurator_launch_failed", ex);
            MessageBox.Show(this, $"Could not open the Equalizer APO Configurator: {ex.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        if (!IsDisposed) Populate();
    }

    /// <summary>Runs a user action; expected failures are logged and shown, and the window is refreshed either way.</summary>
    private void Do(string action, Action work)
    {
        try
        {
            work();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or InvalidOperationException)
        {
            Log.Error(action + "_failed", ex);
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        Populate();
    }

    private void FitColumns()
    {
        if (_devices.Columns.Count < 2) return;
        _devices.Columns[1].Width = (int)(140 * DeviceDpi / 96f);
        _devices.Columns[0].Width = Math.Max(120, _devices.ClientSize.Width - _devices.Columns[1].Width - 4);
    }
}

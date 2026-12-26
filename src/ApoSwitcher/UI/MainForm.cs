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
    private const string DownloadLinkText = "Download Equalizer APO";
    public const string PresetFileFilter = "Presets (*.peace; *.txt)|*.peace;*.txt|All files (*.*)|*.*";
    private const int PresetColumnWidth = 250;
    private const string DownloadUrl = "https://sourceforge.net/projects/equalizerapo/";

    private readonly EqController _c;
    private readonly AutoEqClient _autoEq;
    private readonly Updater _updater;
    private readonly GlobalHotkeys _hotkeys;
    private IconButton? _settings;
    private readonly ToolTip _tips = new();
    private readonly PresetListBox _presets = new() { Dock = DockStyle.Fill, AccessibleName = "Presets" };
    private readonly SortButton _sortByDate = new(byDate: true);
    private readonly SortButton _sortByName = new(byDate: false);
    private readonly Label _title = Theme.Heading("");
    private readonly ToggleSwitch _enabled = new() { OnText = "EQ on", OffText = "EQ off", AccessibleName = "EQ", Margin = new Padding(0, 2, 0, 2) };
    private readonly Button _edit;
    private readonly EqCurveView _curve = new() { Dock = DockStyle.Fill, Margin = new Padding(0, 6, 0, 2) };
    private readonly Label _summary = new() { AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(0, 0, 0, 4) };
    private readonly ListView _devices = new()
    {
        View = View.Details, CheckBoxes = true, FullRowSelect = true, Dock = DockStyle.Fill,
        HeaderStyle = ColumnHeaderStyle.Nonclickable, MultiSelect = false, ShowItemToolTips = true,
        Margin = new Padding(0, 3, 0, 3),
    };
    private readonly LinkLabel _setup = new() { AutoSize = true, LinkColor = Theme.Accent, ActiveLinkColor = Theme.Accent, Margin = new Padding(0, 6, 0, 0) };
    private readonly Label _status = new() { AutoSize = true, UseMnemonic = false, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 0, 6, 0) };
    private readonly Button _repair = new() { Text = "Repair", AutoSize = true, Visible = false, Anchor = AnchorStyles.None, Margin = new Padding(0, 0, 6, 0) };
    private Font? _bold;
    private bool _populating;
    private bool _deviceSyncQueued;

    /// <summary>Raised after the theme setting changed; the window must be recreated to use it.</summary>
    public event EventHandler? ThemeChanged;

    public MainForm(EqController controller, AutoEqClient autoEq, Updater updater, GlobalHotkeys hotkeys)
    {
        _c = controller;
        _autoEq = autoEq;
        _updater = updater;
        _hotkeys = hotkeys;

        // Sizes are given for 100% scaling. WinForms scales them to the monitor when layout resumes, so layout
        // stays suspended until every size is set.
        SuspendLayout();
        Text = "APO Switcher";
        Icon = AppIcon.Get(SystemInformation.IconSize);
        Font = Theme.UiFont;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Theme.CreateOnPointerScreen(this);
        ClientSize = new Size(900, 540);
        MinimumSize = new Size(800, 480);
        Padding = new Padding(16, 12, 16, 14);

        _title.AutoSize = false;
        _title.AutoEllipsis = true;
        _title.UseMnemonic = false;
        _title.TextAlign = ContentAlignment.BottomLeft; // Level with the "Presets" caption.
        _title.Height = 22;
        _devices.Columns.Add("Playback device", 400);
        _devices.Columns.Add("Status", 140);
        _tips.SetToolTip(_repair, "Point Equalizer APO's config back to APO Switcher's preset.");

        _edit = Theme.IconButton(Theme.EditGlyph, "Edit this preset", _tips, (_, _) => EditClicked());

        Controls.Add(WindowGrid());

        _presets.IsFavorite = _c.IsFavorite;
        _presets.FavoriteClicked += (_, name) => Do("toggle_favorite", () => _c.SetFavorite(name, !_c.IsFavorite(name)));
        _presets.DeleteClicked += (_, name) => DeletePreset(name);
        _presets.ShortcutClicked += (_, name) => EditShortcut(name);
        _presets.ShortcutText = name => _c.ShortcutOf(name) is var keys && keys == Keys.None ? null
            : Shortcut.Format(keys) + (_hotkeys.Failed(name) ? " (another program is using it)" : "");
        _presets.Moved += (_, move) => Do("move_preset", () => _c.MovePreset(move.Name, move.Index));
        _presets.SelectedIndexChanged += (_, _) => { if (!_populating) Do("select_preset", () => _c.SelectPreset(_presets.SelectedItem as string)); };
        _enabled.CheckedChanged += (_, _) => { if (!_populating) Do("toggle_enabled", () => _c.SetEnabled(_enabled.Checked)); };
        _devices.ItemChecked += (_, _) => QueueDeviceSync();
        _devices.Resize += (_, _) => FitColumns();
        _setup.LinkClicked += async (_, _) =>
        {
            if (_c.Apo is null) OpenInShell(DownloadUrl);
            else await SetUpDevicesAsync();
        };
        _repair.Click += (_, _) => Do("repair", _c.Apply);
        FormClosed += (_, _) => { _tips.Dispose(); _bold?.Dispose(); };
        ResumeLayout(false);
        PerformLayout();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Theme.CenterOn(this, Screen.FromControl(this).WorkingArea);
        ActiveControl = _presets; // The arrow keys switch presets right away.
    }

    /// <summary>Reloads everything shown from the controller (presets, curve, devices, status).</summary>
    public void Populate()
    {
        _populating = true;
        try
        {
            _c.RefreshDevices();

            ShowPresets();

            _enabled.Checked = _c.Settings.Enabled;
            ShowCurve();
            ShowDevices();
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

    private void ShowPresets()
    {
        var names = _c.OrderedPresetNames();
        // Refilling scrolls the list back to the top, so it is only done when something moved.
        if (!names.SequenceEqual(_presets.Items.Cast<string>()))
        {
            var top = _presets.TopIndex;
            _presets.BeginUpdate();
            _presets.Items.Clear();
            _presets.Items.AddRange(names.ToArray<object>());
            if (names.Count > 0) _presets.TopIndex = Math.Clamp(top, 0, names.Count - 1);
            _presets.EndUpdate();
        }
        _presets.SelectedIndex = _c.Settings.Preset is { } preset ? _presets.FindStringExact(preset) : -1;
        _presets.Invalidate();
        _sortByDate.Reversed = _c.SortReversed(byDate: true);
        _sortByName.Reversed = _c.SortReversed(byDate: false);
        _title.Text = _presets.SelectedItem as string ?? "No preset selected";
    }

    private void ShowCurve()
    {
        var preset = _c.LoadSelectedPreset();
        _curve.Preset = preset;
        _edit.Enabled = preset is not null;
        if (_settings is not null) _settings.Badge = _c.AvailableUpdate is not null;
        _curve.Dimmed = !_c.Settings.Enabled;
        _curve.EmptyText = _presets.Items.Count == 0 ? "Add a preset with Import or Find online" : "No preset selected";
        _summary.Text = preset is null ? "" : Theme.Summary(preset) + (_c.Settings.Enabled ? "" : " · EQ is off");
    }

    private void ShowDevices()
    {
        _devices.BeginUpdate();
        _devices.Items.Clear();
        foreach (var device in _c.VisibleDevices)
        {
            var problem = HealthCheck.DeviceProblem(device);
            var isDefault = device.Id.Equals(_c.DefaultDeviceId, StringComparison.OrdinalIgnoreCase);
            var item = new ListViewItem(new[] { device.DisplayName, HealthCheck.DeviceStatus(device) })
            {
                Tag = device.Id,
                Checked = _c.IsSelected(device.Id),
                UseItemStyleForSubItems = false,
                ToolTipText = problem ?? (isDefault ? "Windows' default playback device" : ""),
            };
            if (isDefault) item.Font = BoldFont();
            item.SubItems[1].ForeColor = !device.IsActive ? SystemColors.GrayText
                : problem is null ? Theme.Good
                : HealthCheck.WaitingForRestart(device) ? Theme.Warn
                : Theme.Bad;
            _devices.Items.Add(item);
        }
        _devices.EndUpdate();
        FitColumns();
        ShowSetupLink();
    }

    /// <summary>The list's font in bold, recreated when the list's font changes (e.g. after a DPI change).</summary>
    private Font BoldFont()
    {
        if (_bold is null || _bold.Size != _devices.Font.Size)
        {
            _bold?.Dispose();
            _bold = new Font(_devices.Font, FontStyle.Bold);
        }
        return _bold;
    }

    /// <summary>Below the device list: a link to set up devices in Equalizer APO, or to download it when it is missing.</summary>
    private void ShowSetupLink()
    {
        var (text, link, tip) = _c.Apo is null
            ? ("Equalizer APO is not installed. ", DownloadLinkText, "Opens Equalizer APO's download page. Install it, then restart Windows.")
            : ("A device is missing or not set up? ", SetupLinkText, "Opens Equalizer APO's own Configurator (asks for admin rights). Tick your devices there, then restart Windows.");
        _setup.Text = text + link;
        _setup.LinkArea = new LinkArea(text.Length, link.Length);
        _tips.SetToolTip(_setup, tip);
    }

    private static Control HeaderRow(Control left, Control right)
    {
        // Without GrowAndShrink a panel never gets smaller than WinForms' default 200 x 100.
        var row = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Margin = Padding.Empty };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        left.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
        right.Anchor = AnchorStyles.Right;
        row.Controls.Add(left);
        row.Controls.Add(right);
        return row;
    }

    /// <summary>Caption of the preset list with the two sort buttons.</summary>
    private Control PresetHeader()
    {
        var sorts = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty, WrapContents = false };
        AddSort(_sortByDate, "Sort by date added", byDate: true);
        AddSort(_sortByName, "Sort by name", byDate: false);
        return HeaderRow(Theme.Heading("Presets"), sorts);

        void AddSort(SortButton button, string text, bool byDate)
        {
            button.AccessibleName = text;
            _tips.SetToolTip(button, text + " (click again to reverse)");
            button.Click += (_, _) => Do("sort_presets", () => _c.SortPresets(byDate));
            sorts.Controls.Add(button);
        }
    }

    private Control PresetButtons()
    {
        var row = new TableLayoutPanel { ColumnCount = 2, Height = 34, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
        foreach (var button in new[] { Theme.TextButton("Import…", ImportClicked), Theme.TextButton("Find online…", FindOnlineClicked) })
        {
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            button.AutoSize = false; // An auto-sized button would not shrink to the row.
            button.Dock = DockStyle.Fill;
            button.Margin = row.Controls.Count == 0 ? new Padding(0, 0, 3, 0) : new Padding(3, 0, 0, 0);
            row.Controls.Add(button);
        }
        return row;
    }

    /// <summary>The right side between header and footer. The curve and the device list share the spare height.</summary>
    private Control Details()
    {
        var rows = new[]
        {
            _curve,
            _summary,
            HeaderRow(Theme.Caption("Apply to"), Theme.IconButton(Theme.RefreshGlyph, "Refresh the device list", _tips, (_, _) => Populate())),
            _devices,
            _setup,
        };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Margin = Padding.Empty };
        foreach (var row in rows)
        {
            layout.Controls.Add(row);
            layout.RowStyles.Add(row == _curve || row == _devices ? new RowStyle(SizeType.Percent, 50) : new RowStyle(SizeType.AutoSize));
        }
        return layout;
    }

    /// <summary>One grid for both sides, so the preset list lines up with the curve above and the footer below.</summary>
    private Control WindowGrid()
    {
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 3 };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, PresetColumnWidth));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 16));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var tools = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty, WrapContents = false };
        _edit.Margin = new Padding(0, 1, 12, 1);
        tools.Controls.Add(_edit);
        tools.Controls.Add(_enabled);
        var title = HeaderRow(_title, tools);
        _title.Anchor |= AnchorStyles.Right;
        var presetHeader = PresetHeader();
        title.Dock = presetHeader.Dock = DockStyle.Fill;
        var (buttons, status) = (PresetButtons(), StatusRow());
        status.Dock = DockStyle.Fill; // Grows with a long status; the buttons keep their height.
        buttons.Margin = status.Margin = new Padding(0, 10, 0, 0);

        grid.Controls.Add(presetHeader, 0, 0);
        grid.Controls.Add(title, 2, 0);
        var frame = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 6, 0, 0), Padding = new Padding(1), BackColor = Theme.Muted };
        frame.Controls.Add(_presets);
        grid.Controls.Add(frame, 0, 1);
        grid.Controls.Add(Details(), 2, 1);
        grid.Controls.Add(buttons, 0, 2);
        grid.Controls.Add(status, 2, 2);
        return grid;
    }

    /// <summary>The status on the left; help and the settings menu on the right.</summary>
    private Control StatusRow()
    {
        var icons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty, WrapContents = false, Anchor = AnchorStyles.Right };
        icons.Controls.Add(Theme.IconButton(Theme.HelpGlyph, "How it works", _tips, (_, _) => ShowHelp()));
        var settings = (IconButton)Theme.IconButton(Theme.SettingsGlyph, "Settings", _tips, null);
        _settings = settings;
        settings.Click += (_, _) => SettingsMenu().Show(settings, new Point(settings.Width, 0), ToolStripDropDownDirection.AboveLeft);
        icons.Controls.Add(settings);

        var row = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 3 };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.Controls.Add(_status);
        row.Controls.Add(_repair);
        row.Controls.Add(icons);
        return row;
    }

    /// <summary>The settings menu, rebuilt each time so its checkmarks are current.</summary>
    private ContextMenuStrip SettingsMenu()
    {
        var menu = new FlatMenu();
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);

        var startup = new ToolStripMenuItem("Start with Windows") { ToolTipText = "Runs APO Switcher when you sign in, so it can warn you when the EQ stops working." };
        var minimized = new ToolStripMenuItem("Start minimized to tray") { ToolTipText = "At sign-in, start hidden in the tray instead of opening this window." };
        var notify = new ToolStripMenuItem("Notify me when the EQ stops working");
        var autoUpdate = new ToolStripMenuItem("Check for updates automatically") { ToolTipText = "Once a day. You are asked before anything is installed." };
        autoUpdate.Click += (_, _) => Toggle("toggle_update_check", () => { _c.Settings.CheckForUpdates = !_c.Settings.CheckForUpdates; _c.SaveSettings(); });
        startup.Click += (_, _) => Toggle("toggle_startup", () => Startup.Set(!Startup.IsEnabled, minimized: true));
        minimized.Click += (_, _) => Toggle("toggle_start_minimized", () => Startup.Set(enabled: true, !Startup.IsMinimized));
        notify.Click += (_, _) => Toggle("toggle_notifications", () => { _c.Settings.Notifications = !_c.Settings.Notifications; _c.SaveSettings(); });
        ShowChecks();
        // The menu stays open after a checkbox, so several can be changed in one go.
        menu.Closing += (_, e) => e.Cancel = e.CloseReason == ToolStripDropDownCloseReason.ItemClicked && (startup.Selected || minimized.Selected || notify.Selected || autoUpdate.Selected);

        var close = new ToolStripMenuItem("When I close the window") { ToolTipText = "Your EQ stays on either way." };
        foreach (var (text, toTray) in new[] { ("Keep running in the tray", true), ("Exit APO Switcher", false) })
        {
            var item = new ToolStripMenuItem(text) { Checked = _c.Settings.CloseToTray == toTray };
            item.Click += (_, _) => Do("set_close_to_tray", () => { _c.Settings.CloseToTray = toTray; _c.SaveSettings(); });
            close.DropDownItems.Add(item);
        }

        menu.Items.AddRange(startup, minimized, close, new ToolStripSeparator(), notify);

        void Toggle(string action, Action work)
        {
            Do(action, work);
            ShowChecks();
        }

        void ShowChecks()
        {
            startup.Checked = minimized.Enabled = Startup.IsEnabled;
            minimized.Checked = Startup.IsMinimized;
            notify.Checked = _c.Settings.Notifications;
            autoUpdate.Checked = _c.Settings.CheckForUpdates;
        }

        var theme = new ToolStripMenuItem("Theme");
        foreach (var mode in Enum.GetValues<ThemeMode>())
        {
            var item = new ToolStripMenuItem(mode == ThemeMode.System ? "Same as Windows" : mode.ToString()) { Checked = _c.Settings.Theme == mode };
            item.Click += (_, _) => SetTheme(mode);
            theme.DropDownItems.Add(item);
        }
        menu.Items.Add(theme);

        menu.Items.Add(new ToolStripMenuItem("Open presets folder", null, (_, _) => OpenFolder(_c.Presets.Folder)));
        menu.Items.Add(new ToolStripMenuItem("Reset APO Switcher…", null, (_, _) => ResetClicked()));
        menu.Items.Add(new ToolStripSeparator());
        var update = new ToolStripMenuItem(_c.AvailableUpdate is { } found ? $"Update to version {found.Version}…" : "Check for updates…", null, (_, _) => ShowUpdate(prompt: false));
        menu.Items.AddRange(update, autoUpdate);
        menu.Items.Add(new ToolStripMenuItem($"APO Switcher {Updater.Current}") { Enabled = false });
        return menu;
    }

    private void SetTheme(ThemeMode mode)
    {
        if (mode == _c.Settings.Theme) return;
        Do("set_theme", () => { _c.Settings.Theme = mode; _c.SaveSettings(); });
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Opens the update dialog; with <paramref name="prompt"/>, for the update that was already found.</summary>
    public void ShowUpdate(bool prompt)
    {
        using (var dialog = new UpdateForm(_c, _updater, prompt))
            dialog.ShowDialog(this);
        if (!IsDisposed) Populate();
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
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("open_folder_failed", ex, ("folder", folder));
            MessageBox.Show(this, $"Could not open {folder}: {ex.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        OpenInShell(folder);
    }

    /// <summary>Opens a folder in Explorer or a web page in the default browser.</summary>
    private void OpenInShell(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Win32Exception ex)
        {
            Log.Error("open_failed", ex, ("target", target));
            MessageBox.Show(this, $"Could not open {target}: {ex.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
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
            Filter = PresetFileFilter,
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

    private void EditClicked()
    {
        if (_c.LoadSelectedPreset() is not { } preset) return;
        using var editor = new PresetEditorForm(_c, _autoEq, preset);
        editor.ShowDialog(this);
        var previewed = _c.EndPreview();
        if (editor.SavedName is { } saved) Do("select_preset", () => _c.SelectPreset(saved));
        else if (previewed) Do("end_preview", _c.Apply);
    }

    private void FindOnlineClicked(object? sender, EventArgs e)
    {
        using var dialog = new OnlineSearchForm(_autoEq);
        if (dialog.ShowDialog(this) == DialogResult.OK && dialog.Result is { } preset)
            Do("add_online_preset", () => _c.SelectPreset(_c.AddPreset(preset)));
    }

    /// <summary>Records a new shortcut in a small box below the preset's row.</summary>
    private void EditShortcut(string name)
    {
        var row = _presets.FindStringExact(name);
        if (row < 0) return;
        var below = _presets.PointToScreen(new Point(0, _presets.GetItemRectangle(row).Bottom));

        _hotkeys.Clear(); // Otherwise the combinations already in use would switch presets instead of being recorded.
        var box = new ShortcutForm(name, _c.ShortcutOf(name), _hotkeys.IsAvailable,
            keys => _c.Shortcuts().FirstOrDefault(s => s.Keys == keys && !s.Preset.Equals(name, StringComparison.OrdinalIgnoreCase)).Preset);
        var screen = Screen.FromPoint(below).WorkingArea;
        box.Location = new Point(Math.Min(below.X, screen.Right - box.Width), Math.Min(below.Y, screen.Bottom - box.Height));
        box.FormClosed += (_, _) =>
        {
            if (box.Result is { } keys) Do("set_shortcut", () => _c.SetShortcut(name, keys));
            _hotkeys.Register(_c.Shortcuts());
            if (!IsDisposed) _presets.Invalidate();
        };
        box.Show(this); // Not ShowDialog: a click outside has to close it.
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

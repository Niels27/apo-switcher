using System.Diagnostics;
using ApoSwitcher.Online;

namespace ApoSwitcher.UI;

/// <summary>
/// Checks for a new version and installs it: downloads it, swaps the exe and restarts the app. Opened from the
/// settings menu, or by itself at startup for a release marked important (<paramref name="prompt"/>).
/// </summary>
internal sealed class UpdateForm : Form
{
    private readonly EqController _c;
    private readonly Updater _updater;
    private readonly CancellationTokenSource _cts = new();
    private readonly Label _message = new() { AutoSize = true, MaximumSize = new Size(420, 0), Margin = new Padding(0, 0, 0, 8) };
    private readonly LinkLabel _notes = new() { Text = "What's new", AutoSize = true, Visible = false, Margin = new Padding(0, 0, 0, 10) };
    private readonly ProgressBar _progress = new() { Dock = DockStyle.Fill, Visible = false, Height = 8, Margin = new Padding(0, 0, 0, 10) };
    private readonly CheckBox _skip = new() { Text = "Don't remind me about this version", AutoSize = true, Visible = false, Margin = new Padding(0, 0, 0, 10) };
    private readonly Button _update;
    private readonly Button _close;
    private UpdateInfo? _found;

    public UpdateForm(EqController controller, Updater updater, bool prompt)
    {
        _c = controller;
        _updater = updater;
        SuspendLayout(); // Until all sizes are set, see MainForm.
        Text = "Update APO Switcher";
        Font = Theme.UiFont;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Theme.CreateOnPointerScreen(this);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        Padding = new Padding(18, 14, 18, 14);
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        MinimumSize = new Size(440, 0);

        _notes.LinkColor = _notes.ActiveLinkColor = Theme.Accent;
        _notes.LinkClicked += (_, _) => OpenPage();
        _update = Theme.TextButton("Update now", async (_, _) => await UpdateAsync());
        _update.Visible = false;
        _close = Theme.TextButton(prompt ? "Later" : "Close", (_, _) => Close());
        _close.Margin = new Padding(6, 2, 0, 2);
        AcceptButton = _update;
        CancelButton = _close;

        var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Anchor = AnchorStyles.Right, Margin = Padding.Empty, WrapContents = false };
        buttons.Controls.Add(_update);
        buttons.Controls.Add(_close);
        var layout = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, Dock = DockStyle.Fill };
        layout.Controls.AddRange(new Control[] { _message, _notes, _progress, _skip, buttons });
        Controls.Add(layout);

        Load += async (_, _) =>
        {
            Theme.CenterOn(this, Owner?.Bounds ?? Screen.FromControl(this).WorkingArea);
            if (prompt && _c.AvailableUpdate is { } known) Show(known, offerSkip: true);
            else await CheckAsync();
        };
        FormClosing += (_, e) =>
        {
            if (!_close.Enabled) e.Cancel = true; // While the exe is being swapped.
            else _cts.Cancel();
        };
        FormClosed += (_, _) => SaveSkip();
        ResumeLayout(false);
        PerformLayout();
    }

    private async Task CheckAsync()
    {
        _message.Text = $"Checking for updates… You have version {Updater.Current}.";
        try
        {
            var update = await _updater.CheckAsync(_cts.Token);
            if (IsDisposed) return;
            _c.AvailableUpdate = update;
            if (update is null) _message.Text = $"You have the latest version, {Updater.Current}.";
            else Show(update, offerSkip: false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or FormatException)
        {
            if (IsDisposed) return;
            Log.Warn("update_check_failed", ("error", ex.Message));
            ShowError($"Could not check for updates: {ex.Message}");
        }
    }

    private void Show(UpdateInfo update, bool offerSkip)
    {
        _found = update;
        _message.Text = $"Version {update.Version} is available. You have {Updater.Current}.\n\n" +
                        "Updating takes a few seconds and restarts APO Switcher. Your presets and settings stay.";
        _notes.Visible = _update.Visible = true;
        _skip.Visible = offerSkip;
        _update.Focus();
    }

    private async Task UpdateAsync()
    {
        if (_found is not { } update || Environment.ProcessPath is not { } exe) return;
        _update.Enabled = _skip.Enabled = false;
        _progress.Visible = true;
        _message.Text = $"Downloading version {update.Version}…";
        try
        {
            var file = await _updater.DownloadAsync(update, exe, new Progress<int>(p => _progress.Value = Math.Clamp(p, 0, 100)), _cts.Token);
            _close.Enabled = false;
            Updater.Install(file, exe);
            // The new process waits until this one has exited, so it can take over as the single instance.
            Process.Start(new ProcessStartInfo(exe) { ArgumentList = { Program.AfterUpdateArgument, Environment.ProcessId.ToString() } });
            Application.Exit();
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
            // The window was closed.
        }
        catch (UnauthorizedAccessException ex)
        {
            Log.Error("update_failed", ex);
            ShowError("APO Switcher cannot replace its own file in this folder. Download the new version from the release page instead.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidDataException or IOException
                                       or FormatException or System.ComponentModel.Win32Exception)
        {
            Log.Error("update_failed", ex);
            ShowError($"The update failed: {ex.Message}\n\nYour current version still works. You can also download the new version from the release page.");
        }
    }

    private void ShowError(string message)
    {
        _message.Text = message;
        _message.ForeColor = Theme.Bad;
        _progress.Visible = false;
        _notes.Text = "Open the release page";
        _notes.Visible = true;
        _close.Enabled = _skip.Enabled = true;
        _update.Enabled = _found is not null;
        _update.Text = "Try again";
    }

    private void OpenPage()
    {
        var page = _found?.Page.ToString() ?? "https://github.com/Niels27/apo-switcher/releases/latest";
        try
        {
            Process.Start(new ProcessStartInfo(page) { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            Log.Error("open_failed", ex, ("target", page));
        }
    }

    private void SaveSkip()
    {
        if (!_skip.Visible || !_skip.Checked || _found is null) return;
        _c.Settings.SkippedVersion = _found.Version.ToString();
        try
        {
            _c.SaveSettings();
        }
        catch (IOException ex)
        {
            Log.Error("save_settings_failed", ex);
        }
    }
}

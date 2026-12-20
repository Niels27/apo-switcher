using ApoSwitcher.Online;
using ApoSwitcher.Presets;

namespace ApoSwitcher.UI;

/// <summary>
/// Edits a preset by dragging dots on its curve or typing values. Changes are audible right away through
/// <see cref="EqController.Preview"/>; nothing is saved until Save, and the caller ends the preview.
/// </summary>
internal sealed class PresetEditorForm : Form
{
    private static readonly (string Text, FilterType Type)[] Types =
    {
        ("Peak", FilterType.PK), ("Low shelf", FilterType.LSC), ("High shelf", FilterType.HSC),
        ("Low-pass", FilterType.LPQ), ("High-pass", FilterType.HPQ),
    };

    private readonly EqController _c;
    private readonly AutoEqClient _autoEq;
    private readonly PresetDraft _draft;
    private readonly ToolTip _tips = new();
    private readonly TextBox _name = new() { Dock = DockStyle.Fill, MaxLength = 100, AccessibleName = "Preset name", Margin = new Padding(0, 0, 8, 0) };
    private readonly Label _nameHint = new() { AutoSize = true, ForeColor = SystemColors.GrayText, Anchor = AnchorStyles.Left, Margin = Padding.Empty };
    private readonly EqEditView _curve;
    private readonly ListView _bands = new()
    {
        View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = true, Dock = DockStyle.Fill,
        HeaderStyle = ColumnHeaderStyle.Nonclickable, Margin = new Padding(0, 0, 16, 0), AccessibleName = "Bands",
    };
    private readonly CheckBox _on = new() { Text = "On", AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly ComboBox _type = new() { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Type" };
    private readonly NumericUpDown _frequency = new() { Minimum = 1, Maximum = 48_000, AccessibleName = "Frequency in Hz" };
    private readonly NumericUpDown _gain = new() { Minimum = -30, Maximum = 30, DecimalPlaces = 1, Increment = 0.5m, AccessibleName = "Gain in dB" };
    private readonly NumericUpDown _q = new() { Minimum = 0.01m, Maximum = 100, DecimalPlaces = 2, Increment = 0.1m, AccessibleName = "Q" };
    private readonly Button _add;
    private readonly Button _remove;
    private readonly NumericUpDown _preamp = new() { Minimum = -60, Maximum = 30, DecimalPlaces = 1, Increment = 0.5m, Width = 70, Anchor = AnchorStyles.Left, Margin = Padding.Empty, AccessibleName = "Preamp in dB" };
    private readonly CheckBox _auto = new() { Text = "Prevent clipping", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(12, 0, 0, 0) };
    private readonly Label _status = new() { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(12, 0, 0, 0) };
    private readonly CheckBox _original = new() { Text = "Hear original", AutoSize = true, Anchor = AnchorStyles.Right, Margin = Padding.Empty };
    private readonly Button _undo;
    private readonly Button _save;
    private readonly System.Windows.Forms.Timer _previewDelay = new() { Interval = 100 };
    private string? _previewError;
    private bool _showing;

    public PresetEditorForm(EqController controller, AutoEqClient autoEq, EqPreset preset)
    {
        _c = controller;
        _autoEq = autoEq;
        _draft = new PresetDraft(preset);
        _curve = new EqEditView(_draft) { Dock = DockStyle.Fill, Margin = new Padding(0, 10, 0, 4) };

        SuspendLayout(); // Until all sizes are set, see MainForm.
        Text = "Edit preset";
        Font = Theme.UiFont;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Theme.CreateOnPointerScreen(this);
        ClientSize = new Size(860, 600);
        MinimumSize = new Size(700, 540);
        Padding = new Padding(16, 14, 16, 14);
        ShowInTaskbar = false;
        MinimizeBox = false;
        ShowIcon = false;

        _add = Theme.TextButton("Add band", (_, _) => Edit(() => _draft.Add(1000, EqResponse.GainDb(_draft.Current, 1000))));
        _remove = Theme.TextButton("Remove", (_, _) => Edit(_draft.RemoveSelected));
        _undo = Theme.TextButton("Undo", (_, _) => _draft.Undo());
        _save = Theme.TextButton("Save as new", (_, _) => SaveClicked());
        var cancel = Theme.TextButton("Cancel", (_, _) => Close());
        CancelButton = cancel;

        _name.Text = preset.Name;
        _type.Items.AddRange(Types.Select(t => (object)t.Text).ToArray());
        foreach (var title in new[] { "Band", "Frequency", "Gain", "Q" })
            _bands.Columns.Add(title).TextAlign = title == "Band" ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        _tips.SetToolTip(_auto, "Sets the preamp just low enough that boosts cannot distort.");
        _tips.SetToolTip(_original, "Plays the preset as it was before your changes, so you can compare.");
        _tips.SetToolTip(_undo, "Undo the last change (Ctrl+Z)");

        Controls.Add(WindowGrid(cancel));

        _draft.Changed += (_, _) => { ShowDraft(); QueuePreview(); };
        _name.TextChanged += (_, _) => ShowSaveState();
        _bands.SelectedIndexChanged += (_, _) => { if (!_showing && _bands.SelectedIndices.Count > 0) _draft.Select(_bands.SelectedIndices[0]); };
        _bands.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete && _draft.CanRemove) Edit(_draft.RemoveSelected); };
        _bands.Resize += (_, _) => { if (_bands.IsHandleCreated) BeginInvoke(FitColumns); }; // Once the list has settled, or it keeps a scrollbar.
        _on.CheckedChanged += (_, _) => Edit(() => _draft.SetBand(_draft.SelectedBand with { Enabled = _on.Checked }));
        _type.SelectedIndexChanged += (_, _) => Edit(() => _draft.SetType(Types[_type.SelectedIndex].Type));
        _frequency.ValueChanged += (_, _) => Edit(() => _draft.SetBand(_draft.SelectedBand with { Frequency = (double)_frequency.Value }));
        _gain.ValueChanged += (_, _) => Edit(() => _draft.SetBand(_draft.SelectedBand with { Gain = (double)_gain.Value }));
        _q.ValueChanged += (_, _) => Edit(() => _draft.SetBand(_draft.SelectedBand with { Q = (double)_q.Value }));
        _preamp.ValueChanged += (_, _) => Edit(() => _draft.SetPreamp((double)_preamp.Value));
        _auto.CheckedChanged += (_, _) => Edit(() => _draft.SetAutoPreamp(_auto.Checked));
        _original.CheckedChanged += (_, _) => QueuePreview();
        _previewDelay.Tick += (_, _) => { _previewDelay.Stop(); Preview(); };
        Load += (_, _) =>
        {
            Theme.CenterOn(this, Owner?.Bounds ?? Screen.FromControl(this).WorkingArea);
            FitColumns();
            ActiveControl = _curve;
        };
        FormClosed += (_, _) => { _previewDelay.Dispose(); _tips.Dispose(); };
        ShowDraft();
        ResumeLayout(false);
        PerformLayout();
    }

    /// <summary>Name the preset was saved under, or null when the window was closed without saving.</summary>
    public string? SavedName { get; private set; }

    private Control WindowGrid(Button cancel)
    {
        var name = Row(1, Caption("Name"), _name, _nameHint);
        var hint = Caption("Drag a dot to change it, scroll to make it wider or narrower, double-click to add one.");
        hint.ForeColor = SystemColors.GrayText;
        hint.Margin = new Padding(0, 0, 0, 10);

        var bands = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
        bands.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bands.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 290));
        bands.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        bands.Controls.Add(_bands);
        bands.Controls.Add(BandFields());

        var preamp = Row(3, Caption("Preamp (dB)"), _preamp, _auto, _status, _original);
        preamp.Margin = new Padding(0, 10, 0, 0);

        var source = Theme.TextButton("Load values from…", (_, _) => { });
        source.Click += (_, _) => SourceMenu().Show(source, Point.Empty, ToolStripDropDownDirection.AboveRight);
        _undo.Anchor = AnchorStyles.Left;
        cancel.Margin = new Padding(0, 2, 0, 2);
        var footer = Row(1, source, _undo, _save, cancel);
        footer.Margin = new Padding(0, 10, 0, 0);

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1 };
        foreach (var row in new[] { name, _curve, hint, bands, preamp, footer })
        {
            grid.Controls.Add(row);
            grid.RowStyles.Add(row == _curve ? new RowStyle(SizeType.Percent, 100)
                : row == bands ? new RowStyle(SizeType.Absolute, 186)
                : new RowStyle(SizeType.AutoSize));
        }
        return grid;
    }

    /// <summary>The values of the selected band, for typing exact numbers.</summary>
    private Control BandFields()
    {
        var fields = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var (text, field) in new (string, Control)[] { ("Type", _type), ("Frequency (Hz)", _frequency), ("Gain (dB)", _gain), ("Q (narrowness)", _q) })
        {
            var caption = Caption(text);
            caption.Margin = new Padding(0, 0, 10, 8);
            field.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            field.Margin = new Padding(0, 0, 0, 8);
            fields.Controls.Add(caption);
            fields.Controls.Add(field);
        }
        var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty, Anchor = AnchorStyles.Right };
        _remove.Margin = new Padding(0, 2, 0, 2);
        buttons.Controls.Add(_add);
        buttons.Controls.Add(_remove);
        fields.Controls.Add(_on);
        fields.Controls.Add(buttons);
        return fields;
    }

    private static Label Caption(string text) => new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 8, 0) };

    /// <summary>A single row of controls in which column <paramref name="wide"/> takes the spare width.</summary>
    private static Control Row(int wide, params Control[] controls)
    {
        var row = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = controls.Length, Margin = Padding.Empty };
        for (var i = 0; i < controls.Length; i++)
        {
            row.ColumnStyles.Add(i == wide ? new ColumnStyle(SizeType.Percent, 100) : new ColumnStyle(SizeType.AutoSize));
            row.Controls.Add(controls[i]);
        }
        return row;
    }

    /// <summary>Runs a change the user made in a field or with a button, as one undo step.</summary>
    private void Edit(Action change)
    {
        if (_showing) return;
        _draft.Checkpoint();
        change();
    }

    private void ShowDraft()
    {
        _showing = true;
        try
        {
            ShowBands();
            var band = _draft.SelectedBand;
            _on.Checked = band.Enabled;
            _type.SelectedIndex = TypeIndex(band.Type);
            _frequency.Value = (decimal)band.Frequency;
            _gain.Enabled = band.Gain is not null;
            _gain.Value = (decimal)(band.Gain ?? 0);
            _q.Enabled = band.Q is not null;
            _q.Value = (decimal)(band.Q ?? 0.71);
            _auto.Checked = _draft.AutoPreamp;
            _preamp.Enabled = !_draft.AutoPreamp;
            _preamp.Value = (decimal)_draft.Current.Preamp;
            _add.Enabled = _draft.CanAdd;
            _remove.Enabled = _draft.CanRemove;
            _undo.Enabled = _draft.CanUndo;
            ShowStatus();
            ShowSaveState();
        }
        finally
        {
            _showing = false;
        }
    }

    private void ShowBands()
    {
        var filters = _draft.Current.Filters;
        while (_bands.Items.Count > filters.Count) _bands.Items.RemoveAt(_bands.Items.Count - 1);
        while (_bands.Items.Count < filters.Count) _bands.Items.Add(new ListViewItem(new[] { "", "", "", "" }));
        for (var i = 0; i < filters.Count; i++)
        {
            var f = filters[i];
            var texts = new[] { Types[TypeIndex(f.Type)].Text, Theme.Hz(f.Frequency), f.Gain is { } gain ? Theme.Db(gain) : "", f.Q is { } q ? ApoFormat.Num(q) : "" };
            var item = _bands.Items[i];
            for (var column = 0; column < texts.Length; column++)
                if (item.SubItems[column].Text != texts[column]) item.SubItems[column].Text = texts[column];
            var color = f.Enabled ? _bands.ForeColor : SystemColors.GrayText;
            if (item.ForeColor != color) item.ForeColor = color;
            // Windows' own highlight is too faint while the curve has the focus.
            var back = i == _draft.Selected ? Theme.Blend(_bands.BackColor, Theme.Accent, 0.3) : _bands.BackColor;
            if (item.BackColor != back) item.BackColor = back;
        }
        if (_bands.SelectedIndices.Count == 1 && _bands.SelectedIndices[0] == _draft.Selected) return;
        _bands.SelectedIndices.Clear();
        _bands.SelectedIndices.Add(_draft.Selected);
        _bands.EnsureVisible(_draft.Selected);
    }

    private static int TypeIndex(FilterType type) => type switch
    {
        FilterType.LP => 3,
        FilterType.HP => 4,
        _ => Array.FindIndex(Types, t => t.Type == type),
    };

    private void ShowStatus()
    {
        (_status.Text, _status.ForeColor) =
            _previewError is { } error ? (error, Theme.Bad)
            : !_draft.AutoPreamp && _draft.ClippingDb > 0 ? ($"Can distort: up to {Theme.Db(_draft.ClippingDb)} too loud", Theme.Warn)
            : !_c.Settings.Enabled ? ("EQ is off, so you will not hear changes", SystemColors.GrayText)
            : ("", SystemColors.GrayText);
    }

    private void ShowSaveState()
    {
        var blank = string.IsNullOrWhiteSpace(_name.Text);
        var name = PresetStore.SanitizeName(_name.Text);
        var exists = !blank && _c.Presets.Exists(name);
        _nameHint.Text = !exists ? ""
            : name.Equals(_draft.Original.Name, StringComparison.OrdinalIgnoreCase) ? "Change the name to keep the original"
            : "Another preset has this name";
        _save.Text = exists ? "Replace…" : "Save as new";
        _save.Enabled = !blank && (_draft.IsChanged || !exists);
    }

    // Not restarted while it runs, so the sound also follows during a long drag.
    private void QueuePreview() => _previewDelay.Enabled = true;

    private void Preview()
    {
        try
        {
            _c.Preview(_original.Checked ? _draft.Original : _draft.Current);
            _previewError = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            if (_previewError is null) Log.Error("preview_failed", ex);
            _previewError = "You cannot hear changes: " + ex.Message;
        }
        ShowStatus();
    }

    private ContextMenuStrip SourceMenu()
    {
        var menu = new FlatMenu();
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
        menu.Items.Add(new ToolStripMenuItem("Preset file…", null, (_, _) => LoadFromFile()));
        menu.Items.Add(new ToolStripMenuItem("Online database…", null, (_, _) => LoadFromOnline()));
        return menu;
    }

    private void LoadFromFile()
    {
        using var dialog = new OpenFileDialog { Title = "Load values from a preset file", Filter = MainForm.PresetFileFilter };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var preset = EqController.ReadFile(dialog.FileName);
            Edit(() => _draft.Load(preset));
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
        {
            Log.Error("load_values_failed", ex, ("file", dialog.FileName));
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void LoadFromOnline()
    {
        using var dialog = new OnlineSearchForm(_autoEq);
        if (dialog.ShowDialog(this) == DialogResult.OK && dialog.Result is { } preset)
            Edit(() => _draft.Load(preset));
    }

    private void SaveClicked()
    {
        var name = PresetStore.SanitizeName(_name.Text);
        var replace = _c.Presets.Exists(name);
        if (replace && MessageBox.Show(this,
                $"Replace \"{name}\" with your version?\n\nThe old version goes to the Recycle Bin. To keep both, cancel and change the name.",
                Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        try
        {
            SavedName = _c.SavePreset(_draft.Current with { Name = name }, replace);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            Log.Error("save_preset_failed", ex, ("name", name));
            MessageBox.Show(this, $"Could not save the preset: {ex.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        DialogResult = DialogResult.OK;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // The name field keeps its own undo.
        if (keyData == (Keys.Control | Keys.Z) && !_name.Focused)
        {
            _draft.Undo();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        var byUser = e.CloseReason is CloseReason.UserClosing or CloseReason.None;
        if (SavedName is not null || !byUser || !_draft.IsChanged) return;
        e.Cancel = MessageBox.Show(this, "Close without saving your changes?", Text, MessageBoxButtons.OKCancel,
            MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK;
    }

    private void FitColumns()
    {
        if (_bands.Columns.Count < 4) return;
        var width = (_bands.ClientSize.Width - 4) / 4;
        foreach (ColumnHeader column in _bands.Columns) column.Width = width;
    }
}

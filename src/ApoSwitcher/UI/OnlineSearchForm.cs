using System.Globalization;
using ApoSwitcher.Online;
using ApoSwitcher.Presets;

namespace ApoSwitcher.UI;

/// <summary>
/// Browser over the whole AutoEq database: a sortable, filterable table of every measurement, with a preview
/// (curve and filter values) of the selected one. On OK, <see cref="Result"/> holds the downloaded preset.
/// </summary>
internal sealed class OnlineSearchForm : Form
{
    private static readonly string[] ColumnTitles = { "Headphone", "Measured by", "Rig" };

    private readonly AutoEqClient _client;
    private readonly CancellationTokenSource _cts = new();
    private readonly TextBox _filter = new() { Dock = DockStyle.Fill, PlaceholderText = "Filter by headphone, measured by or rig", Enabled = false, Margin = new Padding(0, 0, 0, 4) };
    private readonly Label _status = new() { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 6), ForeColor = SystemColors.GrayText };
    private readonly ListView _list = new()
    {
        View = View.Details, VirtualMode = true, FullRowSelect = true, MultiSelect = false, HideSelection = false,
        Dock = DockStyle.Fill, HeaderStyle = ColumnHeaderStyle.Clickable,
    };
    private readonly Label _previewTitle = new() { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 2) };
    private readonly Label _previewSummary = new() { AutoSize = true, Dock = DockStyle.Fill, ForeColor = SystemColors.GrayText, Margin = new Padding(0, 0, 0, 6) };
    private readonly EqCurveView _curve = new() { Dock = DockStyle.Fill, EmptyText = "Select a headphone to preview its EQ" };
    private readonly ListView _filters = new()
    {
        View = View.Details, FullRowSelect = true, Dock = DockStyle.Fill, HeaderStyle = ColumnHeaderStyle.Nonclickable, Margin = new Padding(0, 6, 0, 0),
    };
    private readonly Button _add = new() { Text = "Add preset", AutoSize = true, Enabled = false };
    private readonly Button _cancel = new() { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
    private readonly System.Windows.Forms.Timer _filterDelay = new() { Interval = 150 };
    private readonly System.Windows.Forms.Timer _previewDelay = new() { Interval = 250 };

    private IReadOnlyList<AutoEqEntry> _index = Array.Empty<AutoEqEntry>();
    private List<AutoEqEntry> _view = new();
    private int _sortColumn;
    private bool _sortAscending = true;
    private CancellationTokenSource? _previewCts;

    public OnlineSearchForm(AutoEqClient client)
    {
        _client = client;
        SuspendLayout(); // Until all sizes are set, see MainForm.
        Text = "Find a preset online (AutoEq database)";
        Font = Theme.UiFont;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Theme.CreateOnPointerScreen(this);
        ClientSize = new Size(860, 560);
        MinimumSize = new Size(640, 420);
        Padding = new Padding(14);
        ShowInTaskbar = false;
        MinimizeBox = false;
        AcceptButton = _add;
        CancelButton = _cancel;

        foreach (var title in ColumnTitles)
            _list.Columns.Add(title);
        _filters.Columns.Add("Type");
        _filters.Columns.Add("Frequency").TextAlign = HorizontalAlignment.Right;
        _filters.Columns.Add("Gain").TextAlign = HorizontalAlignment.Right;
        _filters.Columns.Add("Q").TextAlign = HorizontalAlignment.Right;
        _previewTitle.Font = new Font(Theme.UiFont, FontStyle.Bold);

        var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel2 };
        split.Panel1.Controls.Add(_list);
        split.Panel2.Controls.Add(PreviewPanel());
        split.Panel2.Padding = new Padding(10, 0, 0, 0);

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 10, 0, 0) };
        buttons.Controls.Add(_cancel);
        buttons.Controls.Add(_add);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1 };
        layout.Controls.Add(FilterRow());
        layout.Controls.Add(_status);
        layout.Controls.Add(split);
        layout.Controls.Add(buttons);
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(layout);

        _list.RetrieveVirtualItem += (_, e) => e.Item = Row(_view[e.ItemIndex]);
        _list.ColumnClick += (_, e) => SortBy(e.Column);
        _list.SelectedIndexChanged += (_, _) => SelectionChanged();
        _list.DoubleClick += (_, _) => AddSelected();
        _filter.TextChanged += (_, _) => { _filterDelay.Stop(); _filterDelay.Start(); };
        _filter.KeyDown += (_, e) => { if (e.KeyCode == Keys.Down && _view.Count > 0) { _list.Focus(); Select(0); e.Handled = true; } };
        _filterDelay.Tick += (_, _) => { _filterDelay.Stop(); Rebuild(); };
        _previewDelay.Tick += async (_, _) => { _previewDelay.Stop(); await PreviewAsync(); };
        _add.Click += (_, _) => AddSelected();
        // Sized once the layout is final; the preview keeps its width when the window is resized.
        Shown += (_, _) =>
        {
            split.SplitterDistance = Math.Max(300, split.Width - Dpi(340));
            SetWidths(_list, 250, 110, 160);
            SetWidths(_filters, 70, 90, 80, 60);
        };
        Load += async (_, _) =>
        {
            Theme.CenterOn(this, Owner?.Bounds ?? Screen.FromControl(this).WorkingArea);
            await LoadIndexAsync();
        };
        FormClosed += (_, _) => { _cts.Cancel(); _previewCts?.Cancel(); _filterDelay.Dispose(); _previewDelay.Dispose(); };
        ShowPreview(null, null);
        ResumeLayout(false);
        PerformLayout();
    }

    public EqPreset? Result { get; private set; }

    private AutoEqEntry? Selected => _list.SelectedIndices.Count > 0 && _list.SelectedIndices[0] < _view.Count ? _view[_list.SelectedIndices[0]] : null;

    private int Dpi(int pixelsAt100Percent) => (int)(pixelsAt100Percent * DeviceDpi / 96f);

    /// <summary>Sets column widths given for 100% scaling; ListView columns are not auto-scaled with the form.</summary>
    private void SetWidths(ListView list, params int[] widths)
    {
        for (int i = 0; i < widths.Length; i++)
            list.Columns[i].Width = Dpi(widths[i]);
    }

    private Control FilterRow()
    {
        var row = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Margin = Padding.Empty };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.Controls.Add(new Label { Text = "Filter", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 8, 4) });
        row.Controls.Add(_filter);
        return row;
    }

    private Control PreviewPanel()
    {
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Margin = Padding.Empty };
        panel.Controls.Add(_previewTitle);
        panel.Controls.Add(_previewSummary);
        panel.Controls.Add(_curve);
        panel.Controls.Add(_filters);
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
        return panel;
    }

    private async Task LoadIndexAsync()
    {
        _status.Text = "Loading the AutoEq database…";
        try
        {
            _index = await _client.GetIndexAsync(_cts.Token);
            if (IsDisposed) return;
            _filter.Enabled = true;
            Rebuild();
            _filter.Focus();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or FormatException)
        {
            if (IsDisposed) return;
            Log.Error("autoeq_index_failed", ex);
            _status.ForeColor = Theme.Bad;
            _status.Text = $"Could not load the AutoEq database: {ex.Message}";
        }
    }

    /// <summary>Applies the filter text and the sort order, keeping the selected entry selected when it is still listed.</summary>
    private void Rebuild()
    {
        var keep = Selected;
        var rows = AutoEqClient.Filter(_index, _filter.Text);
        Func<AutoEqEntry, string> key = _sortColumn switch { 1 => e => e.Source, 2 => e => e.Rig ?? "", _ => e => e.Name };
        var sorted = _sortAscending ? rows.OrderBy(key, StringComparer.OrdinalIgnoreCase) : rows.OrderByDescending(key, StringComparer.OrdinalIgnoreCase);
        _view = sorted.ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.Source, StringComparer.OrdinalIgnoreCase).ToList();

        _list.SelectedIndices.Clear();
        _list.VirtualListSize = _view.Count;
        _list.Invalidate();
        for (int i = 0; i < ColumnTitles.Length; i++)
            _list.Columns[i].Text = ColumnTitles[i] + (i == _sortColumn ? (_sortAscending ? "  ▲" : "  ▼") : "");

        _status.ForeColor = SystemColors.GrayText;
        _status.Text = _view.Count == _index.Count
            ? $"{_index.Count:N0} measurements. Click a column to sort."
            : $"{_view.Count:N0} of {_index.Count:N0} measurements";

        var index = keep is null ? -1 : _view.IndexOf(keep);
        if (index >= 0) Select(index);
        else SelectionChanged();
    }

    private void SortBy(int column)
    {
        _sortAscending = column != _sortColumn || !_sortAscending;
        _sortColumn = column;
        Rebuild();
    }

    private void Select(int index)
    {
        _list.SelectedIndices.Clear();
        _list.SelectedIndices.Add(index);
        _list.FocusedItem = _list.Items[index];
        _list.EnsureVisible(index);
    }

    private static ListViewItem Row(AutoEqEntry entry) => new(new[] { entry.Name, entry.Source, entry.Rig ?? "" });

    private void SelectionChanged()
    {
        _add.Enabled = Selected is not null;
        _previewCts?.Cancel();
        _previewDelay.Stop();
        if (Selected is null)
        {
            ShowPreview(null, null);
            return;
        }
        ShowPreview(Selected, null);
        _previewSummary.Text = "Loading…";
        _previewDelay.Start(); // Wait until arrow-key scrolling settles before downloading.
    }

    private async Task PreviewAsync()
    {
        if (Selected is not { } entry) return;
        _previewCts?.Dispose();
        var cts = _previewCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        try
        {
            var preset = await _client.DownloadPresetAsync(entry, cts.Token);
            if (IsDisposed || Selected != entry) return;
            ShowPreview(entry, preset);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // A newer selection or closing the window replaced this preview.
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or FormatException or InvalidOperationException)
        {
            if (IsDisposed || Selected != entry) return;
            Log.Warn("autoeq_preview_failed", ("entry", entry.PresetName), ("error", ex.Message));
            ShowPreview(entry, null);
            _previewSummary.ForeColor = Theme.Bad;
            _previewSummary.Text = $"No preset available: {ex.Message}";
        }
    }

    private void ShowPreview(AutoEqEntry? entry, EqPreset? preset)
    {
        _previewTitle.Text = entry?.Name ?? "Preview";
        _previewSummary.ForeColor = SystemColors.GrayText;
        _previewSummary.Text = entry is null ? "" : preset is null ? "" :
            $"{entry.Source}{(entry.Rig is null ? "" : $" on {entry.Rig}")} · {Theme.Summary(preset)}";
        _curve.EmptyText = entry is null ? "Select a headphone to preview its EQ" : "";
        _curve.Preset = preset;

        _filters.BeginUpdate();
        _filters.Items.Clear();
        foreach (var f in preset?.Filters ?? Array.Empty<EqFilter>())
            _filters.Items.Add(new ListViewItem(new[]
            {
                f.Type.ToString(), Theme.Hz(f.Frequency), f.Gain is { } g ? Theme.Db(g) : "", f.Q?.ToString("0.00", CultureInfo.InvariantCulture) ?? "",
            }) { ForeColor = f.Enabled ? SystemColors.WindowText : SystemColors.GrayText });
        _filters.EndUpdate();
    }

    private async void AddSelected()
    {
        if (Selected is not { } entry) return;
        _add.Enabled = _filter.Enabled = _list.Enabled = false;
        _status.ForeColor = SystemColors.GrayText;
        _status.Text = $"Downloading {entry.PresetName}…";
        try
        {
            Result = await _client.DownloadPresetAsync(entry, _cts.Token);
            if (IsDisposed) return;
            DialogResult = DialogResult.OK;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or FormatException or InvalidOperationException)
        {
            if (IsDisposed) return;
            Log.Error("autoeq_download_failed", ex, ("entry", entry.PresetName));
            _status.ForeColor = Theme.Bad;
            _status.Text = $"Could not add this one: {ex.Message}";
            _add.Enabled = _filter.Enabled = _list.Enabled = true;
        }
    }
}

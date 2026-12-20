using System.Drawing.Drawing2D;
using ApoSwitcher.Presets;

namespace ApoSwitcher.UI;

/// <summary>
/// The curve with a dot per band. Drag a dot to change its frequency and gain (Shift keeps the frequency), scroll
/// to change its width, double-click to add one. The arrow keys, Page Up/Down, +/- and Delete do the same.
/// </summary>
internal sealed class EqEditView : EqCurveView
{
    private readonly PresetDraft _draft;
    private bool _pressed;
    private bool _dragging;
    private Point _pressedAt;
    private SizeF _grab; // From the pointer to the center of the grabbed dot.

    public EqEditView(PresetDraft draft)
    {
        _draft = draft;
        SetStyle(ControlStyles.Selectable, true);
        TabStop = true;
        AccessibleName = "EQ curve";
        Preset = draft.Current;
        draft.Changed += (_, _) => Preset = _draft.Current;
    }

    private float Radius => 6 * DeviceDpi / 96f;

    // The scale only changes between drags; otherwise the curve would jump under the pointer.
    protected override double RangeFor(double peak) => _dragging ? Range : Math.Clamp(Math.Ceiling((peak + 2) / 6) * 6, 12, 36);

    private PointF DotAt(int index)
    {
        var hz = Math.Clamp(_draft.Current.Filters[index].Frequency, MinHz, MaxHz);
        return new PointF(X(hz), Math.Clamp(Y(EqResponse.GainDb(_draft.Current, hz)), Plot.Top, Plot.Bottom));
    }

    /// <summary>The dot under the pointer, or -1. The selected one wins when dots overlap.</summary>
    private int HitTest(Point point)
    {
        var reach = Radius * 1.8f;
        return Enumerable.Range(0, _draft.Current.Filters.Count)
            .Select(i => (Index: i, Distance: Distance(DotAt(i), point)))
            .Where(d => d.Distance <= reach)
            .OrderBy(d => d.Index == _draft.Selected ? 0 : 1).ThenBy(d => d.Distance)
            .Select(d => d.Index).DefaultIfEmpty(-1).First();
    }

    private static float Distance(PointF a, PointF b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        var index = HitTest(e.Location);
        if (e.Button != MouseButtons.Left || index < 0) return;
        _draft.Select(index);
        var dot = DotAt(index);
        _grab = new SizeF(dot.X - e.X, dot.Y - e.Y);
        _pressedAt = e.Location;
        _pressed = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var dot = _pressed ? _draft.Selected : HitTest(e.Location);
        Cursor = dot < 0 ? Cursors.Default : _draft.Current.Filters[dot].Gain is null ? Cursors.SizeWE : Cursors.SizeAll;
        if (!_pressed) return;
        if (!_dragging)
        {
            if (Distance(e.Location, _pressedAt) < 3) return;
            _draft.Checkpoint();
            _dragging = true;
        }
        var x = Math.Clamp(e.X + _grab.Width, Plot.Left, Plot.Right);
        var y = Math.Clamp(e.Y + _grab.Height, Plot.Top, Plot.Bottom);
        var hz = (ModifierKeys & Keys.Shift) != 0 ? _draft.SelectedBand.Frequency : FrequencyAtX(x);
        _draft.MoveTo(hz, DbAtY(y));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        EndDrag();
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture) EndDrag();
    }

    private void EndDrag()
    {
        _pressed = false;
        if (!_dragging) return;
        _dragging = false;
        Preset = _draft.Current; // Refits the scale.
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button != MouseButtons.Left || !Plot.Contains(e.Location) || HitTest(e.Location) >= 0 || !_draft.CanAdd) return;
        _draft.Checkpoint();
        _draft.Add(FrequencyAtX(e.X), DbAtY(e.Y));
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_dragging || _draft.SelectedBand.Q is null) return;
        _draft.Checkpoint();
        _draft.ScaleQ(-e.Delta / 120.0); // Scrolling up makes the band wider.
    }

    protected override bool IsInputKey(Keys keyData) =>
        (keyData & Keys.KeyCode) is Keys.Up or Keys.Down or Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.PageUp or Keys.PageDown)
            _draft.Select(_draft.Selected + (e.KeyCode == Keys.PageDown ? 1 : -1));

        var band = _draft.SelectedBand;
        Action? edit = e.KeyCode switch
        {
            Keys.Up or Keys.Down when band.Gain is { } gain =>
                () => _draft.SetBand(band with { Gain = Math.Round(Math.Clamp(gain + (e.KeyCode == Keys.Up ? 0.5 : -0.5), -30, 30), 1) }),
            Keys.Left or Keys.Right =>
                () => _draft.SetBand(band with { Frequency = Step(band.Frequency, up: e.KeyCode == Keys.Right) }),
            Keys.Add or Keys.Oemplus when band.Q is not null => () => _draft.ScaleQ(-1),
            Keys.Subtract or Keys.OemMinus when band.Q is not null => () => _draft.ScaleQ(1),
            Keys.Delete when _draft.CanRemove => _draft.RemoveSelected,
            _ => null,
        };
        if (edit is null) return;
        _draft.Checkpoint();
        edit();
        e.Handled = true;
    }

    /// <summary>About 3% up or down, but at least 1 Hz.</summary>
    private static double Step(double hz, bool up)
    {
        var step = Math.Max(1, Math.Round(hz * 0.03));
        return Math.Clamp(Math.Round(hz) + (up ? step : -step), MinHz, MaxHz);
    }

    protected override void DrawBehindCurve(Graphics g)
    {
        if (!_draft.IsChanged) return;
        using var pen = new Pen(Theme.Blend(BackColor, ForeColor, 0.35), DeviceDpi / 96f) { DashStyle = DashStyle.Dash };
        g.DrawLines(pen, CurveOf(_draft.Original));
    }

    protected override void DrawOnCurve(Graphics g)
    {
        // The selected dot is drawn last, so it is never covered.
        foreach (var i in Enumerable.Range(0, _draft.Current.Filters.Count).OrderBy(i => i == _draft.Selected ? 1 : 0))
        {
            var selected = i == _draft.Selected;
            var color = _draft.Current.Filters[i].Enabled ? Theme.Accent : SystemColors.GrayText;
            var radius = selected ? Radius * 1.25f : Radius;
            var dot = DotAt(i);
            var circle = new RectangleF(dot.X - radius, dot.Y - radius, radius * 2, radius * 2);
            using var fill = new SolidBrush(selected ? color : BackColor);
            using var ring = new Pen(selected ? ForeColor : color, 2 * DeviceDpi / 96f);
            g.FillEllipse(fill, circle);
            g.DrawEllipse(ring, circle);
        }
    }
}

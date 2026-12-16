using System.Drawing.Drawing2D;

namespace ApoSwitcher.UI;

/// <summary>
/// An on/off switch. It is a CheckBox underneath, so Checked, CheckedChanged, keyboard (Space) and
/// screen-reader support all keep working; only the drawing differs.
/// </summary>
internal sealed class ToggleSwitch : CheckBox
{
    public ToggleSwitch()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        // AutoSize makes layout use GetPreferredSize, which already accounts for DPI, so form auto-scaling
        // does not scale the switch a second time.
        AutoSize = true;
        Cursor = Cursors.Hand;
    }

    public string OnText { get; init; } = "On";
    public string OffText { get; init; } = "Off";

    private float Dpi => DeviceDpi / 96f;
    private string CurrentText => Checked ? OnText : OffText;

    public override Size GetPreferredSize(Size proposedSize)
    {
        var textWidth = Math.Max(TextRenderer.MeasureText(OnText, Font).Width, TextRenderer.MeasureText(OffText, Font).Width);
        return new Size((int)(44 * Dpi) + (int)(8 * Dpi) + textWidth, (int)(26 * Dpi));
    }

    protected override void OnCheckedChanged(EventArgs e)
    {
        base.OnCheckedChanged(e);
        Invalidate();
    }


    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? SystemColors.Control);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var trackHeight = 20 * Dpi;
        var track = new RectangleF(1, (Height - trackHeight) / 2, 42 * Dpi, trackHeight);
        using (var path = Pill(track))
        {
            if (Checked)
            {
                using var fill = new SolidBrush(Enabled ? Theme.Accent : SystemColors.GrayText);
                g.FillPath(fill, path);
            }
            else
            {
                using var border = new Pen(Enabled ? Theme.Muted : SystemColors.GrayText, 1.5f * Dpi);
                g.DrawPath(border, path);
            }
        }

        var knobSize = trackHeight - 8 * Dpi;
        var knobX = Checked ? track.Right - 4 * Dpi - knobSize : track.Left + 4 * Dpi;
        using (var knob = new SolidBrush(Checked ? Color.White : Theme.Muted))
            g.FillEllipse(knob, knobX, track.Top + 4 * Dpi, knobSize, knobSize);

        var textBounds = new Rectangle((int)(track.Right + 8 * Dpi), 0, Width - (int)(track.Right + 8 * Dpi), Height);
        TextRenderer.DrawText(g, CurrentText, Font, textBounds, Enabled ? ForeColor : SystemColors.GrayText,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left);

        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(g, new Rectangle(0, 0, Width, Height));
    }

    private static GraphicsPath Pill(RectangleF r)
    {
        var path = new GraphicsPath();
        path.AddArc(r.Left, r.Top, r.Height, r.Height, 90, 180);
        path.AddArc(r.Right - r.Height, r.Top, r.Height, r.Height, 270, 180);
        path.CloseFigure();
        return path;
    }
}

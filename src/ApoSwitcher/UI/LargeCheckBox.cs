using System.Drawing.Drawing2D;

namespace ApoSwitcher.UI;

/// <summary>A check box one size up. Windows draws the box at a fixed size whatever the font, so this draws its own.</summary>
internal sealed class LargeCheckBox : CheckBox
{
    private bool _hover;

    public LargeCheckBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        Font = Theme.LargerFont(FontStyle.Regular);
        AutoSize = true;
    }

    private int BoxSize => LogicalToDeviceUnits(16);
    private int TextLeft => BoxSize + LogicalToDeviceUnits(6);

    public override Size GetPreferredSize(Size proposedSize)
    {
        var text = TextRenderer.MeasureText(Text, Font);
        return new Size(TextLeft + text.Width, Math.Max(BoxSize, text.Height) + LogicalToDeviceUnits(4));
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var graphics = e.Graphics;
        var background = Parent?.BackColor ?? BackColor;
        graphics.Clear(background);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;

        var box = new Rectangle(0, (Height - BoxSize) / 2, BoxSize - 1, BoxSize - 1);
        var corner = new Size(BoxSize / 3, BoxSize / 3);
        var strength = !Enabled ? 0.3 : _hover ? 0.9 : 0.6;
        if (Checked)
        {
            using var fill = new SolidBrush(Enabled ? Theme.Accent : Theme.Blend(background, ForeColor, strength));
            graphics.FillRoundedRectangle(fill, box, corner);
            using var tick = new Pen(background, BoxSize / 9f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            graphics.DrawLines(tick, [At(0.25f, 0.52f), At(0.43f, 0.70f), At(0.76f, 0.32f)]);
        }
        else
        {
            using var border = new Pen(Theme.Blend(background, ForeColor, strength), DeviceDpi / 96f);
            graphics.DrawRoundedRectangle(border, box, corner);
        }

        var text = new Rectangle(TextLeft, 0, Width - TextLeft, Height);
        TextRenderer.DrawText(graphics, Text, Font, text, Enabled ? ForeColor : SystemColors.GrayText, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(graphics, text);

        PointF At(float x, float y) => new(box.Left + box.Width * x, box.Top + box.Height * y);
    }
}

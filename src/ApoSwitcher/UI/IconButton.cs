using System.Drawing.Drawing2D;

namespace ApoSwitcher.UI;

/// <summary>A button that is only an icon: no border or face, just a soft highlight under the pointer.</summary>
internal class IconButton : Button
{
    private bool _hover;
    private bool _badge;

    public IconButton()
    {
        // Dark mode otherwise has Windows draw the button, with a border and without calling OnPaint.
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        Size = new Size(30, 28);
        Margin = new Padding(0, 2, 0, 2);
        Cursor = Cursors.Hand;
    }

    /// <summary>Shows a small accent dot, for example when an update is available.</summary>
    public bool Badge
    {
        get => _badge;
        set { _badge = value; Invalidate(); }
    }

    protected Color Background => Parent?.BackColor ?? BackColor;

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Background);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        if (_hover)
        {
            using var fill = new SolidBrush(Theme.Blend(Background, ForeColor, 0.1));
            e.Graphics.FillRoundedRectangle(fill, new Rectangle(0, 0, Width - 1, Height - 1), new Size(Height / 4, Height / 4));
        }
        DrawIcon(e.Graphics);
        if (_badge)
        {
            var d = Height / 4f;
            using var dot = new SolidBrush(Theme.Accent);
            e.Graphics.FillEllipse(dot, Width - d - Height / 8f, Height / 8f, d, d);
        }
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -1, -1));
    }

    protected virtual void DrawIcon(Graphics graphics) =>
        TextRenderer.DrawText(graphics, Text, Font, ClientRectangle, Enabled ? ForeColor : SystemColors.GrayText,
            TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
}

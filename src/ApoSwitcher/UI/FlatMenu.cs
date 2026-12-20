using System.Runtime.InteropServices;

namespace ApoSwitcher.UI;

/// <summary>A flat context menu with roomy rows, light or dark. Corners are square, or barely rounded on Windows 11.</summary>
internal sealed class FlatMenu : ContextMenuStrip
{
    private readonly bool _softCorners;

    public FlatMenu(bool softCorners = false)
    {
        _softCorners = softCorners;
        Font = Theme.UiFont;
        Padding = new Padding(0, 5, 0, 5);
        Renderer = new FlatRenderer(softCorners);
    }

    protected override void OnItemAdded(ToolStripItemEventArgs e)
    {
        base.OnItemAdded(e);
        if (e.Item is ToolStripMenuItem item) Style(item);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SetCorners(this);
    }

    private void Style(ToolStripMenuItem item)
    {
        item.Padding = new Padding(0, 4, 0, 4);
        if (!item.HasDropDownItems) return;
        foreach (var child in item.DropDownItems.OfType<ToolStripMenuItem>()) Style(child);
        item.DropDown.HandleCreated += (_, _) => SetCorners(item.DropDown);
    }

    /// <summary>Windows 11 draws the corners, with its own border when they are rounded; Windows 10 ignores the request.</summary>
    private void SetCorners(Control menu)
    {
        const int cornerPreference = 33, square = 1, roundSmall = 3;
        var value = _softCorners ? roundSmall : square;
        _ = DwmSetWindowAttribute(menu.Handle, cornerPreference, ref value, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private sealed class FlatRenderer(bool softCorners) : ToolStripRenderer
    {
        private const string CheckGlyph = "\uE73E", ChevronGlyph = "\uE76C"; // Segoe MDL2 Assets
        private static readonly bool IsWindows11 = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) => e.Graphics.Clear(Theme.MenuBackground);

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            if (softCorners && IsWindows11) return;
            using var pen = new Pen(Theme.Blend(Theme.MenuBackground, SystemColors.ControlText, 0.25));
            e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Enabled || !(e.Item.Selected || e.Item.Pressed)) return;
            var unit = e.ToolStrip?.DeviceDpi / 96 ?? 1;
            using var fill = new SolidBrush(Theme.Blend(Theme.MenuBackground, SystemColors.ControlText, 0.09));
            e.Graphics.FillRectangle(fill, new Rectangle(3 * unit, 0, e.Item.Width - 6 * unit, e.Item.Height));
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = !e.Item.Enabled ? SystemColors.GrayText : SystemColors.ControlText;
            e.TextRectangle = e.TextRectangle with { Y = 0, Height = e.Item.Height };
            e.TextFormat |= TextFormatFlags.VerticalCenter;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) =>
            DrawGlyph(e.Graphics, CheckGlyph, e.ImageRectangle with { X = e.ImageRectangle.X + e.ImageRectangle.Width / 4, Y = 0, Height = e.Item.Height }, e.Item.Enabled ? Theme.Accent : SystemColors.GrayText, 9f);

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) =>
            DrawGlyph(e.Graphics, ChevronGlyph, e.ArrowRectangle with { Y = 0, Height = e.Item?.Height ?? e.ArrowRectangle.Height }, SystemColors.ControlText, 7f);

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using var pen = new Pen(Theme.Blend(Theme.MenuBackground, SystemColors.ControlText, 0.15));
            e.Graphics.DrawLine(pen, 0, e.Item.Height / 2, e.Item.Width, e.Item.Height / 2);
        }

        private static void DrawGlyph(Graphics graphics, string glyph, Rectangle area, Color color, float size)
        {
            using var font = new Font(Theme.IconFontName, size);
            TextRenderer.DrawText(graphics, glyph, font, area, color,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoClipping);
        }
    }
}

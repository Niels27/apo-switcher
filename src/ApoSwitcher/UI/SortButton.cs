using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace ApoSwitcher.UI;

/// <summary>
/// A flat sort icon: A over Z, or a calendar, next to an arrow. It is highlighted while the list is in that order
/// and shows the direction.
/// </summary>
internal sealed class SortButton : IconButton
{
    private const string CalendarGlyph = "\uE787"; // Segoe MDL2 Assets
    private readonly bool _byDate;
    private bool? _reversed;

    public SortButton(bool byDate)
    {
        _byDate = byDate;
        Size = new Size(29, 22);
        Margin = new Padding(6, 5, 0, 5);
    }

    /// <summary>The list's current direction in this order, or null when it is not sorted this way.</summary>
    public bool? Reversed
    {
        get => _reversed;
        set { _reversed = value; Invalidate(); }
    }

    protected override void DrawIcon(Graphics graphics)
    {
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        // Drawn on a 36 x 28 grid.
        var state = graphics.Save();
        graphics.ScaleTransform(Width / 36f, Height / 28f);
        var color = _reversed is null ? Theme.Blend(Background, ForeColor, 0.7) : Theme.Accent;
        using var brush = new SolidBrush(color);
        using var centered = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        if (_byDate)
        {
            using var icons = new Font("Segoe MDL2 Assets", 15f, GraphicsUnit.Pixel);
            graphics.DrawString(CalendarGlyph, icons, brush, new RectangleF(4, 0, 18, 28), centered);
        }
        else
        {
            using var letters = new Font("Segoe UI", 11f, FontStyle.Bold, GraphicsUnit.Pixel);
            var reversed = _reversed == true;
            graphics.DrawString(reversed ? "Z" : "A", letters, brush, new RectangleF(5, 2, 14, 13), centered);
            graphics.DrawString(reversed ? "A" : "Z", letters, brush, new RectangleF(5, 13, 14, 13), centered);
        }

        // For letters the order itself flips, so only the date arrow turns: down is newest first.
        var (tip, tail) = _byDate && _reversed == true ? (6f, 22f) : (22f, 6f);
        var back = tip > tail ? -4f : 4f;
        using var pen = new Pen(color, 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        graphics.DrawLine(pen, 27, tail, 27, tip);
        graphics.DrawLines(pen, [new PointF(23, tip + back), new PointF(27, tip), new PointF(31, tip + back)]);
        graphics.Restore(state);
    }
}

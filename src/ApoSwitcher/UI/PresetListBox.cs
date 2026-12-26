using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace ApoSwitcher.UI;

/// <summary>
/// The preset list. Each row has a star on the left (click to star or unstar) and, on the selected or hovered
/// row, a keyboard icon (click to set a shortcut; it stays visible when one is set) and a trash bin (click to delete). Rows can be dragged to another place within their group:
/// starred presets stay above the others.
/// </summary>
/// <remarks>
/// The native list changes its selection while the mouse moves with the button down, which would switch
/// presets during a drag. Left-button messages are therefore handled here: a click selects on release.
/// It also cannot draw across rows, so this class paints the whole list while a preset is being dragged.
/// </remarks>
internal sealed class PresetListBox : ListBox
{
    private const string StarOutline = "\uE734", StarFilled = "\uE735", Trash = "\uE74D", Keyboard = "\uE765"; // Segoe MDL2 Assets
    private const int WmLButtonDown = 0x0201, WmLButtonUp = 0x0202, WmLButtonDblClk = 0x0203, WmPaint = 0x000F, WmEraseBkgnd = 0x0014;

    private readonly Font _iconFont = new("Segoe MDL2 Assets", 10f);
    private readonly Font _keyboardFont = new("Segoe MDL2 Assets", 12f); // Its glyph is drawn small.
    private readonly ToolTip _nameTip = new();
    private int _hover = -1;
    private Zone _hoverZone;
    private int _pressed = -1;
    private Point _pressedAt;
    private int _slot = -1; // The row the dragged preset would land on; -1 when nothing is dragged.
    private int _tileTop;

    public PresetListBox()
    {
        DrawMode = DrawMode.OwnerDrawFixed;
        IntegralHeight = false;
        BorderStyle = BorderStyle.None; // Framed by its parent; the native border is white in dark mode.
    }

    /// <summary>Decides whether a preset is drawn with a filled star.</summary>
    public Func<string, bool> IsFavorite { get; set; } = _ => false;

    /// <summary>The preset's shortcut as text, or null when it has none.</summary>
    public Func<string, string?> ShortcutText { get; set; } = _ => null;

    public event EventHandler<string>? FavoriteClicked;

    /// <summary>Raised when the keyboard icon of a preset is clicked, or Ctrl+K is pressed on the selected one.</summary>
    public event EventHandler<string>? ShortcutClicked;

    /// <summary>Raised when the trash bin of a preset is clicked, or Delete is pressed on the selected one.</summary>
    public event EventHandler<string>? DeleteClicked;

    /// <summary>Raised when a preset is dropped on another row: its name and that row.</summary>
    public event EventHandler<(string Name, int Index)>? Moved;

    private enum Zone { None, Star, Name, Shortcut, Delete }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        FitRows();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        FitRows();
    }

    private void FitRows() => ItemHeight = Font.Height + (int)(10 * DeviceDpi / 96f);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _iconFont.Dispose();
            _keyboardFont.Dispose();
            _nameTip.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= Items.Count) return;
        var selected = (e.State & DrawItemState.Selected) != 0;
        var hovered = e.Index == _hover;
        var background = selected ? SystemColors.Highlight : hovered ? Theme.Blend(BackColor, ForeColor, 0.05) : BackColor;
        var textColor = selected ? Theme.SelectedText : ForeColor;
        using (var brush = new SolidBrush(background))
            e.Graphics.FillRectangle(brush, e.Bounds);
        if (hovered && _hoverZone is Zone.Star or Zone.Shortcut or Zone.Delete)
        {
            var area = _hoverZone switch { Zone.Star => StarArea(e.Bounds), Zone.Shortcut => ShortcutArea(e.Bounds), _ => TrashArea(e.Bounds) };
            DrawIconHover(e.Graphics, area, Theme.Blend(background, textColor, 0.18));
        }
        DrawRow(e.Graphics, e.Index, e.Bounds, textColor, showActions: selected || hovered);
    }

    /// <summary>The rounded patch behind a clickable icon under the pointer.</summary>
    private void DrawIconHover(Graphics graphics, Rectangle area, Color color)
    {
        var smoothing = graphics.SmoothingMode;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(color);
        area.Inflate(-ItemHeight / 10, -ItemHeight / 10);
        graphics.FillRoundedRectangle(brush, area, new Size(ItemHeight / 4, ItemHeight / 4));
        graphics.SmoothingMode = smoothing;
    }

    private void DrawRow(Graphics graphics, int index, Rectangle row, Color textColor, bool showActions)
    {
        const TextFormatFlags centered = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding;
        var name = (string)Items[index];
        var favorite = IsFavorite(name);
        var starColor = favorite ? Theme.StarColor : index == SelectedIndex ? textColor : SystemColors.GrayText;
        TextRenderer.DrawText(graphics, favorite ? StarFilled : StarOutline, _iconFont, StarArea(row), starColor, centered);
        var assigned = ShortcutText(name) is not null;
        if (showActions || assigned)
            TextRenderer.DrawText(graphics, Keyboard, _keyboardFont, ShortcutArea(row), assigned && index != SelectedIndex ? Theme.Accent : textColor, centered);
        if (showActions)
            TextRenderer.DrawText(graphics, Trash, _iconFont, TrashArea(row), textColor, centered);
        TextRenderer.DrawText(graphics, name, Font, NameArea(row), textColor,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    /// <summary>Paints the list with a gap where the dragged preset would land, and the preset itself as a raised tile under the pointer.</summary>
    private void PaintDrag()
    {
        using var window = Graphics.FromHwnd(Handle);
        using var buffer = BufferedGraphicsManager.Current.Allocate(window, ClientRectangle);
        var graphics = buffer.Graphics;
        graphics.Clear(BackColor);

        for (var i = 0; i < Items.Count; i++)
        {
            if (i == _pressed) continue;
            var position = i > _pressed ? i - 1 : i;
            if (position >= _slot) position++;
            DrawTile(graphics, i, RowAt(position), BackColor);
        }
        using (var gap = new SolidBrush(Theme.Blend(BackColor, ForeColor, 0.06)))
            graphics.FillRectangle(gap, RowAt(_slot));

        if (_pressed < Items.Count)
        {
            var unit = Math.Max(1, DeviceDpi / 96);
            var tile = new Rectangle(0, _tileTop, ClientSize.Width, ItemHeight);
            tile.Inflate(-3 * unit, 0);
            using (var shadow = new SolidBrush(Color.FromArgb(22, Color.Black)))
                for (var spread = 4; spread >= 1; spread--)
                    graphics.FillRectangle(shadow, Rectangle.Inflate(tile, spread * unit / 2, spread * unit) with { Y = tile.Y });
            DrawTile(graphics, _pressed, tile, Theme.Blend(BackColor, ForeColor, 0.03));
            using var border = new Pen(Theme.Blend(BackColor, ForeColor, 0.35));
            graphics.DrawRectangle(border, tile with { Width = tile.Width - 1, Height = tile.Height - 1 });
        }
        buffer.Render();
    }

    private Rectangle RowAt(int position) => new(0, (position - TopIndex) * ItemHeight, ClientSize.Width, ItemHeight);

    private void DrawTile(Graphics graphics, int index, Rectangle row, Color background)
    {
        if (!row.IntersectsWith(ClientRectangle)) return;
        var selected = index == SelectedIndex;
        using var brush = new SolidBrush(selected ? SystemColors.Highlight : background);
        graphics.FillRectangle(brush, row);
        DrawRow(graphics, index, row, selected ? Theme.SelectedText : ForeColor, showActions: selected);
    }

    private Rectangle StarArea(Rectangle row) => row with { Width = ItemHeight };

    private Rectangle TrashArea(Rectangle row) => Rectangle.FromLTRB(row.Right - ItemHeight, row.Top, row.Right, row.Bottom);

    private Rectangle ShortcutArea(Rectangle row) => TrashArea(row) with { X = row.Right - 2 * ItemHeight };

    private Rectangle NameArea(Rectangle row) => Rectangle.FromLTRB(row.Left + ItemHeight, row.Top, row.Right - 2 * ItemHeight, row.Bottom);

    private (int Index, Zone Zone) HitTest(Point point)
    {
        // IndexFromPoint reports the last row for points below it.
        var index = ClientRectangle.Contains(point) ? IndexFromPoint(point) : -1;
        if (index < 0 || index >= Items.Count) return (-1, Zone.None);
        var row = GetItemRectangle(index);
        if (!row.Contains(point)) return (-1, Zone.None);
        return (index, StarArea(row).Contains(point) ? Zone.Star
            : ShortcutArea(row).Contains(point) ? Zone.Shortcut
            : TrashArea(row).Contains(point) ? Zone.Delete
            : Zone.Name);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg is WmLButtonDown or WmLButtonDblClk or WmLButtonUp)
        {
            var position = m.LParam.ToInt64();
            var point = new Point((short)(position & 0xFFFF), (short)(position >> 16 & 0xFFFF));
            if (m.Msg == WmLButtonUp) Release(point);
            else Press(point);
            return;
        }
        if (_slot >= 0 && m.Msg == WmEraseBkgnd)
        {
            m.Result = 1;
            return;
        }
        if (_slot >= 0 && m.Msg == WmPaint)
        {
            PaintDrag();
            ValidateRect(Handle, IntPtr.Zero);
            return;
        }
        base.WndProc(ref m);
    }

    [DllImport("user32.dll")]
    private static extern bool ValidateRect(IntPtr hwnd, IntPtr rect);

    private void Press(Point point)
    {
        Focus();
        _pressed = HitTest(point).Index;
        _pressedAt = point;
        Capture = true;
    }

    private void Release(Point point)
    {
        var (pressed, slot) = (_pressed, _slot);
        Capture = false;
        EndDrag();
        if (pressed < 0 || pressed >= Items.Count) return;

        var name = (string)Items[pressed];
        if (slot >= 0)
        {
            if (slot != pressed) Moved?.Invoke(this, (name, slot));
            return;
        }

        var (index, zone) = HitTest(point);
        if (index != pressed || zone != HitTest(_pressedAt).Zone) return;
        switch (zone)
        {
            case Zone.Star: FavoriteClicked?.Invoke(this, name); break;
            case Zone.Shortcut: ShortcutClicked?.Invoke(this, name); break;
            case Zone.Delete: DeleteClicked?.Invoke(this, name); break;
            case Zone.Name: SelectedIndex = index; break;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var (index, zone) = HitTest(e.Location);
        SetHover(index, zone);

        if (_pressed < 0 || _pressed >= Items.Count || e.Button != MouseButtons.Left) return;
        if (_slot < 0 && Math.Abs(e.Y - _pressedAt.Y) < SystemInformation.DragSize.Height) return;

        if (e.Y < 0 && TopIndex > 0) TopIndex--;
        else if (e.Y > ClientSize.Height) TopIndex++;
        // The tile keeps the spot where it was grabbed under the pointer.
        _tileTop = Math.Clamp(e.Y - _pressedAt.Y % ItemHeight, 0, Math.Max(0, ClientSize.Height - ItemHeight));
        _slot = SlotAt(_tileTop);
        Invalidate();
    }

    /// <summary>The row nearest to the dragged tile, kept within its own (starred or unstarred) group.</summary>
    private int SlotAt(int tileTop)
    {
        var row = TopIndex + (int)Math.Round((double)tileTop / ItemHeight);
        var starred = Items.Cast<string>().Count(IsFavorite);
        return IsFavorite((string)Items[_pressed]) ? Math.Clamp(row, 0, starred - 1) : Math.Clamp(row, starred, Items.Count - 1);
    }

    private void EndDrag()
    {
        _pressed = -1;
        if (_slot < 0) return;
        _slot = -1;
        Invalidate();
    }

    // Also covers losing the mouse to another window in the middle of a drag.
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture) EndDrag();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        SetHover(-1, Zone.None);
    }

    private void SetHover(int index, Zone zone)
    {
        if (zone == _hoverZone && index == _hover) return;
        _hoverZone = zone;
        Cursor = zone is Zone.Star or Zone.Shortcut or Zone.Delete ? Cursors.Hand : Cursors.Default;
        InvalidateRow(_hover);
        _hover = index;
        InvalidateRow(index);
        _nameTip.SetToolTip(this, TipFor(index, zone));
    }

    private string? TipFor(int index, Zone zone)
    {
        if (index < 0) return null;
        var name = (string)Items[index];
        if (zone == Zone.Shortcut) return ShortcutText(name) is { } keys ? $"Shortcut: {keys}" : "Set a shortcut (Ctrl+K)";
        var cutOff = TextRenderer.MeasureText(name, Font).Width > NameArea(GetItemRectangle(index)).Width;
        return cutOff ? name : null;
    }

    private void InvalidateRow(int index)
    {
        if (index >= 0 && index < Items.Count) Invalidate(GetItemRectangle(index));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (SelectedItem is not string name) return;
        if (e.KeyCode == Keys.Delete) DeleteClicked?.Invoke(this, name);
        else if (e.KeyData == (Keys.Control | Keys.K))
        {
            e.SuppressKeyPress = true;
            ShortcutClicked?.Invoke(this, name);
        }
    }
}

using System.Runtime.InteropServices;

namespace ApoSwitcher.UI;

/// <summary>
/// The preset dropdown. Each row in the open list has a star on the left (click to star or unstar) and,
/// on the highlighted row, an ✕ on the right (click to delete). Clicking the name selects as usual.
/// </summary>
/// <remarks>
/// A ComboBox's open list is a separate native window that selects and closes on mouse-up. Its messages are
/// intercepted so clicks on the star and ✕ areas run those actions instead, keeping the native dropdown's
/// keyboard handling, scrolling and accessibility.
/// </remarks>
internal sealed class PresetComboBox : ComboBox
{
    private const string StarOutline = "\uE734", StarFilled = "\uE735", Cross = "\uE711"; // Segoe MDL2 Assets
    private static readonly Color StarColor = Color.FromArgb(232, 160, 0);

    private readonly Font _iconFont = new("Segoe MDL2 Assets", 10f);
    private ListHook? _listHook;

    public PresetComboBox()
    {
        DrawMode = DrawMode.OwnerDrawFixed;
        DropDownStyle = ComboBoxStyle.DropDownList;
    }

    /// <summary>Decides whether a preset is drawn with a filled star.</summary>
    public Func<string, bool> IsFavorite { get; set; } = _ => false;

    /// <summary>Raised when the star of a preset is clicked in the open list. The list stays open.</summary>
    public event EventHandler<string>? FavoriteClicked;

    /// <summary>Raised when the ✕ of a preset is clicked. The list is closed first.</summary>
    public event EventHandler<string>? DeleteClicked;

    /// <summary>Redraws the open list, e.g. after a star changed.</summary>
    public void RefreshList()
    {
        if (_listHook is { Handle: var h } && h != IntPtr.Zero) InvalidateRect(h, IntPtr.Zero, true);
        Invalidate();
    }

    private int IconColumn => ItemHeight;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        var info = new ComboBoxInfo { Size = Marshal.SizeOf<ComboBoxInfo>() };
        if (GetComboBoxInfo(Handle, ref info) && info.List != IntPtr.Zero)
        {
            _listHook = new ListHook(this);
            _listHook.AssignHandle(info.List);
        }
        else
        {
            Log.Warn("preset_list_hook_failed", ("error", Marshal.GetLastWin32Error()));
        }
    }

    // Rows get some breathing room; the font is usually inherited from the form after construction.
    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        ItemHeight = Font.Height + (int)(10 * DeviceDpi / 96f);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        _listHook?.ReleaseHandle();
        _listHook = null;
        base.OnHandleDestroyed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _iconFont.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        e.DrawBackground();
        if (e.Index < 0 || e.Index >= Items.Count || Items[e.Index] is not string name) return;

        var inEditBox = (e.State & DrawItemState.ComboBoxEdit) != 0;
        var selected = (e.State & DrawItemState.Selected) != 0;
        var favorite = IsFavorite(name);
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding;
        var textLeft = e.Bounds.Left + (int)(4 * DeviceDpi / 96f);

        // The list always reserves the star column so names line up; the closed box shows a star only when starred.
        if (!inEditBox || favorite)
        {
            var star = new Rectangle(e.Bounds.Left, e.Bounds.Top, IconColumn, e.Bounds.Height);
            var color = favorite ? StarColor : selected ? e.ForeColor : SystemColors.GrayText;
            TextRenderer.DrawText(e.Graphics, favorite ? StarFilled : StarOutline, _iconFont, star, color, flags);
            textLeft = star.Right;
        }

        var right = e.Bounds.Right;
        if (!inEditBox && selected)
        {
            var cross = new Rectangle(e.Bounds.Right - IconColumn, e.Bounds.Top, IconColumn, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, Cross, _iconFont, cross, e.ForeColor, flags);
            right = cross.Left;
        }

        var text = Rectangle.FromLTRB(textLeft, e.Bounds.Top, right, e.Bounds.Bottom);
        TextRenderer.DrawText(e.Graphics, name, e.Font ?? Font, text, e.ForeColor,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
    }

    private enum Zone { None, Star, Delete }

    /// <summary>Which action area of the open list a client point falls in, and the preset there.</summary>
    private (Zone Zone, string? Name) HitTest(IntPtr list, IntPtr lParam)
    {
        var x = (short)(lParam.ToInt64() & 0xFFFF);
        var hit = SendMessage(list, LbItemFromPoint, IntPtr.Zero, lParam).ToInt64();
        var index = (int)(hit & 0xFFFF);
        var outside = (hit >> 16 & 0xFFFF) != 0;
        if (outside || index >= Items.Count || Items[index] is not string name) return (Zone.None, null);

        GetClientRect(list, out var client);
        if (x < IconColumn) return (Zone.Star, name);
        if (x >= client.Right - IconColumn) return (Zone.Delete, name);
        return (Zone.None, null);
    }

    private const int WmLButtonDown = 0x0201, WmLButtonUp = 0x0202, WmLButtonDblClk = 0x0203, LbItemFromPoint = 0x01A9;

    /// <summary>Subclass of the dropdown's list window that turns clicks on the icon areas into actions.</summary>
    private sealed class ListHook(PresetComboBox owner) : NativeWindow
    {
        protected override void WndProc(ref Message m)
        {
            if (m.Msg is WmLButtonDown or WmLButtonUp or WmLButtonDblClk)
            {
                var (zone, name) = owner.HitTest(m.HWnd, m.LParam);
                if (zone != Zone.None && name is not null)
                {
                    // Swallow down and double-click so the list neither selects nor closes; act on release.
                    if (m.Msg == WmLButtonUp)
                        Act(zone, name);
                    return;
                }
            }
            base.WndProc(ref m);
        }

        private void Act(Zone zone, string name)
        {
            if (zone == Zone.Star)
            {
                owner.FavoriteClicked?.Invoke(owner, name);
                owner.RefreshList();
                return;
            }
            owner.DroppedDown = false;
            // Raised after the list has closed, so a confirmation dialog does not fight the dropdown for focus.
            owner.BeginInvoke(() => owner.DeleteClicked?.Invoke(owner, name));
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct ComboBoxInfo
    {
        public int Size;
        public NativeRect Item, Button;
        public int ButtonState;
        public IntPtr Combo, Edit, List;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetComboBoxInfo(IntPtr combo, ref ComboBoxInfo info);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hwnd, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern bool InvalidateRect(IntPtr hwnd, IntPtr rect, bool erase);
}

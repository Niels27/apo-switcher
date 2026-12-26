using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace ApoSwitcher.UI;

/// <summary>
/// A small popup below a preset that records a key combination. Set keeps it, Cancel, Escape or a click outside
/// leaves things as they were. After it closes, <see cref="Result"/> holds the new shortcut
/// (<see cref="Keys.None"/> to remove it), or null when nothing should change. Show it modeless, so that
/// clicks outside reach it.
/// </summary>
internal sealed class ShortcutForm : Form
{
    private const int ContentWidth = 228;

    private readonly Keys _current;
    private readonly Func<Keys, bool> _isAvailable;
    private readonly Func<Keys, string?> _usedBy;
    private readonly KeyField _field = new() { Dock = DockStyle.Fill, Height = 32, Margin = new Padding(0, 6, 0, 8), AccessibleName = "Shortcut" };
    private readonly Label _status = new() { AutoSize = true, MaximumSize = new Size(ContentWidth, 0), Visible = false, Margin = new Padding(0, 0, 0, 8) };
    private readonly PopupButton _clear = new() { Text = "Clear", Quiet = true, Anchor = AnchorStyles.Left };
    private readonly PopupButton _set = new() { Text = "Set", Primary = true };
    private Keys _pending; // What Set would save.

    /// <param name="preset">Name of the preset the shortcut is for.</param>
    /// <param name="current">Its shortcut now, or <see cref="Keys.None"/>.</param>
    /// <param name="isAvailable">Whether no other program has a combination.</param>
    /// <param name="usedBy">The other preset that has a combination, or null.</param>
    public ShortcutForm(string preset, Keys current, Func<Keys, bool> isAvailable, Func<Keys, string?> usedBy)
    {
        _current = _pending = current;
        _isAvailable = isAvailable;
        _usedBy = usedBy;
        SuspendLayout(); // Until all sizes are set, see MainForm.
        Font = Theme.UiFont;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Theme.CreateOnPointerScreen(this);
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12, 10, 12, 10);
        BackColor = Theme.MenuBackground;
        Text = "Shortcut";
        AccessibleName = $"Shortcut for {preset}";

        var cancel = new PopupButton { Text = "Cancel" };
        cancel.Click += (_, _) => Close();
        _clear.Click += (_, _) => { Choose(Keys.None); _field.Focus(); };
        _set.Click += (_, _) => Accept();

        var title = new Label { Text = preset, Dock = DockStyle.Fill, Height = 17, AutoEllipsis = true, UseMnemonic = false, ForeColor = SystemColors.GrayText, Margin = Padding.Empty };
        var buttons = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 3, Dock = DockStyle.Fill, Margin = Padding.Empty };
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        buttons.Controls.Add(_clear);
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(_set);

        var layout = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, Margin = Padding.Empty };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ContentWidth));
        layout.Controls.AddRange(new Control[] { title, _field, _status, buttons });
        Controls.Add(layout);
        layout.Location = new Point(Padding.Left, Padding.Top);
        ShowField(_pending);
        ActiveControl = _field; // Not a button, so Enter means Set.
        ResumeLayout(false);
        PerformLayout();
    }

    public Keys? Result { get; private set; }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // Tab moves between the buttons, and Enter or Space presses the focused one.
        if (keyData is Keys.Tab or (Keys.Shift | Keys.Tab) || (keyData is Keys.Enter or Keys.Space && ActiveControl is PopupButton))
            return base.ProcessCmdKey(ref msg, keyData);
        if (keyData == Keys.Escape) Close();
        else if (keyData == Keys.Enter) Accept();
        else if (keyData is Keys.Delete or Keys.Back) Choose(Keys.None);
        else Record(keyData);
        return true;
    }

    // Letting go of Ctrl or Alt without another key shows the pending shortcut again.
    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (Shortcut.IsModifier(e.KeyCode)) ShowField(_pending);
    }

    private void Record(Keys keys)
    {
        if (Shortcut.IsModifier(keys & Keys.KeyCode))
        {
            _field.Text = Shortcut.Format(keys);
            return;
        }
        if (!Shortcut.IsAllowed(keys)) Reject("Use Ctrl or Alt with a key, or an F key.", Theme.Warn);
        else if (keys != _current && !_isAvailable(keys)) Reject($"{Shortcut.Format(keys)} is used by Windows or another program.", Theme.Bad);
        else Choose(keys);
    }

    private void Choose(Keys keys)
    {
        _pending = keys;
        var other = keys == Keys.None ? null : _usedBy(keys);
        Say(other is null ? null : $"Used by \"{other}\". Set moves it here.", Theme.Warn);
        ShowField(keys);
    }

    private void Reject(string reason, Color color)
    {
        Say(reason, color);
        ShowField(_pending);
    }

    private void ShowField(Keys keys)
    {
        _field.Empty = keys == Keys.None;
        _field.Text = keys == Keys.None ? "Press a shortcut" : Shortcut.Format(keys);
        _clear.Enabled = _pending != Keys.None;
        _set.Enabled = _pending != _current;
    }

    private void Say(string? text, Color color)
    {
        _status.Visible = text is not null;
        _status.Text = text ?? "";
        _status.ForeColor = color;
    }

    private void Accept()
    {
        if (_pending != _current) Result = _pending;
        Close();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        // A click outside the popup. Closing has to wait until the activation change is over.
        if (IsHandleCreated && !Disposing) BeginInvoke(() => { if (!IsDisposed) Close(); });
    }

    /// <summary>Windows 11 rounds the corners and draws the border; Windows 10 gets a plain border.</summary>
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        const int cornerPreference = 33, round = 2;
        var value = round;
        _ = DwmSetWindowAttribute(Handle, cornerPreference, ref value, sizeof(int));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return;
        using var pen = new Pen(Theme.Muted);
        e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            const int dropShadow = 0x00020000;
            var parameters = base.CreateParams;
            parameters.ClassStyle |= dropShadow;
            return parameters;
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>The box showing the recorded keys, outlined in the accent color.</summary>
    private sealed class KeyField : Control
    {
        public KeyField()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        }

        /// <summary>Draws the text as a placeholder.</summary>
        public bool Empty { get; set; }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent?.BackColor ?? BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var area = new Rectangle(0, 0, Width - 1, Height - 1);
            var corner = new Size(Height / 4, Height / 4);
            using (var fill = new SolidBrush(SystemColors.Window))
                e.Graphics.FillRoundedRectangle(fill, area, corner);
            using (var pen = new Pen(Theme.Accent, DeviceDpi / 96f))
                e.Graphics.DrawRoundedRectangle(pen, area, corner);
            using var bold = new Font(Font, FontStyle.Bold);
            TextRenderer.DrawText(e.Graphics, Text, Empty ? Font : bold, ClientRectangle, Empty ? SystemColors.GrayText : SystemColors.WindowText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>A small rounded button: filled for the main action, or bare text for a minor one.</summary>
    private sealed class PopupButton : Button
    {
        private bool _hover;

        public PopupButton()
        {
            // Dark mode otherwise has Windows draw the button.
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            Size = new Size(60, 26);
            Margin = new Padding(6, 0, 0, 0);
        }

        public bool Primary { get; init; }

        /// <summary>No background until the pointer is over it, and left-aligned in its column.</summary>
        public bool Quiet
        {
            get => _quiet;
            init
            {
                _quiet = value;
                if (value) (Width, Margin) = (48, Padding.Empty);
            }
        }

        private readonly bool _quiet;

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var back = Parent?.BackColor ?? BackColor;
            e.Graphics.Clear(back);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var filled = Primary && Enabled;
            var fill = filled ? Theme.Blend(Theme.Accent, SystemColors.WindowText, _hover ? 0.15 : 0)
                : Theme.Blend(back, SystemColors.WindowText, _hover && Enabled ? 0.14 : Quiet ? 0 : 0.07);
            using (var brush = new SolidBrush(fill))
                e.Graphics.FillRoundedRectangle(brush, new Rectangle(0, 0, Width - 1, Height - 1), new Size(Height / 4, Height / 4));
            var text = !Enabled ? SystemColors.GrayText : !filled ? SystemColors.WindowText
                : Theme.Accent.GetBrightness() < 0.55 ? Color.White : Color.Black;
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -2, -2));
        }
    }
}

namespace ApoSwitcher.UI;

/// <summary>
/// A small box next to a preset that records the next key combination. It closes as soon as a usable one is
/// pressed; <see cref="Result"/> then holds it, or <see cref="Keys.None"/> to remove the shortcut.
/// </summary>
internal sealed class ShortcutForm : Form
{
    private const string Hint = "Ctrl or Alt plus a key, or an F key. It works in every program.";

    private readonly Keys _current;
    private readonly Func<Keys, bool> _isAvailable;
    private readonly Func<Keys, string?> _usedBy;
    private readonly Label _keys = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, BorderStyle = BorderStyle.FixedSingle, Height = 34, Margin = new Padding(0, 6, 0, 6) };
    private readonly Label _hint = new() { Text = Hint, AutoSize = true, MaximumSize = new Size(260, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(0, 0, 0, 8) };
    private Keys _confirm; // Pressed once while another preset has it; pressing it again moves it.

    /// <param name="preset">Name of the preset the shortcut is for.</param>
    /// <param name="current">Its shortcut now, or <see cref="Keys.None"/>.</param>
    /// <param name="isAvailable">Whether no other program has a combination.</param>
    /// <param name="usedBy">The other preset that has a combination, or null.</param>
    public ShortcutForm(string preset, Keys current, Func<Keys, bool> isAvailable, Func<Keys, string?> usedBy)
    {
        _current = current;
        _isAvailable = isAvailable;
        _usedBy = usedBy;
        SuspendLayout(); // Until all sizes are set, see MainForm.
        Font = Theme.UiFont;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Theme.CreateOnPointerScreen(this);
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(1);
        BackColor = Theme.Muted; // Shows as a one-pixel border.
        Text = "Shortcut";
        AccessibleName = $"Shortcut for {preset}";

        _keys.Text = current == Keys.None ? "Press keys…" : Shortcut.Format(current);
        _keys.Font = new Font(Font, FontStyle.Bold);

        var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Anchor = AnchorStyles.Right, Margin = Padding.Empty, WrapContents = false };
        if (current != Keys.None) buttons.Controls.Add(Theme.TextButton("Remove", (_, _) => Finish(Keys.None)));
        var cancel = Theme.TextButton("Cancel", (_, _) => Close());
        cancel.Margin = new Padding(6, 2, 0, 2);
        buttons.Controls.Add(cancel);

        var layout = new TableLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1,
            BackColor = SystemColors.Window, Padding = new Padding(12, 10, 12, 10), Margin = Padding.Empty,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 260));
        var title = new Label { Text = $"Shortcut for {preset}", AutoSize = false, Dock = DockStyle.Fill, Height = 18, AutoEllipsis = true, UseMnemonic = false, Margin = Padding.Empty };
        layout.Controls.AddRange(new Control[] { title, _keys, _hint, buttons });
        Controls.Add(layout);
        ResumeLayout(false);
        PerformLayout();
    }

    public Keys? Result { get; private set; }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // Tab moves to the buttons, and Enter or Space presses the focused one.
        if (keyData is Keys.Tab or (Keys.Shift | Keys.Tab) || (keyData is Keys.Enter or Keys.Space && ActiveControl is Button))
            return base.ProcessCmdKey(ref msg, keyData);
        if (keyData == Keys.Escape) Close();
        else if (keyData is Keys.Delete or Keys.Back && _current != Keys.None) Finish(Keys.None);
        else Record(keyData);
        return true;
    }

    private void Record(Keys keys)
    {
        _keys.Text = Shortcut.Format(keys);
        if (Shortcut.IsModifier(keys & Keys.KeyCode)) return;
        if (!Shortcut.IsAllowed(keys))
        {
            Say(Hint, Theme.Warn);
        }
        else if (keys != _current && !_isAvailable(keys))
        {
            Say("Windows or another program already uses this. Try another.", Theme.Bad);
        }
        else if (_usedBy(keys) is { } other && keys != _confirm)
        {
            _confirm = keys;
            Say($"Used by \"{other}\". Press it again to move it here.", Theme.Warn);
        }
        else
        {
            Finish(keys);
        }
    }

    private void Say(string text, Color color)
    {
        _hint.Text = text;
        _hint.ForeColor = color;
    }

    private void Finish(Keys keys)
    {
        Result = keys;
        Close();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (IsHandleCreated && !Disposing) BeginInvoke(Close); // Switching to another program cancels.
    }
}

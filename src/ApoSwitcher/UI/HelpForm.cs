namespace ApoSwitcher.UI;

/// <summary>Short "how it works" page, opened from the ? button.</summary>
internal sealed class HelpForm : Form
{
    private const string Body =
        "APO Switcher chooses which EQ preset Equalizer APO applies, and on which playback devices.\n\n" +
        "1.  Pick a preset. Add one with Import (Peace .peace or APO .txt files) or Find online, which " +
        "searches the AutoEq database (including oratory1990's measurements).\n\n" +
        "2.  Tick the devices the EQ should apply to. The status column tells you if Equalizer APO is active there:\n" +
        "     Ready: working.\n" +
        "     Not set up: click \"Set up devices in Equalizer APO\", tick the device, then restart Windows.\n" +
        "     Restart needed: Windows loads Equalizer APO on a device only after a restart.\n\n" +
        "Changes apply instantly. Closing the window keeps APO Switcher in the tray, where you can switch " +
        "presets; the settings menu can make it exit instead. While it runs, every minute it checks that the EQ still works and notifies you if a Windows update or " +
        "another program broke it.\n\n" +
        "In the preset list, click a star to keep a preset on top and in the tray menu, the trash bin to remove it, or drag presets " +
        "to reorder them. The keyboard icon gives a preset a shortcut that switches to it from any program, while APO Switcher runs. Two buttons above the list sort by date added or name. The arrow keys switch presets, which makes comparing two quick.\n\n" +
        "The pencil opens a preset for editing: drag the dots on its curve and you hear the result. Save it under " +
        "another name to keep the original.";

    /// <param name="openPresets">Opens the presets folder.</param>
    public HelpForm(Action openPresets)
    {
        SuspendLayout(); // Until all sizes are set, see MainForm.
        Text = "How APO Switcher works";
        Font = Theme.UiFont;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Theme.CreateOnPointerScreen(this);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        Padding = new Padding(18, 14, 18, 14);
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var body = new Label { Text = Body, AutoSize = true, MaximumSize = new Size(520, 0), Margin = new Padding(0, 0, 0, 12) };
        var presets = new LinkLabel { Text = "Open presets folder", AutoSize = true, LinkColor = Theme.Accent, ActiveLinkColor = Theme.Accent, Anchor = AnchorStyles.Left };
        presets.LinkClicked += (_, _) => openPresets();
        var version = new Label { Text = $"Version {Application.ProductVersion.Split('+')[0]}", AutoSize = true, ForeColor = SystemColors.GrayText, Anchor = AnchorStyles.Left };
        var ok = new Button { Text = "OK", AutoSize = true, DialogResult = DialogResult.OK, Anchor = AnchorStyles.Right };
        AcceptButton = CancelButton = ok;

        var footer = new TableLayoutPanel { AutoSize = true, ColumnCount = 3, Dock = DockStyle.Fill, Margin = Padding.Empty };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.Controls.Add(presets);
        footer.Controls.Add(version);
        footer.Controls.Add(ok);
        version.Margin = new Padding(16, 0, 0, 0);

        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
        layout.Controls.Add(body);
        layout.Controls.Add(footer);
        Controls.Add(layout);
        Load += (_, _) => Theme.CenterOn(this, Owner?.Bounds ?? Screen.FromControl(this).WorkingArea);
        ResumeLayout(false);
        PerformLayout();
    }
}

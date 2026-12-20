using System.Globalization;
using ApoSwitcher.Presets;

namespace ApoSwitcher.UI;

/// <summary>Colors, fonts, small widget factories and number formatting shared by the windows.</summary>
internal static class Theme
{
    // Each color has a darker variant for light backgrounds and a lighter one for dark mode, for contrast.
    public static Color Accent => Pick(Color.FromArgb(0, 95, 184), Color.FromArgb(96, 165, 250));
    public static Color Good => Pick(Color.FromArgb(0, 120, 60), Color.FromArgb(90, 200, 120));
    public static Color Warn => Pick(Color.FromArgb(176, 106, 0), Color.FromArgb(240, 180, 70));
    public static Color Bad => Pick(Color.FromArgb(190, 30, 30), Color.FromArgb(240, 110, 110));
    public static Color MenuBackground => Pick(Color.FromArgb(249, 249, 249), Color.FromArgb(44, 44, 44));
    public static Color StarColor => Color.FromArgb(232, 160, 0);
    public static Color Muted => Pick(Color.FromArgb(120, 120, 120), Color.FromArgb(150, 150, 150));

#pragma warning disable WFO5001 // Dark mode is marked experimental in WinForms.
    private static Color Pick(Color light, Color dark) => Application.IsDarkModeEnabled ? dark : light;

    /// <summary>Applies the theme setting to every window created afterwards.</summary>
    public static void Apply(ThemeMode mode) => Application.SetColorMode(mode switch
    {
        ThemeMode.Light => SystemColorMode.Classic,
        ThemeMode.Dark => SystemColorMode.Dark,
        _ => SystemColorMode.System,
    });
#pragma warning restore WFO5001

    /// <summary>Text color on the selection color. SystemColors.HighlightText is black on blue in dark mode.</summary>
    public static Color SelectedText => SystemColors.Highlight.GetBrightness() < 0.6 ? Color.White : Color.Black;

    /// <summary>Mixes <paramref name="amount"/> (0..1) of <paramref name="b"/> into <paramref name="a"/>.</summary>
    public static Color Blend(Color a, Color b, double amount) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * amount), (int)(a.G + (b.G - a.G) * amount), (int)(a.B + (b.B - a.B) * amount));

    // Segoe MDL2 Assets ships with Windows 10 and 11 and holds the standard Windows UI icons.
    public const string IconFontName = "Segoe MDL2 Assets";
    public const string RefreshGlyph = "\uE72C";
    public const string SettingsGlyph = "\uE713";
    public const string HelpGlyph = "\uE897";

    /// <summary>Marks starred presets in menus.</summary>
    public const string Star = "★";

    public static Font UiFont => SystemFonts.MessageBoxFont ?? Control.DefaultFont;

    /// <summary>
    /// Creates the form on the monitor under the pointer. A window created on one monitor and moved to one with
    /// different scaling is resized before WinForms scales it, and ends up too small. Call <see cref="CenterOn"/>
    /// in OnLoad to put it in its final place.
    /// </summary>
    public static void CreateOnPointerScreen(Form form)
    {
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(area.Left + 20, area.Top + 20);
    }

    /// <summary>Centers the form over <paramref name="target"/>, kept inside the working area of the form's monitor.</summary>
    public static void CenterOn(Form form, Rectangle target)
    {
        var area = Screen.FromControl(form).WorkingArea;
        var x = target.Left + (target.Width - form.Width) / 2;
        var y = target.Top + (target.Height - form.Height) / 2;
        form.Location = new Point(
            Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - form.Width)),
            Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - form.Height)));
    }

    public static Label Caption(string text) =>
        new() { Text = text, AutoSize = true, Font = new Font(UiFont, FontStyle.Bold), Margin = new Padding(0, 6, 0, 4) };

    /// <summary>A caption one size up, for the headings at the top of the window.</summary>
    public static Label Heading(string text)
    {
        var heading = Caption(text);
        heading.Font = new Font(UiFont.FontFamily, UiFont.SizeInPoints + 1, FontStyle.Bold);
        return heading;
    }

    public static Button TextButton(string text, EventHandler onClick)
    {
        var button = new Button { Text = text, AutoSize = true, Margin = new Padding(0, 2, 6, 2), Padding = new Padding(6, 0, 6, 0) };
        button.Click += onClick;
        return button;
    }

    /// <summary>An <see cref="UI.IconButton"/> showing one Windows icon glyph, with a tooltip saying what it does.</summary>
    public static Button IconButton(string glyph, string tooltip, ToolTip tips, EventHandler? onClick)
    {
        var button = new IconButton { Text = glyph, Font = new Font(IconFontName, 11f), AccessibleName = tooltip };
        tips.SetToolTip(button, tooltip);
        if (onClick is not null) button.Click += onClick;
        return button;
    }

    public static string Hz(double hz) => hz >= 1000
        ? (hz / 1000).ToString(hz >= 10_000 ? "0.#" : "0.##", CultureInfo.InvariantCulture) + " kHz"
        : hz.ToString("0", CultureInfo.InvariantCulture) + " Hz";

    public static string Db(double db) => (db > 0 ? "+" : "") + db.ToString("0.0", CultureInfo.InvariantCulture) + " dB";

    /// <summary>One-line description of a preset, e.g. "10 filters · preamp −6.6 dB".</summary>
    public static string Summary(EqPreset preset)
    {
        var enabled = preset.Filters.Count(f => f.Enabled);
        return $"{enabled} filter{(enabled == 1 ? "" : "s")} · preamp {Db(preset.Preamp)}";
    }
}

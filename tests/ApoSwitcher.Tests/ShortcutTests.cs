using System.Windows.Forms;

namespace ApoSwitcher.Tests;

public class ShortcutTests
{
    [Theory]
    [InlineData(Keys.Control | Keys.Alt | Keys.D1, true)]
    [InlineData(Keys.Alt | Keys.H, true)]
    [InlineData(Keys.F13, true)]
    [InlineData(Keys.H, false)]                           // Would swallow typing
    [InlineData(Keys.Shift | Keys.H, false)]
    [InlineData(Keys.Control | Keys.ControlKey, false)]   // Nothing but a modifier yet
    [InlineData(Keys.Alt | Keys.F4, false)]
    public void Only_keys_that_are_not_typed_are_allowed(Keys keys, bool allowed) =>
        Assert.Equal(allowed, Shortcut.IsAllowed(keys));

    [Theory]
    [InlineData(Keys.Control | Keys.Alt | Keys.D1, "Ctrl+Alt+1")]
    [InlineData(Keys.Control | Keys.Shift | Keys.NumPad3, "Ctrl+Shift+Num 3")]
    [InlineData(Keys.F9, "F9")]
    [InlineData(Keys.Control | Keys.ControlKey, "Ctrl+")]
    public void Formats_the_way_it_is_written(Keys keys, string text) => Assert.Equal(text, Shortcut.Format(keys));

    [Fact]
    public void A_shortcut_belongs_to_one_preset_and_goes_with_it()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var presets = Directory.CreateDirectory(Path.Combine(dir, "presets")).FullName;
        foreach (var name in new[] { "A", "B" })
            File.WriteAllText(Path.Combine(presets, name + ".txt"), "Filter 1: ON PK Fc 100 Hz Gain 1 dB Q 1");
        var controller = new EqController(dir);
        var keys = Keys.Control | Keys.Alt | Keys.D1;

        controller.SetShortcut("A", keys);
        controller.SetShortcut("B", keys);
        Assert.Equal(Keys.None, controller.ShortcutOf("A"));
        Assert.Equal(new[] { ("B", keys) }, new EqController(dir).Shortcuts()); // Saved

        controller.SetShortcut("B", Keys.None);
        Assert.Empty(controller.Shortcuts());
        Directory.Delete(dir, true);
    }
}

using ApoSwitcher.Presets;

namespace ApoSwitcher.Tests;

public sealed class PresetOrderTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("aposwitcher-tests").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private EqController Create(params string[] presets)
    {
        var controller = new EqController(_dir);
        foreach (var name in presets)
            controller.AddPreset(ApoFormat.Parse(name, "Filter 1: ON PK Fc 1000 Hz Gain 1 dB Q 1"));
        return controller;
    }

    [Theory]
    [InlineData("A", 2, "B,C,A,D")]
    [InlineData("A", 3, "B,C,D,A")]
    [InlineData("D", 0, "D,A,B,C")]
    [InlineData("C", 1, "A,C,B,D")]
    [InlineData("B", 1, "A,B,C,D")]
    public void Moving_puts_a_preset_on_the_row(string name, int index, string expected)
    {
        var controller = Create("A", "B", "C", "D");
        controller.MovePreset(name, index);
        Assert.Equal(expected.Split(','), controller.OrderedPresetNames());
    }

    [Fact]
    public void Order_is_saved_and_new_presets_come_last()
    {
        Create("B", "C").MovePreset("C", 0);
        Assert.Equal(["C", "B", "A"], Create("A").OrderedPresetNames());
    }

    [Fact]
    public void Sorting_by_name_twice_reverses_it()
    {
        var controller = Create("A", "B", "C");
        controller.MovePreset("C", 0);
        controller.SortPresets(byDate: false);
        Assert.Equal(["A", "B", "C"], controller.OrderedPresetNames());
        controller.SortPresets(byDate: false);
        Assert.Equal(["C", "B", "A"], controller.OrderedPresetNames());
    }

    [Fact]
    public void Sorting_by_date_puts_the_newest_first_below_starred_ones()
    {
        var controller = Create("A", "B", "C");
        foreach (var (name, day) in new[] { ("A", 2), ("B", 3), ("C", 1) })
            File.SetCreationTimeUtc(Path.Combine(controller.Presets.Folder, name + ".txt"), new DateTime(2026, 1, day, 0, 0, 0, DateTimeKind.Utc));
        controller.SetFavorite("C", true);
        controller.SortPresets(byDate: true);
        Assert.Equal(["C", "B", "A"], controller.OrderedPresetNames());
    }

    [Fact]
    public void Recent_favorites_are_the_last_starred_in_list_order()
    {
        var controller = Create("A", "B", "C", "D");
        foreach (var name in new[] { "D", "C", "A" }) controller.SetFavorite(name, true);
        Assert.Equal(["A", "C", "D"], controller.RecentFavorites(10));
        Assert.Equal(["A", "C"], controller.RecentFavorites(2));
    }

    [Fact]
    public void Starred_presets_stay_on_top()
    {
        var controller = Create("A", "B", "C");
        controller.SetFavorite("C", true);
        controller.MovePreset("A", 0);
        Assert.Equal(["C", "A", "B"], controller.OrderedPresetNames());
    }
}

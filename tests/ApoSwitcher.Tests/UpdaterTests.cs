using ApoSwitcher.Online;

namespace ApoSwitcher.Tests;

public class UpdaterTests
{
    private const string Base = "https://github.com/Niels27/apo-switcher/releases/download/v1.4.0/";

    private static string Release(string tag = "v1.4.0", string body = "notes", string host = Base) => $$"""
        {"tag_name": "{{tag}}", "body": "{{body}}", "assets": [
          {"name": "ApoSwitcher.exe", "browser_download_url": "{{host}}ApoSwitcher.exe"},
          {"name": "ApoSwitcher-small.exe", "browser_download_url": "{{host}}ApoSwitcher-small.exe"},
          {"name": "SHA256SUMS.txt", "browser_download_url": "{{host}}SHA256SUMS.txt"}]}
        """;

    [Fact]
    public void Picks_the_exe_of_the_running_variant()
    {
        var small = Updater.ParseRelease(Release(), new Version(1, 3, 0), selfContained: false)!;
        Assert.Equal(new Version(1, 4, 0), small.Version);
        Assert.Equal(Base + "ApoSwitcher-small.exe", small.Exe.ToString());
        Assert.False(small.Important);
        Assert.Equal("ApoSwitcher.exe", Updater.ParseRelease(Release(), new Version(1, 3, 0), selfContained: true)!.AssetName);
    }

    [Fact]
    public void Same_or_older_release_is_no_update()
    {
        Assert.Null(Updater.ParseRelease(Release(), new Version(1, 4, 0), false));
        Assert.Null(Updater.ParseRelease(Release(), new Version(2, 0, 0), false));
    }

    [Fact]
    public void Important_marker_is_read_from_the_notes() =>
        Assert.True(Updater.ParseRelease(Release(body: "<!-- important -->\\nFixes"), new Version(1, 3, 0), false)!.Important);

    [Theory]
    [InlineData("1.4.0")]
    [InlineData("v1.4")]
    public void Rejects_unexpected_tags(string tag) =>
        Assert.Throws<FormatException>(() => Updater.ParseRelease(Release(tag), new Version(1, 3, 0), false));

    [Fact]
    public void Rejects_downloads_from_anywhere_else() =>
        Assert.Throws<FormatException>(() => Updater.ParseRelease(Release(host: "https://example.com/"), new Version(1, 3, 0), false));

    [Fact]
    public void Finds_the_checksum_of_a_file()
    {
        var sums = $"{new string('a', 64)}  ApoSwitcher-small.exe\n{new string('B', 64)}  ApoSwitcher.exe\n";
        Assert.Equal(new string('b', 64), Updater.ExpectedHash(sums, "ApoSwitcher.exe"));
        Assert.Throws<FormatException>(() => Updater.ExpectedHash(sums, "Other.exe"));
    }

    [Fact]
    public void Install_swaps_the_exe_and_keeps_the_old_one_until_cleanup()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var exe = Path.Combine(dir, "ApoSwitcher.exe");
        File.WriteAllText(exe, "old");
        File.WriteAllText(exe + ".new", "new");

        Updater.Install(exe + ".new", exe);
        Assert.Equal("new", File.ReadAllText(exe));
        Assert.Equal("old", File.ReadAllText(exe + ".old"));

        Updater.CleanUp(exe);
        Assert.Equal(new[] { exe }, Directory.GetFiles(dir));
        Directory.Delete(dir, true);
    }
}

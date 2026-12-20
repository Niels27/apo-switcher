using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace ApoSwitcher.Online;

/// <summary>A newer release on GitHub, with the download for the variant that is running.</summary>
/// <param name="Version">The release's version.</param>
/// <param name="Important">The release asks to tell users with a prompt (its notes contain <see cref="Updater.ImportantMarker"/>).</param>
/// <param name="Page">The release page, for what is new.</param>
/// <param name="Exe">Download of the exe of the same variant (self-contained or small).</param>
/// <param name="Sums">Download of the release's SHA256SUMS.txt.</param>
/// <param name="AssetName">File name of the exe in the release.</param>
public sealed record UpdateInfo(Version Version, bool Important, Uri Page, Uri Exe, Uri Sums, string AssetName);

/// <summary>
/// Finds, downloads and installs new releases from GitHub. The download is checked against the release's
/// SHA256SUMS.txt, then swapped in next to the running exe, which Windows allows to be renamed but not overwritten.
/// </summary>
public sealed class Updater : IDisposable
{
    /// <summary>Release notes containing this line make the app prompt users; other releases only show in the menu.</summary>
    public const string ImportantMarker = "<!-- important -->";

    private const string Repo = "Niels27/apo-switcher";
    private const string DownloadPrefix = "https://github.com/" + Repo + "/releases/download/";
    private const long MaxReleaseJson = 1_000_000, MaxSums = 10_000, MaxExe = 200_000_000;

    private readonly HttpClient _http;

    public Updater()
    {
        _http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"ApoSwitcher/{Current}");
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    /// <summary>Version of the running app.</summary>
    public static Version Current { get; } = Version.Parse(
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0]);

    /// <summary>True for the 50 MB build that includes .NET; it updates from ApoSwitcher.exe, the small one from ApoSwitcher-small.exe.</summary>
    public static bool SelfContained { get; } = Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
        .Any(a => a.Key == "SelfContained" && string.Equals(a.Value, "true", StringComparison.OrdinalIgnoreCase));

    /// <summary>The newest release when it is newer than the running app, otherwise null.</summary>
    /// <exception cref="HttpRequestException">GitHub could not be reached or refused (for example its hourly limit).</exception>
    /// <exception cref="FormatException">The release information is not as expected.</exception>
    public async Task<UpdateInfo?> CheckAsync(CancellationToken ct)
    {
        var json = await GetLimitedAsync(new Uri($"https://api.github.com/repos/{Repo}/releases/latest"), MaxReleaseJson, ct);
        var update = ParseRelease(System.Text.Encoding.UTF8.GetString(json), Current, SelfContained);
        Log.Info("update_checked", ("current", Current), ("latest", update?.Version.ToString() ?? "none newer"));
        return update;
    }

    /// <summary>Reads GitHub's "latest release" JSON. Returns null when it is not newer than <paramref name="current"/>.</summary>
    /// <exception cref="FormatException">The tag is not vX.Y.Z, or the exe or checksums are missing or hosted elsewhere.</exception>
    public static UpdateInfo? ParseRelease(string json, Version current, bool selfContained)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var tag = root.GetProperty("tag_name").GetString() ?? "";
            if (!tag.StartsWith('v') || !Version.TryParse(tag[1..], out var version) || version.Build < 0)
                throw new FormatException($"Release tag \"{tag}\" is not a version like v1.2.3.");
            if (version <= current) return null;

            var assetName = selfContained ? "ApoSwitcher.exe" : "ApoSwitcher-small.exe";
            var assets = root.GetProperty("assets").EnumerateArray()
                .ToDictionary(a => a.GetProperty("name").GetString() ?? "", a => a.GetProperty("browser_download_url").GetString() ?? "");
            return new UpdateInfo(
                version,
                (root.TryGetProperty("body", out var body) ? body.GetString() ?? "" : "").Contains(ImportantMarker),
                new Uri($"https://github.com/{Repo}/releases/tag/{tag}"),
                Download(assets, assetName),
                Download(assets, "SHA256SUMS.txt"),
                assetName);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new FormatException("GitHub's release information is not in the expected format.", ex);
        }
    }

    // Only files of this repository's releases are accepted, whatever the JSON says.
    private static Uri Download(Dictionary<string, string> assets, string name) =>
        assets.TryGetValue(name, out var url) && url.StartsWith(DownloadPrefix, StringComparison.Ordinal)
            ? new Uri(url)
            : throw new FormatException($"The release has no {name}.");

    /// <summary>The SHA-256 that SHA256SUMS.txt lists for <paramref name="fileName"/>, in lowercase hex.</summary>
    /// <exception cref="FormatException">The file is not listed.</exception>
    public static string ExpectedHash(string sums, string fileName) =>
        sums.Split('\n')
            .Select(line => line.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries))
            .Where(parts => parts.Length == 2 && parts[1].Trim().TrimStart('*') == fileName && parts[0].Length == 64)
            .Select(parts => parts[0].ToLowerInvariant())
            .FirstOrDefault() ?? throw new FormatException($"SHA256SUMS.txt does not list {fileName}.");

    /// <summary>
    /// Downloads the new exe next to <paramref name="exePath"/> as <c>.new</c> and checks it against the release's checksums.
    /// </summary>
    /// <returns>Path of the verified download.</returns>
    /// <exception cref="HttpRequestException">A download failed.</exception>
    /// <exception cref="InvalidDataException">The download does not match its checksum; it has been deleted.</exception>
    /// <exception cref="UnauthorizedAccessException">The exe's folder is not writable, for example Program Files.</exception>
    public async Task<string> DownloadAsync(UpdateInfo update, string exePath, IProgress<int> percent, CancellationToken ct)
    {
        var expected = ExpectedHash(System.Text.Encoding.UTF8.GetString(await GetLimitedAsync(update.Sums, MaxSums, ct)), update.AssetName);
        var target = exePath + ".new";
        try
        {
            using (var response = await _http.GetAsync(update.Exe, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                response.EnsureSuccessStatusCode();
                var total = response.Content.Headers.ContentLength;
                if (total > MaxExe) throw new HttpRequestException($"The download is larger than {MaxExe} bytes.");
                await using var source = await response.Content.ReadAsStreamAsync(ct);
                await using var file = File.Create(target);
                var chunk = new byte[81920];
                long done = 0;
                int read;
                while ((read = await source.ReadAsync(chunk, ct)) > 0)
                {
                    done += read;
                    if (done > MaxExe) throw new HttpRequestException($"The download is larger than {MaxExe} bytes.");
                    await file.WriteAsync(chunk.AsMemory(0, read), ct);
                    if (total > 0) percent.Report((int)(done * 100 / total.Value));
                }
            }
            string actual;
            await using (var file = File.OpenRead(target))
                actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(file, ct));
            if (actual != expected)
                throw new InvalidDataException($"The download does not match its checksum (expected {expected}, got {actual}).");
            Log.Info("update_downloaded", ("version", update.Version), ("file", target));
            return target;
        }
        catch
        {
            TryDelete(target);
            throw;
        }
    }

    /// <summary>Puts <paramref name="newFile"/> in place of the running exe, which is kept as <c>.old</c> until the next start.</summary>
    /// <exception cref="IOException">The swap failed; the running exe is back in place.</exception>
    public static void Install(string newFile, string exePath)
    {
        var old = exePath + ".old";
        TryDelete(old);
        File.Move(exePath, old);
        try
        {
            File.Move(newFile, exePath);
        }
        catch
        {
            File.Move(old, exePath);
            throw;
        }
        Log.Info("update_installed", ("exe", exePath));
    }

    /// <summary>Deletes what an earlier update left next to the exe.</summary>
    public static void CleanUp(string exePath)
    {
        TryDelete(exePath + ".old");
        TryDelete(exePath + ".new");
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("update_cleanup_failed", ("file", path), ("error", ex.Message));
        }
    }

    private async Task<byte[]> GetLimitedAsync(Uri uri, long maxBytes, CancellationToken ct)
    {
        using var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"{uri} returned HTTP {(int)response.StatusCode}.", null, response.StatusCode);
        if (response.Content.Headers.ContentLength > maxBytes)
            throw new HttpRequestException($"{uri} is larger than the {maxBytes} byte limit.");
        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        return bytes.Length <= maxBytes ? bytes : throw new HttpRequestException($"{uri} is larger than the {maxBytes} byte limit.");
    }

    public void Dispose() => _http.Dispose();
}

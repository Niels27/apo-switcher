using System.Text;
using System.Text.RegularExpressions;
using ApoSwitcher.Presets;

namespace ApoSwitcher.Online;

/// <summary>One measured headphone in the AutoEq database.</summary>
/// <param name="Name">Headphone model.</param>
/// <param name="Source">Who measured it, e.g. "oratory1990".</param>
/// <param name="Rig">Measurement rig, when the source has several.</param>
/// <param name="RelativePath">URL-encoded path below AutoEq's results folder.</param>
public sealed record AutoEqEntry(string Name, string Source, string? Rig, string RelativePath)
{
    public string PresetName => $"{Name} ({Source})";
}

/// <summary>
/// Searches and downloads presets from the AutoEq project (github.com/jaakkopasanen/AutoEq), which includes
/// oratory1990's measurements. The index (~1 MB) is cached on disk for a week and reused when offline.
/// Not thread-safe: use it from the UI thread.
/// </summary>
public sealed partial class AutoEqClient : IDisposable
{
    private const string ResultsBase = "https://raw.githubusercontent.com/jaakkopasanen/AutoEq/master/results/";
    private const long MaxIndexBytes = 20_000_000;
    private const long MaxPresetBytes = 64_000;
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromDays(7);

    private readonly HttpClient _http;
    private readonly string _cacheFile;
    private readonly Dictionary<string, EqPreset> _presets = new();
    private IReadOnlyList<AutoEqEntry>? _index;

    /// <param name="cacheDirectory">Folder for the cached index file.</param>
    public AutoEqClient(string cacheDirectory)
    {
        _cacheFile = Path.Combine(cacheDirectory, "autoeq-index.md");
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("ApoSwitcher/1.0");
    }

    // Example index line:
    // - [Sennheiser HD 650](./crinacle/GRAS%2043AG-7%20over-ear/Sennheiser%20HD%20650) by crinacle on GRAS 43AG-7
    [GeneratedRegex(@"^- \[(?<name>.+?)\]\(\./(?<path>.+)\) by (?<source>.+?)(?: on (?<rig>.+))?$")]
    private static partial Regex IndexLine();

    /// <summary>Returns the full index: from memory, a fresh disk cache, the network, or a stale cache when offline.</summary>
    /// <exception cref="HttpRequestException">Download failed and there is no cached copy.</exception>
    public async Task<IReadOnlyList<AutoEqEntry>> GetIndexAsync(CancellationToken ct)
    {
        if (_index is not null) return _index;

        var cache = new FileInfo(_cacheFile);
        if (cache.Exists && DateTime.UtcNow - cache.LastWriteTimeUtc < CacheLifetime)
            return _index = ParseIndex(await File.ReadAllTextAsync(_cacheFile, ct));

        try
        {
            var started = DateTime.UtcNow;
            var text = await GetLimitedAsync(new Uri(ResultsBase + "INDEX.md"), MaxIndexBytes, ct);
            var parsed = ParseIndex(text);
            if (parsed.Count == 0)
                throw new FormatException("The AutoEq index downloaded but contained no entries.");
            await File.WriteAllTextAsync(_cacheFile, text, ct);
            Log.Info("autoeq_index_downloaded", ("entries", parsed.Count), ("ms", (int)(DateTime.UtcNow - started).TotalMilliseconds));
            return _index = parsed;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or FormatException && cache.Exists)
        {
            Log.Warn("autoeq_index_stale_cache_used", ("error", ex.Message));
            return _index = ParseIndex(await File.ReadAllTextAsync(_cacheFile, ct));
        }
    }

    /// <summary>Parses AutoEq's INDEX.md. Lines that do not match, or whose path is not a plain relative path, are skipped.</summary>
    public static IReadOnlyList<AutoEqEntry> ParseIndex(string markdown)
    {
        var entries = new List<AutoEqEntry>();
        foreach (var raw in markdown.Split('\n'))
        {
            var m = IndexLine().Match(raw.TrimEnd('\r'));
            if (!m.Success) continue;
            var path = m.Groups["path"].Value;
            if (path.Contains("..") || path.Contains(':') || path.Contains('?') || path.Contains('#') || path.StartsWith('/'))
                continue;
            entries.Add(new AutoEqEntry(
                m.Groups["name"].Value.Trim(),
                m.Groups["source"].Value.Trim(),
                m.Groups["rig"].Success ? m.Groups["rig"].Value.Trim() : null,
                path));
        }
        return entries;
    }

    /// <summary>
    /// Case-insensitive filter where every word must appear in the name, source or rig. Order is kept;
    /// an empty query returns everything.
    /// </summary>
    public static IEnumerable<AutoEqEntry> Filter(IReadOnlyList<AutoEqEntry> all, string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return all.Where(e => words.All(w =>
            e.Name.Contains(w, StringComparison.OrdinalIgnoreCase) ||
            e.Source.Contains(w, StringComparison.OrdinalIgnoreCase) ||
            (e.Rig?.Contains(w, StringComparison.OrdinalIgnoreCase) ?? false)));
    }

    /// <summary>URL of the entry's APO parametric file: <c>&lt;path&gt;/&lt;folder name&gt; ParametricEQ.txt</c>.</summary>
    public static Uri ParametricEqUri(AutoEqEntry entry)
    {
        var folderName = entry.RelativePath.Split('/')[^1];
        var uri = new Uri(ResultsBase + entry.RelativePath + "/" + folderName + "%20ParametricEQ.txt");
        if (uri.Host != "raw.githubusercontent.com")
            throw new InvalidOperationException($"Refusing to download from unexpected host {uri.Host}.");
        return uri;
    }

    /// <summary>Downloads and validates the entry's parametric preset; results are kept in memory for previews.</summary>
    /// <exception cref="HttpRequestException">Download failed (e.g. this entry has no parametric file).</exception>
    /// <exception cref="FormatException">The file is not a valid preset.</exception>
    public async Task<EqPreset> DownloadPresetAsync(AutoEqEntry entry, CancellationToken ct)
    {
        if (_presets.TryGetValue(entry.RelativePath, out var cached)) return cached;
        var uri = ParametricEqUri(entry);
        var text = await GetLimitedAsync(uri, MaxPresetBytes, ct);
        var preset = ApoFormat.Parse(entry.PresetName, text);
        Log.Info("autoeq_preset_downloaded", ("name", entry.PresetName), ("filters", preset.Filters.Count));
        return _presets[entry.RelativePath] = preset;
    }

    private async Task<string> GetLimitedAsync(Uri uri, long maxBytes, CancellationToken ct)
    {
        using var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"{uri} returned HTTP {(int)response.StatusCode}.", null, response.StatusCode);
        if (response.Content.Headers.ContentLength > maxBytes)
            throw new HttpRequestException($"{uri} is larger than the {maxBytes} byte limit.");

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > maxBytes)
                throw new HttpRequestException($"{uri} is larger than the {maxBytes} byte limit.");
            buffer.Write(chunk, 0, read);
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    public void Dispose() => _http.Dispose();
}

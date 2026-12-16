using System.Globalization;
using System.Text;

namespace ApoSwitcher;

/// <summary>
/// Minimal append-only file logger. Each entry is one line: timestamp, level, event name and
/// key=value fields, followed by the exception (with stack trace) for errors.
/// The file is rotated to <c>.old</c> at 1 MB.
/// </summary>
internal static class Log
{
    private const long MaxBytes = 1_000_000;
    private static readonly object Gate = new();
    private static string? _path;

    /// <summary>Starts logging to <c>aposwitcher.log</c> in <paramref name="directory"/>.</summary>
    public static void Init(string directory) => _path = Path.Combine(directory, "aposwitcher.log");

    public static void Info(string evt, params (string Key, object? Value)[] fields) => Write("INFO", evt, null, fields);

    public static void Warn(string evt, params (string Key, object? Value)[] fields) => Write("WARN", evt, null, fields);

    public static void Error(string evt, Exception? ex, params (string Key, object? Value)[] fields) => Write("ERROR", evt, ex, fields);

    private static void Write(string level, string evt, Exception? ex, (string Key, object? Value)[] fields)
    {
        if (_path is null) return;

        var line = new StringBuilder()
            .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture))
            .Append(' ').Append(level).Append(' ').Append(evt);
        foreach (var (key, value) in fields)
            line.Append(' ').Append(key).Append('=').Append(Quote(value));
        if (ex is not null)
            line.AppendLine().Append(ex);
        line.AppendLine();

        lock (Gate)
        {
            try
            {
                var file = new FileInfo(_path);
                if (file.Exists && file.Length > MaxBytes)
                    File.Move(_path, _path + ".old", overwrite: true);
                File.AppendAllText(_path, line.ToString());
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The log is the only error channel; if it is unwritable there is nowhere left to report to,
                // and a logging failure must never take down the EQ itself.
            }
        }
    }

    private static string Quote(object? value)
    {
        var s = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "null";
        return s.Contains(' ') || s.Contains('"') ? "\"" + s.Replace("\"", "\\\"") + "\"" : s;
    }
}

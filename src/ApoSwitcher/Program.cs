using System.Runtime.InteropServices;
using ApoSwitcher.UI;

namespace ApoSwitcher;

/// <summary>
/// Entry point. Usage:
/// <code>
/// ApoSwitcher.exe                      open the window (or bring the running instance's window up)
/// ApoSwitcher.exe --tray               start hidden in the tray (used for Start with Windows)
/// ApoSwitcher.exe --import a.peace ... import preset files (.peace or APO .txt) and exit
/// ApoSwitcher.exe --after-update PID  start after an update, once the old version (PID) has exited
/// </code>
/// </summary>
internal static class Program
{
    private const string MutexName = @"Local\ApoSwitcher.SingleInstance";
    private const string ShowEventName = @"Local\ApoSwitcher.Show";
    public const string AfterUpdateArgument = "--after-update";

    [STAThread]
    private static int Main(string[] args)
    {
        var dataDir = DataDirectory();
        Log.Init(dataDir);

        if (args.Length > 0 && args[0] == "--import")
            return ImportFromCommandLine(dataDir, args[1..]);

        if (args.Length == 2 && args[0] == AfterUpdateArgument && int.TryParse(args[1], out int oldPid))
            WaitForExit(oldPid);

        using var mutex = new Mutex(initiallyOwned: true, MutexName, out bool firstInstance);
        using var showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        if (!firstInstance)
        {
            showSignal.Set();
            return 0;
        }

        ApplicationConfiguration.Initialize();
        var controller = new EqController(dataDir);
        Theme.Apply(controller.Settings.Theme);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
        {
            Log.Error("unhandled_ui_exception", e.Exception);
            MessageBox.Show($"Something went wrong:\n\n{e.Exception.Message}\n\nDetails are in aposwitcher.log in the app's data folder.",
                "APO Switcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("unhandled_exception", e.ExceptionObject as Exception);

        bool startHidden = args.Contains("--tray");
        Log.Info("started", ("version", Application.ProductVersion), ("hidden", startHidden), ("dir", dataDir));
        using var app = new TrayApp(controller, startHidden, showSignal);
        Application.Run(app);
        Log.Info("exited");
        return 0;
    }

    /// <summary>
    /// Where settings, presets and the log live. Next to the exe when it runs portable (a settings.json or an
    /// empty file named "portable" is there), otherwise in %LOCALAPPDATA%\APO Switcher, so the app works from
    /// read-only places like Program Files and does not clutter the Downloads folder.
    /// </summary>
    private static string DataDirectory()
    {
        var exeDir = AppContext.BaseDirectory;
        if (File.Exists(Path.Combine(exeDir, "settings.json")) || File.Exists(Path.Combine(exeDir, "portable")))
            return exeDir;
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "APO Switcher");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void WaitForExit(int pid)
    {
        try
        {
            using var old = System.Diagnostics.Process.GetProcessById(pid);
            if (!old.WaitForExit(TimeSpan.FromSeconds(15)))
                Log.Warn("update_old_still_running", ("pid", pid));
        }
        catch (ArgumentException)
        {
            // Already gone.
        }
    }

    /// <summary>Imports each file into the preset folder. Returns 0 when all succeeded, 1 otherwise.</summary>
    private static int ImportFromCommandLine(string dataDir, string[] files)
    {
        AttachConsole(AttachParentProcess); // WinExe has no console; borrow the caller's so messages are visible.
        if (files.Length == 0)
        {
            Console.Error.WriteLine("Usage: ApoSwitcher.exe --import <file.peace|file.txt> [...]");
            return 1;
        }

        var controller = new EqController(dataDir);
        int failures = 0;
        foreach (var file in files)
        {
            try
            {
                Console.WriteLine($"Imported \"{controller.ImportFile(file)}\" from {file}");
            }
            catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
            {
                failures++;
                Log.Error("import_failed", ex, ("file", file));
                Console.Error.WriteLine($"Failed to import {file}: {ex.Message}");
            }
        }
        return failures == 0 ? 0 : 1;
    }

    private const int AttachParentProcess = -1;

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int processId);
}

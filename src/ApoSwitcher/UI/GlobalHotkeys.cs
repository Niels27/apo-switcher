using System.Runtime.InteropServices;

namespace ApoSwitcher.UI;

/// <summary>
/// The presets' shortcuts, registered with Windows so they work while any program has the focus. Windows only
/// reports the registered combinations; no other keys reach the app.
/// </summary>
internal sealed class GlobalHotkeys : NativeWindow, IDisposable
{
    private const int WmHotkey = 0x0312;
    private const int ModAlt = 1, ModControl = 2, ModShift = 4, ModNoRepeat = 0x4000;
    private const int ProbeId = 0xBFFF; // The highest id an application may use.

    private readonly List<string> _presets = new(); // A hotkey's id is its index here.
    private readonly HashSet<string> _failed = new(StringComparer.OrdinalIgnoreCase);

    public GlobalHotkeys() => CreateHandle(new CreateParams());

    /// <summary>Raised with the preset's name when its shortcut is pressed.</summary>
    public event Action<string>? Pressed;

    /// <summary>True when the preset's shortcut could not be registered, because another program has it.</summary>
    public bool Failed(string preset) => _failed.Contains(preset);

    /// <summary>Replaces all registered shortcuts.</summary>
    public void Register(IEnumerable<(string Preset, Keys Keys)> shortcuts)
    {
        Clear();
        _failed.Clear();
        foreach (var (preset, keys) in shortcuts)
        {
            if (TryRegister(_presets.Count, keys))
            {
                _presets.Add(preset);
                continue;
            }
            _failed.Add(preset);
            Log.Warn("hotkey_unavailable", ("preset", preset), ("keys", Shortcut.Format(keys)), ("error", Marshal.GetLastPInvokeError()));
        }
    }

    /// <summary>Releases all shortcuts, so the keys reach the window that asks for a new one.</summary>
    public void Clear()
    {
        for (var id = 0; id < _presets.Count; id++)
            UnregisterHotKey(Handle, id);
        _presets.Clear();
    }

    /// <summary>Whether no other program has this combination. Call after <see cref="Clear"/>.</summary>
    public bool IsAvailable(Keys keys)
    {
        if (!TryRegister(ProbeId, keys)) return false;
        UnregisterHotKey(Handle, ProbeId);
        return true;
    }

    private bool TryRegister(int id, Keys keys)
    {
        var modifiers = ModNoRepeat |
                        ((keys & Keys.Alt) != 0 ? ModAlt : 0) |
                        ((keys & Keys.Control) != 0 ? ModControl : 0) |
                        ((keys & Keys.Shift) != 0 ? ModShift : 0);
        return RegisterHotKey(Handle, id, modifiers, (int)(keys & Keys.KeyCode));
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmHotkey && (int)m.WParam is var id && id >= 0 && id < _presets.Count)
            Pressed?.Invoke(_presets[id]);
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        Clear();
        DestroyHandle();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr window, int id, int modifiers, int key);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr window, int id);
}

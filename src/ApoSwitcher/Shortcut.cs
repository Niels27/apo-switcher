using System.Runtime.InteropServices;

namespace ApoSwitcher;

/// <summary>Which key combinations may switch presets, and how they are written.</summary>
public static class Shortcut
{
    /// <summary>
    /// A shortcut works in every program, so it must not be something typed normally: it needs Ctrl or Alt,
    /// unless it is a function key. Alt+F4 stays with Windows.
    /// </summary>
    public static bool IsAllowed(Keys keys)
    {
        var key = keys & Keys.KeyCode;
        if (IsModifier(key) || key is Keys.None or Keys.ProcessKey || keys == (Keys.Alt | Keys.F4)) return false;
        return (keys & (Keys.Control | Keys.Alt)) != 0 || key is >= Keys.F1 and <= Keys.F24;
    }

    public static bool IsModifier(Keys key) => key is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin;

    /// <summary>For example "Ctrl+Alt+1". A modifier key on its own gives the modifiers held, ending in "+".</summary>
    public static string Format(Keys keys)
    {
        var text = ((keys & Keys.Control) != 0 ? "Ctrl+" : "") +
                   ((keys & Keys.Alt) != 0 ? "Alt+" : "") +
                   ((keys & Keys.Shift) != 0 ? "Shift+" : "");
        var key = keys & Keys.KeyCode;
        return IsModifier(key) ? text : text + KeyName(key);
    }

    private static string KeyName(Keys key) => key switch
    {
        >= Keys.D0 and <= Keys.D9 => ((int)(key - Keys.D0)).ToString(),
        >= Keys.NumPad0 and <= Keys.NumPad9 => $"Num {(int)(key - Keys.NumPad0)}",
        Keys.PageUp => "Page Up",
        Keys.PageDown => "Page Down",
        // Punctuation keys are named after what the keyboard layout prints on them.
        >= Keys.OemSemicolon and <= Keys.OemBackslash when MapVirtualKey((uint)key, 2) is var c and > 32 => char.ToUpper((char)(c & 0xFFFF)).ToString(),
        _ => key.ToString(),
    };

    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
    private static extern uint MapVirtualKey(uint code, uint mapType);
}

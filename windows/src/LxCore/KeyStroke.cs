namespace Lx.Core;

/// <summary>
/// A key pressed in the panel, as Windows reports it: the virtual key (VK_*), the character the key
/// types without modifiers in the current layout, and the modifiers held. The Windows counterpart
/// of the <c>NSEvent</c> the Mac panel hands to its key handlers; plain data, so the key handling
/// can be tested. ⌘ is Ctrl on Windows, ⌥ is Alt.
/// </summary>
public readonly record struct KeyStroke(
    uint VirtualKey, char? Character, bool Control, bool Alt, bool Shift, bool Win, bool IsRepeat = false)
{
    // Virtual keys the panel looks at.
    public const uint Back = 0x08, Tab = 0x09, Return = 0x0D, Escape = 0x1B, PageUp = 0x21, PageDown = 0x22,
        Up = 0x26, Down = 0x28, Numpad0 = 0x60;

    /// <summary>Ctrl, Alt or Win is held, as ⌘, ⌥ or ⌃ on a Mac: the key is a chord, not typing.</summary>
    public bool IsChord => Control || Alt || Win;

    /// <summary>No modifier at all.</summary>
    public bool Plain => !Control && !Alt && !Shift && !Win;

    /// <summary>Ctrl and nothing else, as ⌘ alone on a Mac.</summary>
    public bool ControlOnly => Control && !Alt && !Shift && !Win;

    /// <summary>
    /// 1…9 for Ctrl+1…Ctrl+9 with no other modifier, on the digit row (whatever it types, as on
    /// AZERTY) or the keypad; else null.
    /// </summary>
    public int? RowDigit
    {
        get
        {
            if (!ControlOnly) return null;
            if (VirtualKey is >= '1' and <= '9') return (int)(VirtualKey - '0');
            if (VirtualKey is >= Numpad0 + 1 and <= Numpad0 + 9) return (int)(VirtualKey - Numpad0);
            return null;
        }
    }

    /// <summary>The hotkey this press would be, as recorded in settings; null for keys lx cannot bind.</summary>
    public Hotkey? Hotkey
    {
        get
        {
            uint mods = 0;
            if (Alt) mods |= 0x1;
            if (Control) mods |= 0x2;
            if (Shift) mods |= 0x4;
            if (Win) mods |= 0x8;
            return Core.Hotkey.FromWin32(VirtualKey, mods);
        }
    }
}

/// <summary>
/// How shortcuts are named in hints and the ⌘K menu: the Mac's glyphs (<c>⌘P</c>, <c>↵</c>) on a
/// Mac, Windows key names (<c>Ctrl+P</c>, <c>Enter</c>) on Windows, where ⌘ is Ctrl.
/// </summary>
public static class Shortcut
{
    /// <summary>↵, or Enter.</summary>
    public static string Enter(Platform? platform = null) => IsWindows(platform) ? "Enter" : "↵";

    /// <summary>⎋, or Esc.</summary>
    public static string Escape(Platform? platform = null) => IsWindows(platform) ? "Esc" : "⎋";

    /// <summary>⌘ plus <paramref name="key"/>, like <c>⌘P</c> or <c>Ctrl+P</c>.</summary>
    public static string Command(char key, Platform? platform = null) =>
        IsWindows(platform) ? "Ctrl+" + KeyName(key) : "⌘" + char.ToUpperInvariant(key);

    /// <summary>⇧⌘ plus <paramref name="key"/>, like <c>⇧⌘⌫</c> or <c>Ctrl+Shift+Backspace</c>.</summary>
    public static string ShiftCommand(char key, Platform? platform = null) =>
        IsWindows(platform) ? "Ctrl+Shift+" + KeyName(key) : "⇧⌘" + char.ToUpperInvariant(key);

    /// <summary>The number hint of the <paramref name="number"/>th visible row, like <c>⌘1</c> or <c>Ctrl+1</c>.</summary>
    public static string Row(int number, Platform? platform = null) =>
        IsWindows(platform) ? $"Ctrl+{number}" : $"⌘{number}";

    /// <summary>
    /// Whether <paramref name="stroke"/> presses Ctrl (and Shift with <paramref name="shift"/>) plus
    /// <paramref name="key"/>, and no other modifier. <c>⌫</c> is Backspace and <c>↵</c> Enter; other
    /// keys compare by the character they type, as the Mac compares
    /// <c>charactersIgnoringModifiers</c>.
    /// </summary>
    public static bool Matches(char key, bool shift, KeyStroke stroke)
    {
        if (!stroke.Control || stroke.Alt || stroke.Win || stroke.Shift != shift) return false;
        if (key == '⌫') return stroke.VirtualKey == KeyStroke.Back;
        if (key == '↵') return stroke.VirtualKey == KeyStroke.Return;
        return stroke.Character is { } c && char.ToLowerInvariant(c) == char.ToLowerInvariant(key);
    }

    private static string KeyName(char key) => key switch
    {
        '⌫' => "Backspace",
        '↵' => "Enter",
        '⎋' => "Esc",
        _ => char.ToUpperInvariant(key).ToString(),
    };

    private static bool IsWindows(Platform? platform) => (platform ?? Platforms.Current) == Platform.Windows;
}

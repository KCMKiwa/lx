namespace Lx.Core;

/// <summary>
/// Where lx runs, for the few things that differ: the default launcher hotkey and what
/// <c>cmd</c> means in a hotkey. Passed explicitly where it matters so tests stay deterministic.
/// </summary>
public enum Platform
{
    Mac,
    Windows,
}

public static class Platforms
{
    /// <summary>The platform this process runs on: Windows, else the Mac behaviour.</summary>
    public static Platform Current => OperatingSystem.IsWindows() ? Platform.Windows : Platform.Mac;
}

/// <summary>
/// A global shortcut: a virtual key code plus modifier flags. Key codes and flags are Carbon's
/// on every platform, so configs and tests mean the same thing; <see cref="Win32VirtualKey"/>
/// and <see cref="Win32Modifiers"/> translate for <c>RegisterHotKey</c>.
/// </summary>
public readonly record struct Hotkey(uint KeyCode, uint Modifiers)
{
    // Carbon modifier flags (cmdKey, shiftKey, optionKey, controlKey).
    public const uint Command = 1 << 8;
    public const uint Shift = 1 << 9;
    public const uint Option = 1 << 11;
    public const uint Control = 1 << 12;
    /// <summary>The Windows key; only parsed on Windows. Not a Carbon flag.</summary>
    public const uint Win = 1 << 16;

    /// <summary>
    /// Parses strings like <c>cmd+space</c> or <c>shift+cmd+v</c>. Needs at least one modifier.
    /// On Windows <c>cmd</c>/<c>command</c> mean <c>ctrl</c> and <c>win</c> is the Windows key.
    /// </summary>
    public static Hotkey Parse(string text, Platform? platform = null)
    {
        var windows = (platform ?? Platforms.Current) == Platform.Windows;
        var parts = text.ToLowerInvariant().Split('+', StringSplitOptions.RemoveEmptyEntries)
            .Select(SwiftText.Trim).ToList();
        if (parts.Count == 0 || !KeyCodes.TryGetValue(parts[^1], out var code))
        {
            throw new HotkeyError(text);
        }
        uint mods = 0;
        foreach (var name in parts.Take(parts.Count - 1))
        {
            switch (name)
            {
                case "cmd" or "command": mods |= windows ? Control : Command; break;
                case "shift": mods |= Shift; break;
                case "opt" or "option" or "alt": mods |= Option; break;
                case "ctrl" or "control": mods |= Control; break;
                case "win" when windows: mods |= Win; break;
                default: throw new HotkeyError(text);
            }
        }
        if (mods == 0) throw new HotkeyError(text);
        return new Hotkey(code, mods);
    }

    /// <summary>The canonical config text, modifiers in macOS order: <c>ctrl+opt+shift+cmd+k</c>.</summary>
    public string Text
    {
        get
        {
            var modifiers = Modifiers;
            return string.Join("+", ModifierNames.Where(m => (modifiers & m.Flag) != 0).Select(m => m.Name)
                .Append(Name(KeyCode) ?? "?"));
        }
    }

    /// <summary>How macOS menus show it, like <c>⇧⌘V</c> or <c>⌥Space</c>.</summary>
    public string Symbols
    {
        get
        {
            var modifiers = Modifiers;
            var mods = string.Concat(ModifierNames.Where(m => (modifiers & m.Flag) != 0).Select(m => m.Symbol));
            var key = Name(KeyCode) ?? "?";
            var shown = key switch
            {
                "space" => "Space",
                "return" => "↩",
                "tab" => "⇥",
                "escape" => "⎋",
                "delete" => "⌫",
                _ => null,
            };
            return mods + (shown ?? key.ToUpperInvariant());
        }
    }

    /// <summary>
    /// How the platform shows it: <see cref="Symbols"/> on the Mac (<c>⇧⌘V</c>); on Windows the
    /// modifiers as words in Windows order, like <c>Ctrl+Shift+V</c> or <c>Alt+Space</c>, since the
    /// Mac's glyphs mean nothing there.
    /// </summary>
    public string Display(Platform? platform = null)
    {
        if ((platform ?? Platforms.Current) != Platform.Windows) return Symbols;
        var parts = new List<string>();
        // cmd only comes from a Mac-style parse; Windows reads it as ctrl.
        if ((Modifiers & (Control | Command)) != 0) parts.Add("Ctrl");
        if ((Modifiers & Option) != 0) parts.Add("Alt");
        if ((Modifiers & Shift) != 0) parts.Add("Shift");
        if ((Modifiers & Win) != 0) parts.Add("Win");
        var key = Name(KeyCode) ?? "?";
        parts.Add(key switch
        {
            "space" => "Space",
            "return" => "Enter",
            "tab" => "Tab",
            "escape" => "Esc",
            "delete" => "Backspace",
            _ => key.ToUpperInvariant(),
        });
        return string.Join("+", parts);
    }

    /// <summary>
    /// The config text as the platform writes it: <see cref="Text"/> on the Mac; on Windows the
    /// modifiers it parses to, named as on the keyboard and in Windows order, like
    /// <c>ctrl+alt+t</c> for what the Mac writes <c>ctrl+opt+t</c>. Both parse back to the same hotkey.
    /// </summary>
    public string PlatformText(Platform? platform = null)
    {
        if ((platform ?? Platforms.Current) != Platform.Windows) return Text;
        var parts = new List<string>();
        if ((Modifiers & (Control | Command)) != 0) parts.Add("ctrl");
        if ((Modifiers & Option) != 0) parts.Add("alt");
        if ((Modifiers & Shift) != 0) parts.Add("shift");
        if ((Modifiers & Win) != 0) parts.Add("win");
        parts.Add(Name(KeyCode) ?? "?");
        return string.Join("+", parts);
    }

    /// <summary>The canonical name of a key code, e.g. "space" for 0x31; null for keys lx cannot bind.</summary>
    public static string? Name(uint keyCode)
    {
        foreach (var name in new[] { "space", "return", "tab", "escape", "delete" })
        {
            if (KeyCodes[name] == keyCode) return name;
        }
        return KeyCodes.Where(kv => kv.Value == keyCode).Select(kv => kv.Key)
            .OrderBy(k => k, StringComparer.Ordinal).FirstOrDefault();
    }

    private static readonly (uint Flag, string Name, string Symbol)[] ModifierNames =
    [
        (Control, "ctrl", "⌃"), (Option, "opt", "⌥"), (Shift, "shift", "⇧"), (Command, "cmd", "⌘"),
        (Win, "win", "⊞"),
    ];

    /// <summary>ANSI key codes (kVK_*), keyed by name.</summary>
    internal static readonly Dictionary<string, uint> KeyCodes = BuildKeyCodes();

    private static Dictionary<string, uint> BuildKeyCodes()
    {
        var map = new Dictionary<string, uint>
        {
            ["space"] = 0x31, ["return"] = 0x24, ["enter"] = 0x24, ["tab"] = 0x30, ["escape"] = 0x35,
            ["esc"] = 0x35, ["delete"] = 0x33, ["backspace"] = 0x33, ["`"] = 0x32, ["-"] = 0x1B,
            ["="] = 0x18, ["["] = 0x21, ["]"] = 0x1E, ["\\"] = 0x2A, [";"] = 0x29, ["'"] = 0x27,
            [","] = 0x2B, ["."] = 0x2F, ["/"] = 0x2C,
        };
        (char, uint)[] letters =
        [
            ('a', 0x00), ('s', 0x01), ('d', 0x02), ('f', 0x03), ('h', 0x04), ('g', 0x05), ('z', 0x06),
            ('x', 0x07), ('c', 0x08), ('v', 0x09), ('b', 0x0B), ('q', 0x0C), ('w', 0x0D), ('e', 0x0E),
            ('r', 0x0F), ('y', 0x10), ('t', 0x11), ('o', 0x1F), ('u', 0x20), ('i', 0x22), ('p', 0x23),
            ('l', 0x25), ('j', 0x26), ('k', 0x28), ('n', 0x2D), ('m', 0x2E),
            ('1', 0x12), ('2', 0x13), ('3', 0x14), ('4', 0x15), ('6', 0x16), ('5', 0x17), ('9', 0x19),
            ('7', 0x1A), ('8', 0x1C), ('0', 0x1D),
        ];
        foreach (var (ch, code) in letters) map[ch.ToString()] = code;
        uint[] fkeys = [0x7A, 0x78, 0x63, 0x76, 0x60, 0x61, 0x62, 0x64, 0x65, 0x6D, 0x67, 0x6F];
        for (int i = 0; i < fkeys.Length; i++) map[$"f{i + 1}"] = fkeys[i];
        return map;
    }

    // MARK: - Windows

    /// <summary><c>RegisterHotKey</c>'s MOD_* flags for the modifiers (MOD_NOREPEAT not included).</summary>
    public uint Win32Modifiers
    {
        get
        {
            const uint modAlt = 0x1, modControl = 0x2, modShift = 0x4, modWin = 0x8;
            uint mods = 0;
            if ((Modifiers & Option) != 0) mods |= modAlt;
            if ((Modifiers & (Control | Command)) != 0) mods |= modControl;
            if ((Modifiers & Shift) != 0) mods |= modShift;
            if ((Modifiers & Win) != 0) mods |= modWin;
            return mods;
        }
    }

    /// <summary>
    /// The hotkey for a Windows key press: <paramref name="virtualKey"/> (VK_*) with
    /// <c>RegisterHotKey</c>'s MOD_* <paramref name="win32Modifiers"/>. Ctrl becomes <see cref="Control"/>,
    /// which is what <c>cmd</c> and <c>ctrl</c> parse to on Windows. null for keys lx cannot bind and
    /// for no modifier, like <see cref="Parse"/>.
    /// </summary>
    public static Hotkey? FromWin32(uint virtualKey, uint win32Modifiers)
    {
        if (!Win32KeyCodes.Value.TryGetValue(virtualKey, out var code)) return null;
        uint mods = 0;
        if ((win32Modifiers & 0x1) != 0) mods |= Option;
        if ((win32Modifiers & 0x2) != 0) mods |= Control;
        if ((win32Modifiers & 0x4) != 0) mods |= Shift;
        if ((win32Modifiers & 0x8) != 0) mods |= Win;
        return mods == 0 ? null : new Hotkey(code, mods);
    }

    /// <summary>Key codes by Windows virtual key, the inverse of <see cref="Win32VirtualKey"/>.</summary>
    private static readonly Lazy<Dictionary<uint, uint>> Win32KeyCodes = new(() =>
    {
        var map = new Dictionary<uint, uint>();
        foreach (var code in KeyCodes.Values.Distinct())
        {
            if (new Hotkey(code, 0).Win32VirtualKey is { } vk) map[vk] = code;
        }
        return map;
    });

    /// <summary>The Windows virtual-key code (VK_*) of the key; null for an unknown key code.</summary>
    public uint? Win32VirtualKey
    {
        get
        {
            var name = Name(KeyCode);
            if (name == null) return null;
            if (name.Length == 1 && name[0] is >= 'a' and <= 'z') return (uint)char.ToUpperInvariant(name[0]);
            if (name.Length == 1 && name[0] is >= '0' and <= '9') return name[0];
            if (name.Length >= 2 && name[0] == 'f' && int.TryParse(name[1..], out var n)) return (uint)(0x70 + n - 1);
            return name switch
            {
                "space" => 0x20,
                "return" => 0x0D,
                "tab" => 0x09,
                "escape" => 0x1B,
                "delete" => 0x08,
                "`" => 0xC0,
                "-" => 0xBD,
                "=" => 0xBB,
                "[" => 0xDB,
                "]" => 0xDD,
                "\\" => 0xDC,
                ";" => 0xBA,
                "'" => 0xDE,
                "," => 0xBC,
                "." => 0xBE,
                "/" => 0xBF,
                _ => null,
            };
        }
    }
}

public sealed class HotkeyError : Exception, IEquatable<HotkeyError>
{
    public string Input { get; }

    public HotkeyError(string text) : base($"invalid hotkey \"{text}\"") => Input = text;

    public string Description => Message;

    public override string ToString() => Message;

    public bool Equals(HotkeyError? other) => other != null && other.Input == Input;

    public override bool Equals(object? obj) => Equals(obj as HotkeyError);

    public override int GetHashCode() => Input.GetHashCode();
}

/// <summary>
/// A <c>[hotkeys]</c> entry: <c>keys</c> runs <c>target</c>, an app or command name as typed in the
/// launcher, optionally followed by an argument, like <c>define</c> or <c>gh swift</c>.
/// </summary>
public sealed record HotkeyBinding(string Keys, string Target);

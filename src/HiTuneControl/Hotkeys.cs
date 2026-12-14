using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace HiTuneControl;

/// <summary>A global key combination, e.g. Ctrl + Alt + N.</summary>
public readonly record struct Hotkey(ModifierKeys Modifiers, Key Key)
{
    public override string ToString()
    {
        var parts = new List<string>();
        if (Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(KeyName(Key));
        return string.Join(" + ", parts);
    }

    public static string ModifiersText(ModifierKeys m)
    {
        var h = new Hotkey(m, Key.None).ToString();
        return h.EndsWith("None") ? h[..^4] : h;
    }

    static string KeyName(Key k)
    {
        if (k >= Key.D0 && k <= Key.D9) return ((int)(k - Key.D0)).ToString();
        if (k >= Key.NumPad0 && k <= Key.NumPad9) return "Num" + (int)(k - Key.NumPad0);
        return k switch
        {
            Key.OemPlus => "=",
            Key.OemMinus => "-",
            Key.OemComma => ",",
            Key.OemPeriod => ".",
            Key.Oem3 => "`",
            _ => k.ToString(),
        };
    }

    public static Hotkey? Parse(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var tokens = s.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0) return null;

        var mods = ModifierKeys.None;
        for (int i = 0; i < tokens.Length - 1; i++)
        {
            switch (tokens[i].ToLowerInvariant())
            {
                case "ctrl": mods |= ModifierKeys.Control; break;
                case "alt": mods |= ModifierKeys.Alt; break;
                case "shift": mods |= ModifierKeys.Shift; break;
                case "win": mods |= ModifierKeys.Windows; break;
                default: return null;
            }
        }

        string last = tokens[^1];
        Key key;
        if (last.Length == 1 && char.IsDigit(last[0])) key = Key.D0 + (last[0] - '0');
        else if (last.StartsWith("Num", StringComparison.OrdinalIgnoreCase) && last.Length == 4 && char.IsDigit(last[3]))
            key = Key.NumPad0 + (last[3] - '0');
        else
        {
            key = last switch
            {
                "=" => Key.OemPlus,
                "-" => Key.OemMinus,
                "," => Key.OemComma,
                "." => Key.OemPeriod,
                "`" => Key.Oem3,
                _ => Enum.TryParse<Key>(last, true, out var k) ? k : Key.None,
            };
        }
        if (key == Key.None) return null;
        return new Hotkey(mods, key);
    }
}

/// <summary>Registers system-wide hotkeys (RegisterHotKey) on a hidden message-only window.</summary>
public sealed class HotkeyManager : IDisposable
{
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    const int WM_HOTKEY = 0x0312;
    const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_WIN = 0x8, MOD_NOREPEAT = 0x4000;

    readonly HwndSource _src;
    readonly Dictionary<int, string> _ids = new();
    int _nextId = 1;

    /// <summary>Raised on the UI thread with the action id.</summary>
    public event Action<string>? Pressed;

    public HotkeyManager()
    {
        var p = new HwndSourceParameters("HiTuneControl.Hotkeys")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0,
            ParentWindow = new IntPtr(-3), // HWND_MESSAGE
        };
        _src = new HwndSource(p);
        _src.AddHook(WndProc);
    }

    /// <summary>Re-registers all hotkeys; returns the action ids that could not be registered (taken by another app).</summary>
    public HashSet<string> Apply(IReadOnlyDictionary<string, Hotkey> map)
    {
        UnregisterAll();
        var failed = new HashSet<string>();
        foreach (var (action, hk) in map)
        {
            uint mods = MOD_NOREPEAT;
            if (hk.Modifiers.HasFlag(ModifierKeys.Control)) mods |= MOD_CONTROL;
            if (hk.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= MOD_ALT;
            if (hk.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= MOD_SHIFT;
            if (hk.Modifiers.HasFlag(ModifierKeys.Windows)) mods |= MOD_WIN;
            uint vk = (uint)KeyInterop.VirtualKeyFromKey(hk.Key);

            int id = _nextId++;
            if (RegisterHotKey(_src.Handle, id, mods, vk)) _ids[id] = action;
            else failed.Add(action);
        }
        return failed;
    }

    public void UnregisterAll()
    {
        foreach (var id in _ids.Keys) UnregisterHotKey(_src.Handle, id);
        _ids.Clear();
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && _ids.TryGetValue(wParam.ToInt32(), out var action))
        {
            handled = true;
            Pressed?.Invoke(action);
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        UnregisterAll();
        _src.Dispose();
    }
}

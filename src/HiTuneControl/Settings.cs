using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace HiTuneControl;

/// <summary>User settings, stored in %APPDATA%\HiTuneControl\settings.json.</summary>
public sealed class AppSettings
{
    public Dictionary<string, string> Hotkeys { get; set; } = new();
    public bool ShowOsd { get; set; } = true;

    static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HiTuneControl");
    static string FilePath => Path.Combine(Dir, "settings.json");

    public static AppSettings Defaults() => new()
    {
        Hotkeys = new Dictionary<string, string>
        {
            ["noise_cycle"] = "Ctrl + Alt + N",
            ["game"] = "Ctrl + Alt + G",
            ["eq_next"] = "Ctrl + Alt + E",
            ["panel"] = "Ctrl + Alt + H",
        },
    };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? Defaults();
        }
        catch
        {
            // corrupted file -> defaults
        }
        return Defaults();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("[HiTune] settings save failed: " + ex.Message);
        }
    }

    public Dictionary<string, Hotkey> ParsedHotkeys()
    {
        var d = new Dictionary<string, Hotkey>();
        foreach (var (action, text) in Hotkeys)
            if (Hotkey.Parse(text) is Hotkey h) d[action] = h;
        return d;
    }
}

public static class Labels
{
    public static readonly (string Id, string Name)[] HotkeyActions =
    {
        ("panel", "Показати / сховати панель"),
        ("noise_cycle", "Наступний режим шуму"),
        ("noise_anc", "Шумозаглушення"),
        ("noise_trans", "Прозорість"),
        ("noise_off", "Вимкнути керування шумом"),
        ("game", "Ігровий режим"),
        ("spatial", "Просторовий звук"),
        ("eq_next", "Наступний пресет EQ"),
    };

    /// <summary>EQ presets in the order shown in the UI.</summary>
    public static readonly int[] EqOrder = { 0, 6, 7, 3, 5, 1, 2, 4 };

    public static string Eq(int v) => v switch
    {
        0 => "Стандарт",
        1 => "Джаз",
        2 => "Електро",
        3 => "Поп",
        4 => "Класика",
        5 => "Рок",
        6 => "Бас+",
        7 => "Високі+",
        _ => "—",
    };

    public static string NoiseMode(int mode) => mode switch
    {
        0 => "Керування шумом вимкнено",
        1 => "Шумозаглушення",
        2 => "Прозорість",
        _ => "—",
    };

    public static string NoiseGlyph(int mode) => mode switch
    {
        0 => "",
        2 => "",
        _ => "",
    };
}

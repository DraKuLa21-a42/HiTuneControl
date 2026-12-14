using System;
using Microsoft.Win32;

namespace HiTuneControl;

static class Autostart
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ValueName = "HiTuneControl";

    public static bool IsEnabled
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue(ValueName) is string;
        }
    }

    public static void Set(bool enabled)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled)
            k.SetValue(ValueName, $"\"{Environment.ProcessPath}\" --tray");
        else
            k.DeleteValue(ValueName, false);
    }
}

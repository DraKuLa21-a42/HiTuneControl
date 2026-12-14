using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows;
using WinForms = System.Windows.Forms;

namespace HiTuneControl;

public partial class App : Application
{
    Mutex? _mutex;
    EarbudsClient? _client;
    MainWindow? _window;
    WinForms.NotifyIcon? _tray;
    WinForms.ToolStripMenuItem? _miOff, _miAnc, _miTrans, _miStatus;
    readonly CancellationTokenSource _cts = new();
    OsdWindow? _osd;

    public AppSettings Settings { get; private set; } = new();
    public HotkeyManager? Hotkeys { get; private set; }
    public HashSet<string> FailedHotkeys { get; private set; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _mutex = new Mutex(true, "HiTuneControl.SingleInstance", out bool first);
        if (!first)
        {
            Shutdown();
            return;
        }

        Settings = AppSettings.Load();
        _client = new EarbudsClient("H6");

        Hotkeys = new HotkeyManager();
        Hotkeys.Pressed += OnHotkey;
        ApplyHotkeys();

        _window = new MainWindow(_client);
        CreateTray();

        _client.Changed += UpdateTray;
        _ = _client.RunAsync(_cts.Token);

        bool silent = Array.Exists(e.Args, a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
        if (!silent) _window.ShowFlyout();
    }

    void CreateTray()
    {
        var menu = new WinForms.ContextMenuStrip
        {
            Renderer = new WinForms.ToolStripProfessionalRenderer(new DarkMenuColors()),
            ShowImageMargin = false,
            BackColor = Color.FromArgb(0x2C, 0x2C, 0x31),
            ForeColor = Color.FromArgb(0xF2, 0xF2, 0xF4),
            Font = new Font("Segoe UI", 9.5f),
        };

        _miStatus = new WinForms.ToolStripMenuItem("HiTune H6 Pro") { Enabled = false };
        _miOff = new WinForms.ToolStripMenuItem("Вимкнено", null, (_, _) => SetMode(0));
        _miAnc = new WinForms.ToolStripMenuItem("Шумозаглушення", null, (_, _) => SetMode(1));
        _miTrans = new WinForms.ToolStripMenuItem("Прозорість", null, (_, _) => SetMode(2));

        menu.Items.Add(_miStatus);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(_miAnc);
        menu.Items.Add(_miTrans);
        menu.Items.Add(_miOff);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(new WinForms.ToolStripMenuItem("Відкрити", null, (_, _) => _window?.ShowFlyout()));
        menu.Items.Add(new WinForms.ToolStripMenuItem("Вийти", null, (_, _) => ExitApp()));

        foreach (WinForms.ToolStripItem item in menu.Items)
            item.ForeColor = Color.FromArgb(0xF2, 0xF2, 0xF4);

        _tray = new WinForms.NotifyIcon
        {
            Icon = LoadTrayIcon(),
            Text = "HiTune Control",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.MouseClick += (_, a) =>
        {
            if (a.Button == WinForms.MouseButtons.Left) _window?.Toggle();
        };
    }

    static Icon LoadTrayIcon()
    {
        var info = GetResourceStream(new Uri("pack://application:,,,/app.ico"));
        if (info == null) return SystemIcons.Application;
        using var stream = info.Stream;
        return new Icon(stream, WinForms.SystemInformation.SmallIconSize);
    }

    public void ApplyHotkeys()
    {
        if (Hotkeys != null) FailedHotkeys = Hotkeys.Apply(Settings.ParsedHotkeys());
    }

    void Osd(string glyph, string text)
    {
        if (!Settings.ShowOsd) return;
        _osd ??= new OsdWindow();
        _osd.ShowMessage(glyph, text);
    }

    void OnHotkey(string action)
    {
        if (action == "panel")
        {
            _window?.Toggle();
            return;
        }
        if (_client == null) return;
        if (_client.Status != LinkStatus.Connected || !_client.State.HasInfo)
        {
            Osd("\uE7F6", "Навушники не підключені");
            return;
        }

        var s = _client.State;
        int mode = s.Anc < 0 ? 0 : s.Anc & 0x0F;
        switch (action)
        {
            case "noise_cycle":
            {
                int next = (mode + 1) % 3; // off -> ANC -> transparency -> off
                SetMode(next);
                Osd(Labels.NoiseGlyph(next), Labels.NoiseMode(next));
                break;
            }
            case "noise_anc": SetMode(1); Osd(Labels.NoiseGlyph(1), Labels.NoiseMode(1)); break;
            case "noise_trans": SetMode(2); Osd(Labels.NoiseGlyph(2), Labels.NoiseMode(2)); break;
            case "noise_off": SetMode(0); Osd(Labels.NoiseGlyph(0), Labels.NoiseMode(0)); break;
            case "game":
            {
                bool on = !s.Game;
                _client.SetGame(on);
                Osd("\uE7FC", on ? "Ігровий режим увімкнено" : "Ігровий режим вимкнено");
                break;
            }
            case "spatial":
            {
                bool on = !s.Spatial;
                _client.SetSpatial(on);
                Osd("\uE7F6", on ? "Просторовий звук увімкнено" : "Просторовий звук вимкнено");
                break;
            }
            case "eq_next":
            {
                int idx = Array.IndexOf(Labels.EqOrder, s.Eq);
                int next = Labels.EqOrder[(idx + 1) % Labels.EqOrder.Length];
                _client.SetEq(next);
                Osd("\uE9E9", "Еквалайзер: " + Labels.Eq(next));
                break;
            }
        }
    }

    void SetMode(int mode)
    {
        if (_client == null || _client.Status != LinkStatus.Connected) return;
        int lvl = _client.State.Anc < 0 ? 0xA : (_client.State.Anc >> 4) & 0x0F;
        if (lvl < 0xA || lvl > 0xD) lvl = 0xA;
        _client.SetAnc((lvl << 4) | mode);
    }

    void UpdateTray()
    {
        if (_tray == null || _client == null) return;
        var s = _client.State;
        bool ready = _client.Status == LinkStatus.Connected && s.HasInfo;

        string text;
        if (ready)
        {
            text = $"H6 Pro · Л {Pct(s.BatteryLeft)} · П {Pct(s.BatteryRight)}";
            if (s.BatteryCase is >= 0 and <= 100) text += $" · Кейс {s.BatteryCase}%";
        }
        else
        {
            text = "HiTune Control · не підключено";
        }
        _tray.Text = text.Length > 63 ? text[..63] : text;

        int mode = s.Anc < 0 ? -1 : s.Anc & 0x0F;
        if (_miStatus != null) _miStatus.Text = ready ? text : "Навушники не підключені";
        if (_miOff != null) { _miOff.Text = Mark(mode == 0) + "Вимкнено"; _miOff.Enabled = ready; }
        if (_miAnc != null) { _miAnc.Text = Mark(mode == 1) + "Шумозаглушення"; _miAnc.Enabled = ready; }
        if (_miTrans != null) { _miTrans.Text = Mark(mode == 2) + "Прозорість"; _miTrans.Enabled = ready; }
    }

    static string Pct(int v) => v is >= 0 and <= 100 ? $"{v}%" : "—";
    static string Mark(bool on) => on ? "●  " : "     ";

    public void ExitApp()
    {
        _cts.Cancel();
        Hotkeys?.Dispose();
        if (_tray != null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _mutex?.Dispose();
        base.OnExit(e);
    }
}

sealed class DarkMenuColors : WinForms.ProfessionalColorTable
{
    static readonly Color Bg = Color.FromArgb(0x2C, 0x2C, 0x31);
    static readonly Color Hover = Color.FromArgb(0x3C, 0x3C, 0x42);
    static readonly Color Line = Color.FromArgb(0x44, 0x44, 0x4A);

    public override Color ToolStripDropDownBackground => Bg;
    public override Color MenuBorder => Line;
    public override Color MenuItemBorder => Hover;
    public override Color MenuItemSelected => Hover;
    public override Color MenuItemSelectedGradientBegin => Hover;
    public override Color MenuItemSelectedGradientEnd => Hover;
    public override Color ImageMarginGradientBegin => Bg;
    public override Color ImageMarginGradientMiddle => Bg;
    public override Color ImageMarginGradientEnd => Bg;
    public override Color SeparatorDark => Line;
    public override Color SeparatorLight => Bg;
}

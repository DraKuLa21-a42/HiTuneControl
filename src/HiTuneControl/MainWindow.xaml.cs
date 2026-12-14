using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace HiTuneControl;

public sealed record Choice(int Code, string Name)
{
    public override string ToString() => Name;
}

public partial class MainWindow : Window
{
    static readonly Choice[] Actions =
    {
        new(0, "Немає дії"),
        new(1, "Пауза / відтворення"),
        new(4, "Наступний трек"),
        new(5, "Попередній трек"),
        new(2, "Гучність +"),
        new(3, "Гучність −"),
        new(6, "Голосовий асистент"),
        new(8, "Керування шумом"),
        new(7, "Ігровий режим"),
        new(11, "Просторовий звук"),
        new(9, "Відповісти / завершити дзвінок"),
    };

    static readonly Choice[] WearModes =
    {
        new(1, "Пауза й відновлення"),
        new(2, "Лише пауза"),
        new(0, "Вимкнено"),
    };

    static readonly Choice[] PromptTypes =
    {
        new(0, "Англійська"),
        new(1, "Китайська"),
        new(2, "Лише сигнали"),
    };

    readonly EarbudsClient _c;
    readonly ComboBox[] _gestures;
    readonly DispatcherTimer _volTimer;
    bool _updating;
    DateTime _lastHidden = DateTime.MinValue;
    Button? _capturing;
    readonly System.Collections.Generic.Dictionary<string, Button> _hotkeyButtons = new();

    static App A => (App)Application.Current;

    public MainWindow(EarbudsClient client)
    {
        InitializeComponent();
        _c = client;
        _gestures = new[] { G0, G1, G2, G3 };

        foreach (var g in _gestures) g.ItemsSource = Actions;
        WearCombo.ItemsSource = WearModes;
        PromptCombo.ItemsSource = PromptTypes;

        _volTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _volTimer.Tick += (_, _) =>
        {
            _volTimer.Stop();
            _c.SetPromptVolume((int)VolSlider.Value);
        };

        BuildHotkeyRows();

        _c.Changed += Refresh;
        Refresh();
    }

    // ================================================================ show / hide

    public void Toggle()
    {
        if (IsVisible) HideFlyout();
        else if ((DateTime.Now - _lastHidden).TotalMilliseconds > 400) ShowFlyout();
    }

    public void ShowFlyout()
    {
        var wa = SystemParameters.WorkArea;
        MaxHeight = wa.Height - 8;
        Show();
        UpdateLayout();
        PlaceNearTray();
        Activate();

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        Root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
        RootShift.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(24, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });

        if (_c.Status == LinkStatus.Connected) _ = _c.RequestRefreshAsync();
    }

    public void HideFlyout()
    {
        CancelCapture();
        if (!IsVisible) return;
        _lastHidden = DateTime.Now;
        Hide();
    }

    void PlaceNearTray()
    {
        var wa = SystemParameters.WorkArea;
        Left = wa.Right - ActualWidth + 2;
        Top = wa.Bottom - ActualHeight + 2;
    }

    void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (IsVisible) PlaceNearTray();
    }

    void Window_Deactivated(object? sender, EventArgs e) => HideFlyout();

    void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) HideFlyout();
    }

    void Hide_Click(object sender, RoutedEventArgs e) => HideFlyout();

    void Refresh_Click(object sender, RoutedEventArgs e) => _ = _c.RequestRefreshAsync();

    void Exit_Click(object sender, RoutedEventArgs e) => ((App)Application.Current).ExitApp();

    // ================================================================ state -> UI

    void Refresh()
    {
        _updating = true;
        try
        {
            var s = _c.State;
            DeviceTitle.Text = _c.DeviceName ?? "UGREEN HiTune H6 Pro";

            bool online = _c.Status == LinkStatus.Connected;
            StatusText.Text = _c.Status switch
            {
                LinkStatus.Connected => s.HasInfo ? "Підключено" : "Читаю стан…",
                LinkStatus.Connecting => "Підключення…",
                LinkStatus.NotConnected => "Не підключено",
                _ => "Пошук навушників…",
            };
            StatusDot.Fill = (Brush)FindResource(online ? "Accent" : "FgDim");

            bool ready = online && s.HasInfo;
            OfflineCard.Visibility = ready ? Visibility.Collapsed : Visibility.Visible;
            OfflineTitle.Text = _c.Status switch
            {
                LinkStatus.Searching => "Навушники не знайдено",
                LinkStatus.Connected or LinkStatus.Connecting => "Підключення…",
                _ => "Навушники не підключені",
            };
            OfflineText.Text = _c.Status == LinkStatus.Searching
                ? "Спаріть HiTune H6 Pro з комп'ютером у налаштуваннях Bluetooth Windows."
                : "Дістаньте навушники з кейса й переконайтеся, що вони підключені до цього комп'ютера. Програма під'єднається автоматично.";
            Controls.IsEnabled = ready;
            Controls.Opacity = ready ? 1.0 : 0.45;

            SetBattery(BatL, BarL, s.BatteryLeft);
            SetBattery(BatR, BarR, s.BatteryRight);
            SetBattery(BatC, BarC, s.BatteryCase);

            int mode = s.Anc < 0 ? -1 : s.Anc & 0x0F;
            int lvl = s.Anc < 0 ? -1 : (s.Anc >> 4) & 0x0F;
            AncOff.IsChecked = mode == 0;
            AncOn.IsChecked = mode == 1;
            AncTrans.IsChecked = mode == 2;
            AncLevelPanel.Visibility = mode == 1 ? Visibility.Visible : Visibility.Collapsed;
            LvlDeep.IsChecked = lvl == 0xA;
            LvlMed.IsChecked = lvl == 0xB;
            LvlLight.IsChecked = lvl == 0xC;
            LvlAuto.IsChecked = lvl == 0xD;

            foreach (var rb in EqGrid.Children.OfType<RadioButton>())
                rb.IsChecked = TagInt(rb) == s.Eq;

            GameSw.IsChecked = s.Game;
            SpatialSw.IsChecked = s.Spatial;
            LdacSw.IsChecked = s.Ldac;
            DualSw.IsChecked = s.Dual;
            WearCombo.SelectedValue = s.Wear;

            int side = SideR.IsChecked == true ? 4 : 0;
            for (int i = 0; i < 4; i++)
                _gestures[i].SelectedValue = (int)s.Buttons[side + i];

            PromptCombo.SelectedValue = s.PromptType;
            if (s.PromptVolume >= 0 && !_volTimer.IsEnabled)
            {
                VolSlider.Value = s.PromptVolume;
                VolText.Text = s.PromptVolume.ToString();
            }

            FindL.IsChecked = s.FindLeft;
            FindR.IsChecked = s.FindRight;

            FwText.Text = s.Firmware ?? "—";
            CodecText.Text = s.Codec ?? "—";
            var phones = new[] { s.Phone1, s.Phone2 }.Where(p => !string.IsNullOrWhiteSpace(p)).ToArray();
            PhonesText.Text = phones.Length > 0 ? string.Join(", ", phones) : "—";

            AutoSw.IsChecked = Autostart.IsEnabled;
            OsdSw.IsChecked = A.Settings.ShowOsd;
        }
        finally
        {
            _updating = false;
        }
    }

    void SetBattery(TextBlock text, ProgressBar bar, int v)
    {
        bool known = v is >= 0 and <= 100;
        text.Text = known ? $"{v}%" : "—";
        bar.Value = known ? v : 0;
        bar.Foreground = (Brush)FindResource(!known ? "FgDim" : v <= 15 ? "Danger" : v <= 30 ? "Warn" : "Accent");
    }

    static int TagInt(FrameworkElement fe) => int.Parse((string)fe.Tag);

    // ================================================================ UI -> earbuds

    void Anc_Click(object sender, RoutedEventArgs e)
    {
        int mode = TagInt((FrameworkElement)sender);
        int lvl = _c.State.Anc < 0 ? 0xA : (_c.State.Anc >> 4) & 0x0F;
        if (lvl < 0xA || lvl > 0xD) lvl = 0xA;
        _c.SetAnc((lvl << 4) | mode);
    }

    void Level_Click(object sender, RoutedEventArgs e)
    {
        int lvl = TagInt((FrameworkElement)sender);
        _c.SetAnc((lvl << 4) | 1);
    }

    void Eq_Click(object sender, RoutedEventArgs e) => _c.SetEq(TagInt((FrameworkElement)sender));

    void Switch_Click(object sender, RoutedEventArgs e)
    {
        var cb = (CheckBox)sender;
        bool on = cb.IsChecked == true;
        if (cb == GameSw) _c.SetGame(on);
        else if (cb == SpatialSw) _c.SetSpatial(on);
        else if (cb == LdacSw) _c.SetLdac(on);
        else if (cb == DualSw) _c.SetDual(on);
    }

    void Wear_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || WearCombo.SelectedValue is not int v) return;
        _c.SetWear(v);
    }

    void Side_Click(object sender, RoutedEventArgs e) => Refresh();

    void Gesture_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_updating) return;
        var cb = (ComboBox)sender;
        if (cb.SelectedValue is not int action) return;
        int side = SideR.IsChecked == true ? 4 : 0;
        _c.SetButton(side + TagInt(cb), action);
    }

    void Prompt_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || PromptCombo.SelectedValue is not int v) return;
        _c.SetPromptType(v);
    }

    void Vol_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (VolText != null) VolText.Text = ((int)e.NewValue).ToString();
        if (_updating || _volTimer == null) return;
        _volTimer.Stop();
        _volTimer.Start();
    }

    void Find_Click(object sender, RoutedEventArgs e)
    {
        var tb = (ToggleButton)sender;
        _c.Find(tb == FindL, tb.IsChecked == true);
    }

    void Autostart_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Autostart.Set(AutoSw.IsChecked == true);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "HiTune Control");
        }
        Refresh();
    }

    // ================================================================ hotkeys

    void BuildHotkeyRows()
    {
        HotkeyList.Children.Clear();
        _hotkeyButtons.Clear();
        foreach (var (id, name) in Labels.HotkeyActions)
        {
            var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(168) });

            var label = new TextBlock { Text = name, Style = (Style)FindResource("Body"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 8, 0) };
            var box = new Button
            {
                Tag = id,
                Style = (Style)FindResource("Pill"),
                Margin = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            box.Click += HotkeyBox_Click;
            Grid.SetColumn(box, 1);

            row.Children.Add(label);
            row.Children.Add(box);
            HotkeyList.Children.Add(row);
            _hotkeyButtons[id] = box;
        }
        RefreshHotkeys();
    }

    void RefreshHotkeys()
    {
        foreach (var (id, box) in _hotkeyButtons)
        {
            if (box == _capturing) continue;
            bool has = A.Settings.Hotkeys.TryGetValue(id, out var text) && !string.IsNullOrWhiteSpace(text);
            bool failed = A.FailedHotkeys.Contains(id);
            box.Content = !has ? "Не призначено" : failed ? text + "  ⚠" : text;
            box.Foreground = (Brush)FindResource(!has ? "FgDim" : failed ? "Warn" : "Fg");
            box.ToolTip = failed ? "Комбінацію вже зайняла інша програма або Windows" : null;
        }
    }

    void HotkeyBox_Click(object sender, RoutedEventArgs e)
    {
        var box = (Button)sender;
        if (_capturing == box) { CancelCapture(); return; }
        CancelCapture();
        _capturing = box;
        A.Hotkeys?.UnregisterAll(); // so the combo being pressed reaches us
        box.Content = "Натисніть комбінацію…";
        box.Foreground = (Brush)FindResource("Accent");
        box.Focus();
    }

    void CancelCapture()
    {
        if (_capturing == null) return;
        _capturing = null;
        A.ApplyHotkeys();
        RefreshHotkeys();
    }

    void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_capturing == null) return;
        e.Handled = true;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        string id = (string)_capturing.Tag;

        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            _capturing.Content = Hotkey.ModifiersText(mods) + "…";
            return;
        }
        if (key == Key.Escape && mods == ModifierKeys.None)
        {
            CancelCapture();
            return;
        }
        if ((key == Key.Back || key == Key.Delete) && mods == ModifierKeys.None)
        {
            A.Settings.Hotkeys.Remove(id);
            FinishCapture();
            return;
        }

        bool isFKey = key >= Key.F1 && key <= Key.F24;
        if ((mods & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) == 0 && !isFKey)
        {
            _capturing.Content = "Додайте Ctrl, Alt або Win";
            return;
        }

        string combo = new Hotkey(mods, key).ToString();
        // one combo -> one action
        foreach (var other in A.Settings.Hotkeys.Where(kv => kv.Key != id && kv.Value == combo).Select(kv => kv.Key).ToList())
            A.Settings.Hotkeys.Remove(other);
        A.Settings.Hotkeys[id] = combo;
        FinishCapture();
    }

    void FinishCapture()
    {
        _capturing = null;
        A.Settings.Save();
        A.ApplyHotkeys();
        RefreshHotkeys();
    }

    void Osd_Click(object sender, RoutedEventArgs e)
    {
        A.Settings.ShowOsd = OsdSw.IsChecked == true;
        A.Settings.Save();
    }
}

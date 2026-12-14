using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace HiTuneControl;

/// <summary>Small non-activating, click-through on-screen notification shown above the taskbar.</summary>
public sealed class OsdWindow : Window
{
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
    const int GWL_EXSTYLE = -20;
    const int WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;

    readonly TextBlock _icon;
    readonly TextBlock _text;
    readonly DispatcherTimer _timer;
    int _generation;

    public OsdWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        UseLayoutRounding = true;

        var app = Application.Current;
        _icon = new TextBlock
        {
            FontFamily = (FontFamily)app.FindResource("IconFont"),
            FontSize = 18,
            Foreground = (Brush)app.FindResource("Accent"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0),
        };
        _text = new TextBlock
        {
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)app.FindResource("Fg"),
            VerticalAlignment = VerticalAlignment.Center,
        };

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(_icon);
        row.Children.Add(_text);

        var shadow = new Border
        {
            CornerRadius = new CornerRadius(22),
            Background = (Brush)app.FindResource("WindowBg"),
            Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 2, Opacity = 0.5, Color = Colors.Black },
        };
        var card = new Border
        {
            CornerRadius = new CornerRadius(22),
            Background = (Brush)app.FindResource("WindowBg"),
            BorderBrush = (Brush)app.FindResource("Stroke"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(18, 11, 22, 11),
            Child = row,
        };
        var root = new Grid { Margin = new Thickness(16) };
        root.Children.Add(shadow);
        root.Children.Add(card);
        Content = root;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1400) };
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            FadeOut();
        };

        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            SetWindowLong(h, GWL_EXSTYLE, GetWindowLong(h, GWL_EXSTYLE) | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT);
        };
    }

    public void ShowMessage(string glyph, string text)
    {
        _generation++;
        _icon.Text = glyph;
        _text.Text = text;

        BeginAnimation(OpacityProperty, null);
        Opacity = 1;
        if (!IsVisible) Show();
        UpdateLayout();

        var wa = SystemParameters.WorkArea;
        Left = wa.Left + (wa.Width - ActualWidth) / 2;
        Top = wa.Bottom - ActualHeight - 36;

        _timer.Stop();
        _timer.Start();
    }

    void FadeOut()
    {
        int gen = _generation;
        var a = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(250));
        a.Completed += (_, _) =>
        {
            if (gen == _generation) Hide();
        };
        BeginAnimation(OpacityProperty, a);
    }
}

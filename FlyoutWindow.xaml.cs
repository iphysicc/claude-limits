using System.Globalization;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;
using WinRT.Interop;
using static ClaudeLimits.Native;

namespace ClaudeLimits;

public sealed partial class FlyoutWindow : Window
{
    const double WidthDip = 400, GapDip = 12;
    readonly IntPtr _hwnd;
    bool _armed, _showing;

    public DateTime LastHidden { get; private set; }
    public bool IsOpen => AppWindow.IsVisible;
    public event Action? RefreshRequested;
    public event Action<bool>? OpenChanged;

    public FlyoutWindow()
    {
        InitializeComponent();
        _hwnd = WindowNative.GetWindowHandle(this);
        Title = Strings.Get("AppName");
        SeeAllText.Text = Strings.Get("SeeAll");
        ToolTipService.SetToolTip(RefreshButton, Strings.Get("Refresh"));

        SystemBackdrop = new DesktopAcrylicBackdrop();
        var p = OverlappedPresenter.Create();
        p.IsResizable = false; p.IsMaximizable = false; p.IsMinimizable = false; p.IsAlwaysOnTop = true;
        p.SetBorderAndTitleBar(true, false);
        AppWindow.SetPresenter(p);
        AppWindow.IsShownInSwitchers = false;
        int round = DWMWCP_ROUND;
        DwmSetWindowAttribute(_hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));

        // Light dismiss: close when focus leaves, but only after the flyout actually had focus,
        // so a show that Windows refused to bring forward doesn't vanish on the spot.
        Activated += (_, e) =>
        {
            if (_showing) return;
            if (e.WindowActivationState != WindowActivationState.Deactivated) _armed = true;
            else if (_armed && IsOpen) Hide();
        };
        AppWindow.Closing += (_, e) => { e.Cancel = true; Hide(); };
    }

    public void Hide()
    {
        AppWindow.Hide();
        LastHidden = DateTime.UtcNow;
        OpenChanged?.Invoke(false);
    }

    /// <summary>Opens above the taskbar, centered on the anchor (the tray icon), sliding up like the shell's own flyouts.</summary>
    public void ShowAt(RECT? anchor)
    {
        POINT pt;
        if (anchor is RECT r) pt = new POINT { X = (r.Left + r.Right) / 2, Y = (r.Top + r.Bottom) / 2 };
        else GetCursorPos(out pt);

        var mon = MonitorFromPoint(pt, 2 /* nearest */);
        var mi = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(mon, ref mi);
        GetDpiForMonitor(mon, 0, out var dpi, out _);
        double scale = dpi / 96.0;

        Root.Measure(new Size(WidthDip, double.PositiveInfinity));
        int w = (int)Math.Ceiling(WidthDip * scale);
        int h = (int)Math.Ceiling(Root.DesiredSize.Height * scale);
        int gap = (int)(GapDip * scale);
        var work = mi.rcWork;

        int x = Math.Clamp(pt.X - w / 2, work.Left + gap, work.Right - w - gap);
        bool taskbarTop = work.Top > mi.rcMonitor.Top;
        int y = taskbarTop ? work.Top + gap : work.Bottom - h - gap;

        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(x, y, w, h));
        _armed = false;
        _showing = true;   // activation churn while we take the foreground must not dismiss us
        AppWindow.Show();
        TakeForeground();
        Activate();
        _showing = false;
        _armed = GetForegroundWindow() == _hwnd;
        SeeAll.Focus(FocusState.Pointer); // keyboard works, without a focus rectangle on open
        OpenChanged?.Invoke(IsOpen);
        PlayOpen(taskbarTop ? -24 : 24);
    }

    /// <summary>
    /// The button never takes focus, so the foreground still belongs to another app and Windows may
    /// refuse SetForegroundWindow. Sharing that app's input queue for the call lifts the lock.
    /// </summary>
    void TakeForeground()
    {
        var fg = GetForegroundWindow();
        uint fgThread = fg == IntPtr.Zero ? 0 : GetWindowThreadProcessId(fg, out _);
        uint me = GetCurrentThreadId();
        bool attached = fgThread != 0 && fgThread != me && AttachThreadInput(me, fgThread, true);
        SetForegroundWindow(_hwnd);
        BringWindowToTop(_hwnd);
        if (attached) AttachThreadInput(me, fgThread, false);
    }

    void PlayOpen(double from)
    {
        var ease = new KeySpline { ControlPoint1 = new Point(0.1, 0.9), ControlPoint2 = new Point(0.2, 1.0) };
        var slide = new DoubleAnimationUsingKeyFrames();
        slide.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.Zero, Value = from });
        slide.KeyFrames.Add(new SplineDoubleKeyFrame { KeyTime = TimeSpan.FromMilliseconds(267), Value = 0, KeySpline = ease });
        Storyboard.SetTarget(slide, Slide);
        Storyboard.SetTargetProperty(slide, "Y");

        var fade = new DoubleAnimation { From = 0, To = 1, Duration = TimeSpan.FromMilliseconds(167) };
        Storyboard.SetTarget(fade, Root);
        Storyboard.SetTargetProperty(fade, "Opacity");

        var sb = new Storyboard();
        sb.Children.Add(slide); sb.Children.Add(fade);
        sb.Begin();
    }

    public void Render(UsageSnapshot? data, UsageError error, bool loading)
    {
        Title_Set(data?.Plan);
        Rows.Children.Clear();
        if (data is not null)
            foreach (var row in data.Rows) Rows.Children.Add(BuildRow(row));

        Status.Text = (loading, error, data) switch
        {
            (true, _, null) => Strings.Get("Loading"),
            (_, UsageError.NotSignedIn, _) => Strings.Get("NotSignedIn"),
            (_, UsageError.SignInExpired, _) => Strings.Get("Expired"),
            (_, UsageError.RateLimited, null) => Strings.Get("RateLimitedNoData"),
            (_, UsageError.RateLimited, _) => Strings.F("RateLimited", data!.FetchedAt.ToLocalTime().ToString("t", Strings.Culture)),
            (_, UsageError.Network, null) => Strings.Get("Offline"),
            (_, UsageError.Network, _) => Strings.F("Stale", data!.FetchedAt.ToLocalTime().ToString("t", Strings.Culture)),
            (true, _, _) => Strings.Get("Refreshing"),
            _ => Strings.F("Updated", data!.FetchedAt.ToLocalTime().ToString("t", Strings.Culture)),
        };
        Rows.Visibility = Rows.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        RefreshButton.IsEnabled = !loading;
        if (IsOpen) Resize();
    }

    void Resize()
    {
        double scale = GetDpiForWindow(_hwnd) / 96.0;
        Root.Measure(new Size(WidthDip, double.PositiveInfinity));
        var pos = AppWindow.Position; var size = AppWindow.Size;
        int h = (int)Math.Ceiling(Root.DesiredSize.Height * scale);
        if (h == size.Height) return;
        // Keep the edge that faces the taskbar where it is.
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(pos.X, pos.Y + size.Height - h, size.Width, h));
    }

    void Title_Set(string? plan)
    {
        var name = string.IsNullOrEmpty(plan) ? null : char.ToUpper(plan[0], Strings.Culture) + plan[1..];
        HeaderText.Text = name is null ? Strings.Get("Title") : Strings.F("TitlePlan", name);
    }

    static FrameworkElement BuildRow(LimitRow row)
    {
        var secondary = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"];
        var head = new Grid { Margin = new Thickness(0, 0, 0, 8), ColumnSpacing = 12 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(new TextBlock { Text = row.Label, FontSize = 15, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(right, 1);
        if (row.ResetsAt is DateTimeOffset at)
            right.Children.Add(new TextBlock { Text = Strings.Reset(at), FontSize = 14, Foreground = secondary });
        right.Children.Add(new TextBlock { Text = Strings.Percent(row.Percent), FontSize = 14, Foreground = secondary, MinWidth = 30, TextAlignment = TextAlignment.Right });
        head.Children.Add(right);

        var fill = row.Level switch
        {
            2 => new SolidColorBrush(ColorHelper.FromArgb(255, 232, 72, 72)),
            1 => new SolidColorBrush(ColorHelper.FromArgb(255, 240, 160, 40)),
            _ => new SolidColorBrush(ColorHelper.FromArgb(255, 56, 132, 255)),
        };
        double p = row.Percent <= 0 ? 0 : Math.Clamp(Math.Max(row.Percent, 1.5), 0, 100);
        var bar = new Grid { Height = 5, CornerRadius = new CornerRadius(2.5), Background = (Brush)Application.Current.Resources["ControlStrongStrokeColorDisabledBrush"] };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(p, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100 - p, GridUnitType.Star) });
        if (p > 0) bar.Children.Add(new Border { Background = fill, CornerRadius = new CornerRadius(2.5) });

        var panel = new StackPanel();
        panel.Children.Add(head);
        panel.Children.Add(bar);
        return panel;
    }


    void SeeAll_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        _ = Windows.System.Launcher.LaunchUriAsync(new Uri("https://claude.ai/settings/usage"));
    }

    void Refresh_Click(object sender, RoutedEventArgs e) => RefreshRequested?.Invoke();

    void Root_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape) Hide();
        else if (e.Key == Windows.System.VirtualKey.F5) RefreshRequested?.Invoke();
    }
}

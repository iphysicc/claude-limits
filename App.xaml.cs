using System.Globalization;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Win32;
using static ClaudeLimits.Native;

namespace ClaudeLimits;

public partial class App : Application
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "ClaudeLimits";
    static Mutex? _single;
    static EventWaitHandle? _show;
    readonly UsageClient _client = new();
    TaskbarButton? _tray;
    FlyoutWindow? _flyout;
    DispatcherQueueTimer? _timer;
    UsageSnapshot? _data;
    UsageError _error;
    bool _loading;

    public App()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log(e.ExceptionObject);
        UnhandledException += (_, e) => Log(e.Exception);
        InitializeComponent();
        DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
    }

    internal static void Log(object what)
    {
        try { File.AppendAllText(Path.Combine(Cache.Dir, "crash.log"), $"{DateTime.Now:s} {what}{Environment.NewLine}"); }
        catch (IOException) { }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // Launching again (Start menu, a double-click on the exe) opens the running one's flyout.
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ClaudeLimitsShow");
        _single = new Mutex(true, @"Local\ClaudeLimitsTray", out var first);
        if (!first) { _show.Set(); Exit(); return; }
        var ui = DispatcherQueue.GetForCurrentThread();
        ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => ui.TryEnqueue(Open), null, -1, false);

        try { SetPreferredAppMode(1 /* AllowDark: follow the system theme */); FlushMenuThemes(); } catch (EntryPointNotFoundException) { }
        var argv = Environment.GetCommandLineArgs();
        var lang = Array.IndexOf(argv, "--lang");
        if (lang >= 0 && lang + 1 < argv.Length) Strings.Override(argv[lang + 1]);

        // The button first: it is cheap, and it is what the user sees appear on the taskbar.
        _tray = new TaskbarButton();
        _flyout = new FlyoutWindow();
        _flyout.RefreshRequested += () => _ = RefreshAsync(manual: true);
        _flyout.OpenChanged += open => { _tray!.Active = open; _tray.Repaint(); };
        _tray.Clicked += Toggle;
        _tray.MenuRequested += ShowMenu;

        // First run: a taskbar widget is expected to come back after a restart.
        using (var k = Registry.CurrentUser.CreateSubKey(@"Software\ClaudeLimits"))
            if (k.GetValue("Initialized") is null) { StartsWithWindows = true; k.SetValue("Initialized", 1); }
        // Moved the folder? Keep autostart on, pointing at where we run now.
        using (var run = Registry.CurrentUser.OpenSubKey(RunKey))
            if (run?.GetValue(RunName) is string s && !s.Contains(Environment.ProcessPath!, StringComparison.OrdinalIgnoreCase))
                StartsWithWindows = true;
        StartMenu.Ensure();

        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromMinutes(5);
        _timer.Tick += (_, _) => _ = RefreshAsync();
        _timer.Start();
        _data = Cache.Load();
        UpdateTray();
        _ = RefreshAsync();
    }

    void Toggle()
    {
        if (_flyout!.IsOpen) { _flyout.Hide(); return; }
        // This very click deactivated (and so hid) the flyout a moment ago: leave it closed.
        if ((DateTime.UtcNow - _flyout.LastHidden).TotalMilliseconds < 300) return;
        Open();
    }

    void Open()
    {
        if (_flyout is null || _flyout.IsOpen) return;
        _flyout.Render(_data, _error, _loading);
        _flyout.ShowAt(_tray!.Rect);
        _ = RefreshAsync();
    }

    /// <summary>
    /// Asks for fresh numbers unless the last answer is under a minute old (manual refresh skips
    /// that) or the server asked us to back off.
    /// </summary>
    async Task RefreshAsync(bool manual = false)
    {
        if (_loading) return;
        var now = DateTimeOffset.Now;
        if (now < _client.RetryAt) { _flyout!.Render(_data, _error, false); return; }
        if (!manual && _data is not null && _error == UsageError.None && now - _data.FetchedAt < TimeSpan.FromSeconds(60)) return;
        _loading = true;
        _flyout!.Render(_data, _error, true);
        var (data, error) = await _client.FetchAsync();
        _loading = false;
        _error = error;
        if (data is not null) { _data = data; Cache.Save(data); }
        else if (error is UsageError.NotSignedIn or UsageError.SignInExpired) _data = null; // stale numbers survive network trouble only
        _flyout.Render(_data, _error, false);
        UpdateTray();
    }

    void UpdateTray()
    {
        if (_data is null)
        {
            _tray!.Update(null, 0, _error switch
            {
                UsageError.NotSignedIn => Strings.Get("AppName") + " · " + Strings.Get("TipNotSignedIn"),
                UsageError.SignInExpired => Strings.Get("AppName") + " · " + Strings.Get("TipExpired"),
                UsageError.RateLimited => Strings.Get("AppName") + " · " + Strings.Get("TipRateLimited"),
                _ => Strings.Get("AppName") + " · " + Strings.Get("TipOffline"),
            });
            return;
        }
        string Short(LimitRow r) => r.ShortLabel + " " + Strings.Percent(r.Percent);
        var top = _data.Rows.OrderByDescending(r => r.Percent).FirstOrDefault();
        var worst = _data.Rows.Select(r => r.Level).DefaultIfEmpty(0).Max();
        _tray!.Update(top?.Percent, worst, "Claude · " + string.Join(" · ", _data.Rows.Select(Short)));
    }

    void ShowMenu(int x, int y)
    {
        const int Refresh = 1, Open = 2, Startup = 3, Quit = 4;
        var m = CreatePopupMenu();
        AppendMenu(m, MF_STRING, Refresh, Strings.Get("Refresh"));
        AppendMenu(m, MF_STRING, Open, Strings.Get("OpenWeb"));
        AppendMenu(m, MF_SEPARATOR, 0, null);
        AppendMenu(m, MF_STRING | (StartsWithWindows ? MF_CHECKED : 0), Startup, Strings.Get("Startup"));
        AppendMenu(m, MF_SEPARATOR, 0, null);
        AppendMenu(m, MF_STRING, Quit, Strings.Get("Quit"));
        SetForegroundWindow(_tray!.Handle);
        // Like the shell's own taskbar menus: bottom edge on the taskbar's top edge.
        var cmd = TrackPopupMenuEx(m, TPM_RETURNCMD | TPM_RIGHTBUTTON | TPM_BOTTOMALIGN, x, _tray.Rect.Top, _tray.Handle, IntPtr.Zero);
        DestroyMenu(m);
        switch (cmd)
        {
            case Refresh: _ = RefreshAsync(manual: true); break;
            case Open: _ = Windows.System.Launcher.LaunchUriAsync(new Uri("https://claude.ai/settings/usage")); break;
            case Startup: StartsWithWindows = !StartsWithWindows; break;
            case Quit: _tray.Dispose(); Exit(); break;
        }
    }

    static bool StartsWithWindows
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue(RunName) is string s && s.Contains(Environment.ProcessPath!, StringComparison.OrdinalIgnoreCase);
        }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue(RunName, $"\"{Environment.ProcessPath}\"");
            else k.DeleteValue(RunName, false);
        }
    }
}

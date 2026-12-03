using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ClaudeLimits;

/// <summary>
/// A button that sits on the taskbar right before the "show hidden icons" chevron and looks like it:
/// same size, same rounded hover plate. It is a per-pixel-alpha layered window owned by Shell_TrayWnd,
/// so it stays above the taskbar; it never takes focus (WS_EX_NOACTIVATE), and it follows the tray
/// as it moves, hides with an auto-hidden taskbar and steps aside for full-screen apps.
/// </summary>
public sealed class TaskbarButton : IDisposable
{
    #region Win32
    const int WS_POPUP = unchecked((int)0x80000000);
    const int WS_EX_LAYERED = 0x80000, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOPMOST = 0x8;
    const int GWLP_HWNDPARENT = -8;
    const uint WM_MOUSEMOVE = 0x200, WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202, WM_RBUTTONUP = 0x205,
        WM_MOUSELEAVE = 0x2A3, WM_MOUSEACTIVATE = 0x21, WM_TIMER = 0x113, WM_SETCURSOR = 0x20;
    const int MA_NOACTIVATE = 3;
    const uint SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40, SWP_HIDEWINDOW = 0x80;
    static readonly IntPtr HWND_TOPMOST = new(-1);

    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential)] struct BLENDFUNCTION { public byte Op, Flags, Alpha, Format; }
    [StructLayout(LayoutKind.Sequential)] struct TRACKMOUSEEVENT { public int cbSize; public uint dwFlags; public IntPtr hwnd; public uint hover; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct TOOLINFO
    {
        public int cbSize; public uint uFlags; public IntPtr hwnd; public IntPtr uId; public Native.RECT rect;
        public IntPtr hinst; public string lpszText; public IntPtr lParam, lpReserved;
    }

    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr FindWindow(string cls, string? name);
    [DllImport("user32.dll")] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? name);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Native.RECT r);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int cy, uint f);
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dstDc, ref Native.POINT dst, ref SIZE size, IntPtr srcDc, ref Native.POINT src, int key, ref BLENDFUNCTION b, int flags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("user32.dll")] static extern bool TrackMouseEvent(ref TRACKMOUSEEVENT e);
    [DllImport("user32.dll")] static extern IntPtr SetTimer(IntPtr h, IntPtr id, uint ms, IntPtr fn);
    [DllImport("user32.dll")] static extern bool KillTimer(IntPtr h, IntPtr id);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, ref TOOLINFO l);
    [DllImport("user32.dll")] static extern IntPtr LoadCursor(IntPtr inst, IntPtr id);
    [DllImport("user32.dll")] static extern IntPtr SetCursor(IntPtr c);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
    #endregion

    readonly Native.WndProc _proc;
    readonly Microsoft.UI.Dispatching.DispatcherQueue _ui = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
    IntPtr _hwnd, _tip, _owner;
    bool _disposed;
    Native.RECT _rect;
    bool _visible, _hover, _pressed, _tracking;
    int? _percent;
    int _level;
    string _tipText = "";

    public bool Active { get; set; }   // flyout open: keep the plate lit, like the chevron does
    public event Action? Clicked;
    public event Action<int, int>? MenuRequested;
    public IntPtr Handle => _hwnd;
    public Native.RECT Rect => _rect;

    public TaskbarButton()
    {
        _proc = WndProc;
        var cls = new Native.WNDCLASS { lpfnWndProc = _proc, hInstance = Native.GetModuleHandle(IntPtr.Zero), lpszClassName = "ClaudeLimitsTaskbarButton" };
        Native.RegisterClass(ref cls);
        SystemEvents.UserPreferenceChanged += (_, _) => Paint();
        SystemEvents.DisplaySettingsChanged += (_, _) => Place();
        Create();
    }

    /// <summary>
    /// Makes the window. Owned windows die with their owner, so when Explorer restarts and takes
    /// Shell_TrayWnd down, the button is destroyed too; WM_NCDESTROY then brings it back here, and
    /// Place() re-attaches it once the new taskbar is up.
    /// </summary>
    void Create()
    {
        var inst = Native.GetModuleHandle(IntPtr.Zero);
        _owner = IntPtr.Zero; _visible = false; _hover = _pressed = _tracking = false;
        _hwnd = Native.CreateWindowEx(WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST,
            "ClaudeLimitsTaskbarButton", Strings.Get("AppName"), WS_POPUP, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, inst, IntPtr.Zero);

        _tip = Native.CreateWindowEx(WS_EX_TOPMOST, "tooltips_class32", "", WS_POPUP | 0x01 /* TTS_ALWAYSTIP */ | 0x02 /* TTS_NOPREFIX */,
            0, 0, 0, 0, _hwnd, IntPtr.Zero, inst, IntPtr.Zero);
        var ti = ToolInfo();
        SendMessage(_tip, 0x0432 /* TTM_ADDTOOLW */, IntPtr.Zero, ref ti);
        SetTimer(_hwnd, 1, 250, IntPtr.Zero);
        Place();
        Paint();
    }

    TOOLINFO ToolInfo() => new()
    {
        cbSize = Marshal.SizeOf<TOOLINFO>(), uFlags = 0x10 | 0x01 /* TTF_SUBCLASS | TTF_IDISHWND */,
        hwnd = _hwnd, uId = _hwnd, lpszText = _tipText,
    };

    public void Update(int? percent, int level, string tip)
    {
        _percent = percent; _level = level; _tipText = tip;
        var ti = ToolInfo();
        SendMessage(_tip, 0x0439 /* TTM_UPDATETIPTEXTW */, IntPtr.Zero, ref ti);
        Paint();
    }

    public void Repaint() => Paint();

    /// <summary>Puts the button just left of the tray (whose first child is the chevron), or hides it.</summary>
    void Place()
    {
        if (_hwnd == IntPtr.Zero) return;
        var taskbar = FindWindow("Shell_TrayWnd", null);
        var tray = taskbar == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
        bool show = tray != IntPtr.Zero && IsWindowVisible(taskbar) && !FullScreenAppRunning();
        Native.RECT tb = default, tr = default;
        if (show)
        {
            GetWindowRect(taskbar, out tb); GetWindowRect(tray, out tr);
            var mon = Native.MonitorFromPoint(new Native.POINT { X = tb.Left + 1, Y = tb.Bottom - 1 }, 2);
            var mi = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
            Native.GetMonitorInfo(mon, ref mi);
            // An auto-hidden taskbar leaves a sliver on screen: only show when it is fully in.
            show = tb.Bottom <= mi.rcMonitor.Bottom && tb.Bottom - tb.Top > 8;
        }
        if (!show)
        {
            if (_visible) { SetWindowPos(_hwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_HIDEWINDOW | SWP_NOACTIVATE | 0x3); _visible = false; }
            return;
        }
        if (taskbar != _owner) { SetWindowLongPtr(_hwnd, GWLP_HWNDPARENT, taskbar); _owner = taskbar; }

        Native.GetDpiForMonitor(Native.MonitorFromPoint(new Native.POINT { X = tr.Left, Y = tr.Top }, 2), 0, out var dpi, out _);
        int w = (int)Math.Round(32 * dpi / 96.0);   // the chevron is 32 DIP wide
        var r = new Native.RECT { Left = tr.Left - w - (int)Math.Round(2 * dpi / 96.0), Top = tb.Top, Bottom = tb.Bottom };
        r.Right = r.Left + w;
        bool moved = r.Left != _rect.Left || r.Top != _rect.Top || r.Bottom != _rect.Bottom || !_visible;
        _rect = r;
        if (moved) Paint();
        // Re-assert z-order cheaply: the taskbar sometimes raises itself above its topmost peers.
        SetWindowPos(_hwnd, HWND_TOPMOST, r.Left, r.Top, w, r.Bottom - r.Top, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        _visible = true;
    }

    static bool FullScreenAppRunning()
    {
        // 2 busy (full-screen app), 3 Direct3D full screen, 4 presentation mode.
        if (SHQueryUserNotificationState(out var s) == 0 && s is 2 or 3 or 4) return true;
        var fg = GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;
        var sb = new System.Text.StringBuilder(64); GetClassName(fg, sb, 64);
        if (sb.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd") return false;
        GetWindowRect(fg, out var r);
        var mi = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
        Native.GetMonitorInfo(Native.MonitorFromPoint(new Native.POINT { X = (r.Left + r.Right) / 2, Y = (r.Top + r.Bottom) / 2 }, 2), ref mi);
        return r.Left <= mi.rcMonitor.Left && r.Top <= mi.rcMonitor.Top && r.Right >= mi.rcMonitor.Right && r.Bottom >= mi.rcMonitor.Bottom;
    }

    static bool TaskbarIsLight()
    {
        using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return (k?.GetValue("SystemUsesLightTheme") as int?) == 1;
    }

    void Paint()
    {
        if (_hwnd == IntPtr.Zero) return;
        int w = Math.Max(1, _rect.Right - _rect.Left), h = Math.Max(1, _rect.Bottom - _rect.Top);
        Native.GetDpiForMonitor(Native.MonitorFromPoint(new Native.POINT { X = _rect.Left, Y = _rect.Top }, 2), 0, out var dpi, out _);
        float s = dpi / 96f;
        bool light = TaskbarIsLight();
        var fg = light ? Color.FromArgb(28, 28, 28) : Color.White;

        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            // The plate: same inset rounded rectangle the shell draws behind a hovered tray button.
            int plateAlpha = _pressed ? 10 : (_hover || Active) ? 20 : 1; // 1 keeps the whole button hit-testable
            float ph = Math.Min(h - 4 * s, 32 * s);
            var plate = new RectangleF(0.5f, (h - ph) / 2f, w - 1f, ph);
            using (var path = Rounded(plate, 4 * s))
            using (var b = new SolidBrush(Color.FromArgb(plateAlpha, light ? Color.Black : Color.White)))
                g.FillPath(b, path);

            // The glyph: a 16-DIP ring gauge of the most used limit.
            float d = 15 * s, pen = 2.2f * s;
            var ring = new RectangleF((w - d) / 2f, (h - d) / 2f, d, d);
            using (var track = new Pen(Color.FromArgb(light ? 70 : 85, fg), pen)) g.DrawEllipse(track, ring);
            var arc = _level switch
            {
                2 => Color.FromArgb(255, 99, 99),
                1 => Color.FromArgb(255, 180, 60),
                _ => fg,
            };
            if (_percent is int p && p > 0)
            {
                using var a = new Pen(arc, pen) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawArc(a, ring, -90, Math.Max(10f, Math.Min(100, p) * 3.6f));
            }
            float dot = 3.4f * s;
            using var db = new SolidBrush(_percent is null ? Color.FromArgb(120, fg) : fg);
            g.FillEllipse(db, w / 2f - dot / 2, h / 2f - dot / 2, dot, dot);
        }
        Blit(bmp);
    }

    static GraphicsPath Rounded(RectangleF r, float rad)
    {
        var p = new GraphicsPath(); float d = rad * 2;
        p.AddArc(r.Left, r.Top, d, d, 180, 90); p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure(); return p;
    }

    void Blit(Bitmap bmp)
    {
        var screen = GetDC(IntPtr.Zero);
        var mem = CreateCompatibleDC(screen);
        var hbmp = bmp.GetHbitmap(Color.FromArgb(0));
        var old = SelectObject(mem, hbmp);
        var size = new SIZE { cx = bmp.Width, cy = bmp.Height };
        var src = new Native.POINT();
        var dst = new Native.POINT { X = _rect.Left, Y = _rect.Top };
        var blend = new BLENDFUNCTION { Op = 0, Flags = 0, Alpha = 255, Format = 1 /* AC_SRC_ALPHA */ };
        UpdateLayeredWindow(_hwnd, screen, ref dst, ref size, mem, ref src, 0, ref blend, 2 /* ULW_ALPHA */);
        SelectObject(mem, old); DeleteObject(hbmp); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen);
    }

    IntPtr WndProc(IntPtr h, uint msg, IntPtr w, IntPtr l)
    {
        switch (msg)
        {
            case WM_TIMER: Place(); return IntPtr.Zero;
            case 0x82 /* WM_NCDESTROY */:
                if (h == _hwnd && !_disposed) { _hwnd = IntPtr.Zero; _ui.TryEnqueue(Create); }
                break;
            case WM_MOUSEACTIVATE: return MA_NOACTIVATE;
            case WM_SETCURSOR: SetCursor(LoadCursor(IntPtr.Zero, 32512 /* IDC_ARROW */)); return 1;
            case WM_MOUSEMOVE:
                if (!_tracking)
                {
                    var t = new TRACKMOUSEEVENT { cbSize = Marshal.SizeOf<TRACKMOUSEEVENT>(), dwFlags = 2 /* TME_LEAVE */, hwnd = h };
                    TrackMouseEvent(ref t); _tracking = true;
                }
                if (!_hover) { _hover = true; Paint(); }
                return IntPtr.Zero;
            case WM_MOUSELEAVE:
                _tracking = false; _hover = false; _pressed = false; Paint(); return IntPtr.Zero;
            case WM_LBUTTONDOWN: _pressed = true; Paint(); return IntPtr.Zero;
            case WM_LBUTTONUP:
                if (_pressed) { _pressed = false; Paint(); Clicked?.Invoke(); }
                return IntPtr.Zero;
            case WM_RBUTTONUP:
                Native.GetCursorPos(out var pt);
                MenuRequested?.Invoke(pt.X, pt.Y);
                return IntPtr.Zero;
        }
        return Native.DefWindowProc(h, msg, w, l);
    }

    public void Dispose()
    {
        _disposed = true;
        KillTimer(_hwnd, 1);
        DestroyWindow(_tip);
        DestroyWindow(_hwnd);
    }
}

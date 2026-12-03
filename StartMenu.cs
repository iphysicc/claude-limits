using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace ClaudeLimits;

/// <summary>
/// Keeps a "Claude Limits" shortcut in the user's Start menu pointing at this exe, so an unpackaged
/// app that was only unzipped can still be found and launched like an installed one.
/// </summary>
static class StartMenu
{
    // The product name, the same in every language, so the app is found under one name everywhere.
    public static string LinkPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Claude Limits.lnk");

    public static void Ensure()
    {
        try
        {
            var exe = Environment.ProcessPath!;
            // One shortcut: drop ones that point at us under another name (older versions used the localized name).
            foreach (var old in Directory.EnumerateFiles(Path.GetDirectoryName(LinkPath)!, "*.lnk"))
                if (!old.Equals(LinkPath, StringComparison.OrdinalIgnoreCase) && TargetOf(old) is string t
                    && Path.GetFileName(t).Equals("ClaudeLimits.exe", StringComparison.OrdinalIgnoreCase))
                    File.Delete(old);

            // The shipped .ico, falling back to the icon inside the exe.
            var ico = Path.Combine(Path.GetDirectoryName(exe)!, "app.ico");
            if (!File.Exists(ico)) ico = exe;
            if (File.Exists(LinkPath) && string.Equals(TargetOf(LinkPath), exe, StringComparison.OrdinalIgnoreCase)
                && string.Equals(IconOf(LinkPath), ico, StringComparison.OrdinalIgnoreCase)) return;
            var link = (IShellLinkW)new ShellLink();
            link.SetPath(exe);
            link.SetWorkingDirectory(Path.GetDirectoryName(exe)!);
            link.SetDescription(Strings.Get("AppName"));
            link.SetIconLocation(ico, 0);
            ((IPersistFile)link).Save(LinkPath, true);
            SHChangeNotify(0x08000000 /* SHCNE_ASSOCCHANGED */, 0, IntPtr.Zero, IntPtr.Zero);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or COMException) { App.Log(e); }
    }

    static string? IconOf(string lnk)
    {
        try
        {
            var link = (IShellLinkW)new ShellLink();
            ((IPersistFile)link).Load(lnk, 0);
            var sb = new StringBuilder(1024);
            link.GetIconLocation(sb, sb.Capacity, out _);
            return sb.ToString();
        }
        catch (COMException) { return null; }
    }

    [DllImport("shell32.dll")] static extern void SHChangeNotify(int eventId, uint flags, IntPtr a, IntPtr b);

    static string? TargetOf(string lnk)
    {
        try
        {
            var link = (IShellLinkW)new ShellLink();
            ((IPersistFile)link).Load(lnk, 0);
            var sb = new StringBuilder(1024);
            link.GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
            return sb.ToString();
        }
        catch (COMException) { return null; }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int cch, IntPtr fd, int flags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int cch);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int cmd);
        void SetShowCmd(int cmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int cch, out int icon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int icon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, int reserved);
        void Resolve(IntPtr hwnd, int flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
}

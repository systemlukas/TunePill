using System;
using System.Runtime.InteropServices;
using System.Text;

namespace TunePill;

/// <summary>The few Win32 calls the island needs.</summary>
static class Native
{
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct MONITORINFO { public int Size; public RECT Monitor, Work; public uint Flags; }

    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO i);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);

    const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    const long WS_CAPTION = 0x00C00000, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;

    /// <summary>Keeps the island out of Alt+Tab and stops it from stealing focus.</summary>
    public static void MakeOverlay(IntPtr h) =>
        SetWindowLongPtr(h, GWL_EXSTYLE, (IntPtr)((long)GetWindowLongPtr(h, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));

    public static void KeepOnTop(IntPtr h) =>
        SetWindowPos(h, (IntPtr)(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); // NOSIZE | NOMOVE | NOACTIVATE

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        void BindToHandler();
        void GetParent();
        [PreserveSig] int GetDisplayName(uint form, [MarshalAs(UnmanagedType.LPWStr)] out string? name);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHCreateItemFromParsingName(string path, IntPtr context, in Guid iid, out IShellItem? item);

    /// <summary>The Start menu name of an app ID, or the ID itself made readable.</summary>
    public static string AppName(string id)
    {
        if (SHCreateItemFromParsingName(@"shell:AppsFolder\" + id, IntPtr.Zero, typeof(IShellItem).GUID, out var item) == 0
            && item!.GetDisplayName(0, out var name) == 0 && !string.IsNullOrWhiteSpace(name)) return name;
        string file = id[(id.LastIndexOf('\\') + 1)..];
        if (!file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || file.Length == 4) return id;
        return char.ToUpper(file[0]) + file[1..^4];
    }

    static IntPtr _fullscreen;

    /// <summary>True while a borderless window fills the island's monitor, even if focus moved to another monitor.</summary>
    public static bool FullscreenOn(IntPtr island)
    {
        IntPtr monitor = MonitorFromWindow(island, 1);
        IntPtr fg = GetForegroundWindow();
        if (fg != IntPtr.Zero && fg != island && MonitorFromWindow(fg, 2) == monitor)
            _fullscreen = Covers(fg, monitor) ? fg : IntPtr.Zero;
        return _fullscreen != IntPtr.Zero && Covers(_fullscreen, monitor);
    }

    static bool Covers(IntPtr h, IntPtr monitor)
    {
        if (!IsWindowVisible(h) || IsIconic(h)) return false;
        if (((long)GetWindowLongPtr(h, GWL_STYLE) & WS_CAPTION) == WS_CAPTION) return false; // merely maximized
        var name = new StringBuilder(128);
        GetClassName(h, name, name.Capacity);
        if (name.ToString() is "Progman" or "WorkerW" or "XamlExplorerHostIslandWindow"
            or "Windows.UI.Core.CoreWindow" or "ForegroundStaging" or "MultitaskingViewFrame") return false;
        var info = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info) || !GetWindowRect(h, out RECT r)) return false;
        return r.Left <= info.Monitor.Left && r.Top <= info.Monitor.Top
            && r.Right >= info.Monitor.Right && r.Bottom >= info.Monitor.Bottom;
    }
}

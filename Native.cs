using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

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

    /// <summary>Puts a window at an exact place in physical pixels. A monitor with other scaling makes WPF resize it on arrival, so it may take a second go.</summary>
    public static void MoveTo(IntPtr h, int x, int y, int w, int hgt)
    {
        for (int i = 0; i < 3; i++)
        {
            if (GetWindowRect(h, out RECT r) && r.Left == x && r.Top == y && r.Right == x + w && r.Bottom == y + hgt) return;
            SetWindowPos(h, IntPtr.Zero, x, y, w, hgt, 0x0004 | 0x0010); // NOZORDER | NOACTIVATE
        }
    }

    [StructLayout(LayoutKind.Sequential)] struct RAWINPUTDEVICE { public ushort UsagePage, Usage; public uint Flags; public IntPtr Target; }
    [DllImport("user32.dll")] static extern bool RegisterRawInputDevices(in RAWINPUTDEVICE d, uint count, uint size);
    [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr input, uint command, byte[] data, ref uint size, uint headerSize);

    public const int WM_INPUT = 0x00FF;

    /// <summary>Sends WM_INPUT to the window for the mouse anywhere on screen, or stops that. Clicks still reach their target.</summary>
    public static void WatchMouse(IntPtr h, bool on) =>
        RegisterRawInputDevices(new RAWINPUTDEVICE { UsagePage = 1, Usage = 2, Flags = on ? 0x100u : 0x1u, Target = on ? h : IntPtr.Zero }, // INPUTSINK : REMOVE
            1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());

    /// <summary>Whether a WM_INPUT message reports a left, right or middle button going down.</summary>
    public static bool IsMousePress(IntPtr input)
    {
        int header = 8 + 2 * IntPtr.Size;
        var data = new byte[128];
        uint size = (uint)data.Length;
        uint read = GetRawInputData(input, 0x10000003, data, ref size, (uint)header); // RID_INPUT
        if (read == uint.MaxValue || read < header + 6 || BitConverter.ToUInt32(data, 0) != 0) return false; // 0: mouse
        return (BitConverter.ToUInt16(data, header + 4) & 0x15) != 0;
    }

    [ComImport, Guid("7e9fb0d3-919f-4307-ab2e-9b1860310c93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem2
    {
        void BindToHandler();
        void GetParent();
        [PreserveSig] int GetDisplayName(uint form, [MarshalAs(UnmanagedType.LPWStr)] out string? name);
        void GetAttributes();
        void Compare();
        void GetPropertyStore();
        void GetPropertyStoreWithCreateObject();
        void GetPropertyStoreForKeys();
        void GetPropertyDescriptionList();
        void Update();
        void GetProperty();
        void GetCLSID();
        void GetFileTime();
        void GetInt32();
        [PreserveSig] int GetString(in PropertyKey key, [MarshalAs(UnmanagedType.LPWStr)] out string? value);
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory { [PreserveSig] int GetImage(POINT size, uint flags, out IntPtr bitmap); }

    [StructLayout(LayoutKind.Sequential)] struct PropertyKey { public Guid Format; public uint Id; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct PROCESSENTRY32
    {
        public uint Size, Usage, Id; public IntPtr Heap; public uint Module, Threads, Parent; public int Priority; public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string File;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHCreateItemFromParsingName(string path, IntPtr context, in Guid iid, out IShellItem2? item);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint id);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, uint flags, StringBuilder s, ref int n);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetApplicationUserModelId(IntPtr h, ref int n, StringBuilder s);
    [DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint id);
    [DllImport("kernel32.dll", EntryPoint = "Process32FirstW", CharSet = CharSet.Unicode)] static extern bool Process32First(IntPtr h, ref PROCESSENTRY32 e);
    [DllImport("kernel32.dll", EntryPoint = "Process32NextW", CharSet = CharSet.Unicode)] static extern bool Process32Next(IntPtr h, ref PROCESSENTRY32 e);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attribute, in int value, int size);

    public static void DarkTitleBar(IntPtr h) => DwmSetWindowAttribute(h, 20, 1, 4);

    static IShellItem2? ShellItem(string location) =>
        SHCreateItemFromParsingName(location, IntPtr.Zero, typeof(IShellItem2).GUID, out var item) == 0 ? item : null;

    /// <summary>The Start menu name of an app ID, or the ID itself made readable.</summary>
    public static string AppName(string id) =>
        ShellItem(@"shell:AppsFolder\" + id) is { } item && item.GetDisplayName(0, out var name) == 0 && !string.IsNullOrWhiteSpace(name) ? name : Readable(id);

    /// <summary>"C:\x\player.exe" becomes "Player"; anything else stays as it is.</summary>
    public static string Readable(string path)
    {
        string file = path[(path.LastIndexOf('\\') + 1)..];
        if (!file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || file.Length == 4) return path;
        return char.ToUpper(file[0]) + file[1..^4];
    }

    /// <summary>The program that the Start menu entry with this app ID starts.</summary>
    public static string? ShortcutTarget(string id) =>
        ShellItem(@"shell:AppsFolder\" + id) is { } item
        && item.GetString(new PropertyKey { Format = new("b9b4b3fc-2b51-4a42-b5d8-324146afcf25"), Id = 2 }, out var target) == 0 ? target : null;

    /// <summary>The icon of a program file or Start menu entry.</summary>
    public static BitmapSource? AppIcon(string location)
    {
        if (ShellItem(location) is not IShellItemImageFactory factory) return null;
        if (factory.GetImage(new POINT { X = 96, Y = 96 }, 0x4, out IntPtr bitmap) != 0) return null; // 4: icon, not a preview
        try
        {
            var image = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        finally { DeleteObject(bitmap); }
    }

    /// <summary>Program file of a process, also for elevated ones, and its app ID if it is a Store app.</summary>
    public static string? ProcessPath(uint id, out string? appId)
    {
        appId = null;
        IntPtr h = OpenProcess(0x1000, false, id); // QUERY_LIMITED_INFORMATION
        if (h == IntPtr.Zero) return null;
        try
        {
            var text = new StringBuilder(1024);
            int n = text.Capacity;
            if (GetApplicationUserModelId(h, ref n, text) == 0) appId = text.ToString();
            n = text.Capacity;
            return QueryFullProcessImageName(h, 0, text, ref n) ? text.ToString() : null;
        }
        finally { CloseHandle(h); }
    }

    /// <summary>Parent and file name of every running process.</summary>
    public static Dictionary<uint, (uint Parent, string File)> ProcessTree()
    {
        var tree = new Dictionary<uint, (uint, string)>();
        IntPtr h = CreateToolhelp32Snapshot(2, 0);
        if (h == new IntPtr(-1)) return tree;
        var e = new PROCESSENTRY32 { Size = (uint)Marshal.SizeOf<PROCESSENTRY32>() };
        for (bool more = Process32First(h, ref e); more; more = Process32Next(h, ref e)) tree[e.Id] = (e.Parent, e.File);
        CloseHandle(h);
        return tree;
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

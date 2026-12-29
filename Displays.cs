using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TunePill;

/// <summary>A connected monitor. Bounds are in physical pixels; Id stays the same when Windows renumbers the monitors.</summary>
sealed record Display(IntPtr Handle, string Device, string Id, Rectangle Bounds, Rectangle Work, double Scale, bool Primary)
{
    /// <summary>The 2 in "\\.\DISPLAY2".</summary>
    public string Number => new(Device.Where(char.IsDigit).ToArray());

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MONITORINFOEX
    {
        public int Size; public Native.RECT Monitor, Work; public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DISPLAY_DEVICE
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Text;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }

    delegate bool MonitorProc(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorProc proc, IntPtr data);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFOEX i);
    [DllImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string device, uint index, ref DISPLAY_DEVICE d, uint flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr m, int type, out uint x, out uint y);

    static Rectangle Box(Native.RECT r) => Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);

    public static List<Display> All()
    {
        var all = new List<Display>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (m, _, _, _) =>
        {
            var info = new MONITORINFOEX { Size = Marshal.SizeOf<MONITORINFOEX>() };
            if (!GetMonitorInfo(m, ref info)) return true;
            var device = new DISPLAY_DEVICE { Size = Marshal.SizeOf<DISPLAY_DEVICE>() };
            string id = EnumDisplayDevices(info.Device, 0, ref device, 1) && device.Id != "" ? device.Id : info.Device; // 1: interface name
            double scale = GetDpiForMonitor(m, 0, out uint dpi, out _) == 0 ? dpi / 96.0 : 1;
            all.Add(new(m, info.Device, id, Box(info.Monitor), Box(info.Work), scale, (info.Flags & 1) != 0));
            return true;
        }, IntPtr.Zero);
        return all;
    }

    /// <summary>The chosen monitor, or the main one while it is not connected. Null only while no monitor is.</summary>
    public static Display? Find(string? id)
    {
        var all = All();
        return all.Find(d => d.Id == id) ?? all.Find(d => d.Primary) ?? all.FirstOrDefault();
    }

    public static Display? At(int x, int y) => All().Find(d => d.Bounds.Contains(x, y));
}

/// <summary>The monitors as they are arranged in Windows; clicking one picks it.</summary>
sealed class DisplayMap : Panel
{
    static readonly Color Accent = Color.FromArgb(0x78, 0xDC, 0xFF), Ink = Color.FromArgb(0x0B, 0x1A, 0x20);

    public DisplayMap(IReadOnlyList<Display> displays, string? current, double scale, Action<Display> pick)
    {
        int S(double v) => (int)Math.Round(v * scale);
        var all = displays.Select(d => d.Bounds).Aggregate(Rectangle.Union);
        double zoom = Math.Min(S(280) / (double)all.Width, S(170) / (double)all.Height);
        int pad = S(10), gap = Math.Max(1, S(2));
        Size = MinimumSize = new Size((int)(all.Width * zoom) + 2 * pad, (int)(all.Height * zoom) + 2 * pad);
        BackColor = Color.Transparent;
        var font = new Font("Segoe UI", S(11), GraphicsUnit.Pixel);
        var tips = new ToolTip();
        Disposed += (_, _) => { font.Dispose(); tips.Dispose(); };
        foreach (var d in displays.OrderBy(d => d.Bounds.Left).ThenBy(d => d.Bounds.Top))
        {
            bool here = d.Id == current;
            string size = $"{d.Bounds.Width} × {d.Bounds.Height}";
            var b = new Button
            {
                FlatStyle = FlatStyle.Flat,
                BackColor = here ? Accent : Color.FromArgb(0x3A, 0x3D, 0x44),
                Cursor = Cursors.Hand,
                AccessibleName = $"Monitor {d.Number}, {size}{(d.Primary ? ", main" : "")}{(here ? ", pill is here" : "")}",
                Bounds = new Rectangle(pad + (int)((d.Bounds.Left - all.Left) * zoom) + gap, pad + (int)((d.Bounds.Top - all.Top) * zoom) + gap,
                    Math.Max(1, (int)(d.Bounds.Width * zoom) - 2 * gap), Math.Max(1, (int)(d.Bounds.Height * zoom) - 2 * gap))
            };
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = here ? Accent : Color.FromArgb(0x55, 0x5A, 0x64);
            // Painted, because Windows Forms rescales a button's own font when the menu changes monitors.
            b.Paint += (_, e) =>
            {
                TextRenderer.DrawText(e.Graphics, $"{d.Number}\n{size}", font, b.ClientRectangle, here ? Ink : Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                if (!here) return;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using var pen = new Pen(Color.Black, S(6)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                e.Graphics.DrawLine(pen, b.Width / 2 - S(9), S(7), b.Width / 2 + S(9), S(7));
            };
            b.Click += (_, _) => pick(d);
            tips.SetToolTip(b, d.Primary ? "Main monitor" : $"Monitor {d.Number}");
            Controls.Add(b);
        }
    }
}

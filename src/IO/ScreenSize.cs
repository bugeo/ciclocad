using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace CicloCAD.IO;

/// <summary>Diagonale in pollici dello schermo su cui si apre una finestra (Windows e Mac).</summary>
public static class ScreenSize
{
    /// <summary>Sotto i 15 pollici. Le misure dichiarate sono arrotondate: uno schermo venduto come 15" può risultare 14,95.</summary>
    public static bool IsSmall(double? inches) => inches is < 14.9;

    /// <summary>null se la misura non si riesce a sapere.</summary>
    public static double? Inches(TopLevel window)
    {
        try
        {
            if (OperatingSystem.IsWindows()) return window.TryGetPlatformHandle() is { } h ? Windows(h.Handle) : null;
            if (OperatingSystem.IsMacOS()) { var s = CGDisplayScreenSize(CGMainDisplayID()); return Diagonal(s.W, s.H); }
        }
        catch { }
        return null;
    }

    static double? Diagonal(double wMm, double hMm) => wMm > 0 && hMm > 0 ? Math.Sqrt(wMm * wMm + hMm * hMm) / 25.4 : null;

    /// <summary>Diagonale dai dati EDID del monitor: i millimetri del primo formato dettagliato, altrimenti i centimetri.</summary>
    public static double? FromEdid(byte[]? e)
    {
        if (e == null || e.Length < 128) return null;
        bool timing = e[54] != 0 || e[55] != 0;   // senza frequenza il blocco è un testo, non un formato
        return (timing ? Diagonal(e[66] | (e[68] & 0xF0) << 4, e[67] | (e[68] & 0x0F) << 8) : null) ?? Diagonal(e[21] * 10, e[22] * 10);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    static double? Windows(IntPtr hwnd)
    {
        var mi = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromWindow(hwnd, 2), ref mi)) return null;
        var dd = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
        if (!EnumDisplayDevices(mi.Device, 0, ref dd, 1)) return null;
        // \\?\DISPLAY#modello#istanza#{…} → chiave del registro con i dati EDID
        var id = dd.Id.Split('#');
        if (id.Length < 3) return null;
        using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\DISPLAY\{id[1]}\{id[2]}\Device Parameters");
        return FromEdid(key?.GetValue("EDID") as byte[]);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MonitorInfo
    {
        public int Size;
        public int L, T, R, B, WorkL, WorkT, WorkR, WorkB;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Text;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct CGSize { public double W, H; }

    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string device, uint index, ref DisplayDevice dd, uint flags);
    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")] static extern uint CGMainDisplayID();
    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")] static extern CGSize CGDisplayScreenSize(uint display);
}

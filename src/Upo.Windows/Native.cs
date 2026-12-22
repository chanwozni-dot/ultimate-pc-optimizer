using System.Runtime.InteropServices;
using System.Security.Principal;

namespace Upo.Windows;

public static partial class Native
{
    public static bool IsElevated()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtended;
    }
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MemoryStatus s);
    public static MemoryStatus Memory()
    {
        var s = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref s) ? s : throw new System.ComponentModel.Win32Exception();
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PerformanceInfo
    {
        public uint Size;
        public nuint CommitTotal, CommitLimit, CommitPeak, PhysicalTotal, PhysicalAvailable, SystemCache, KernelTotal, KernelPaged, KernelNonpaged, PageSize;
        public uint HandleCount, ProcessCount, ThreadCount;
    }
    [LibraryImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetPerformanceInfo(out PerformanceInfo info, uint size);
    public static PerformanceInfo Performance() => GetPerformanceInfo(out var i, (uint)Marshal.SizeOf<PerformanceInfo>()) ? i : throw new System.ComponentModel.Win32Exception();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemTimes(out long idle, out long kernel, out long user);
    /// <summary>Uso medio de CPU entre dos lecturas (0-100).</summary>
    public sealed class CpuSampler
    {
        private long _idle, _total;
        public CpuSampler() => Next();
        public double Next()
        {
            if (!GetSystemTimes(out var i, out var k, out var u)) throw new System.ComponentModel.Win32Exception();
            var t = k + u; // el tiempo de kernel incluye el inactivo
            var (di, dt) = (i - _idle, t - _total);
            (_idle, _total) = (i, t);
            return dt <= 0 ? 0 : Math.Clamp(100.0 * (dt - di) / dt, 0, 100);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PowerStatus { public byte AcLine, BatteryFlag, BatteryPercent, SaverOn; public int LifeTime, FullLifeTime; }
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemPowerStatus(out PowerStatus s);
    public static PowerStatus Power() => GetSystemPowerStatus(out var s) ? s : throw new System.ComponentModel.Win32Exception();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFirmwareType(out uint type);
    public static string Firmware() => GetFirmwareType(out var t) ? t switch { 1 => "BIOS heredado", 2 => "UEFI", _ => "Desconocido" } : throw new System.ComponentModel.Win32Exception();

    // ---- Energía ----
    [LibraryImport("powrprof.dll")] private static partial uint PowerGetActiveScheme(nint root, out nint guid);
    [LibraryImport("powrprof.dll")] private static partial uint PowerSetActiveScheme(nint root, in Guid guid);
    [LibraryImport("powrprof.dll")] private static partial uint PowerEnumerate(nint root, nint scheme, nint sub, uint access, uint index, out Guid buffer, ref uint size);
    [LibraryImport("powrprof.dll")] private static unsafe partial uint PowerReadFriendlyName(nint root, in Guid scheme, nint sub, nint setting, byte* buffer, ref uint size);
    [LibraryImport("powrprof.dll")] private static partial uint PowerReadACValueIndex(nint root, in Guid scheme, in Guid sub, in Guid setting, out uint value);
    [LibraryImport("kernel32.dll")] private static partial nint LocalFree(nint p);

    public static Guid ActiveScheme()
    {
        Check(PowerGetActiveScheme(0, out var p));
        try { return Marshal.PtrToStructure<Guid>(p); } finally { LocalFree(p); }
    }
    public static void SetActiveScheme(Guid g) => Check(PowerSetActiveScheme(0, g));
    public static IReadOnlyList<Guid> Schemes()
    {
        var list = new List<Guid>();
        for (uint i = 0; ; i++)
        {
            uint size = 16;
            var r = PowerEnumerate(0, 0, 0, 16, i, out var g, ref size);
            if (r == 259) return list;
            Check(r);
            list.Add(g);
        }
    }
    public static unsafe string SchemeName(Guid g)
    {
        uint size = 1024;
        var b = stackalloc byte[1024];
        return PowerReadFriendlyName(0, g, 0, 0, b, ref size) == 0 ? new string((char*)b) : g.ToString();
    }
    public static uint PowerAcValue(Guid scheme, Guid sub, Guid setting) { Check(PowerReadACValueIndex(0, scheme, sub, setting, out var v)); return v; }
    [LibraryImport("powrprof.dll", EntryPoint = "PowerEnumerate")] private static unsafe partial uint PowerEnumerateSub(nint root, in Guid scheme, Guid* sub, uint access, uint index, out Guid buffer, ref uint size);
    [LibraryImport("powrprof.dll", EntryPoint = "PowerReadFriendlyName")] private static unsafe partial uint PowerReadSettingName(nint root, in Guid scheme, in Guid sub, Guid* setting, byte* buffer, ref uint size);
    [LibraryImport("powrprof.dll")] private static partial uint PowerReadDCValueIndex(nint root, in Guid scheme, in Guid sub, in Guid setting, out uint value);
    [LibraryImport("powrprof.dll")] private static partial uint PowerWriteACValueIndex(nint root, in Guid scheme, in Guid sub, in Guid setting, uint value);
    public sealed record PowerSetting(string Group, string Name, uint? Ac, uint? Dc);
    /// <summary>Todos los parámetros que el plan activo expone en este equipo.</summary>
    public static unsafe List<PowerSetting> PowerSettings()
    {
        var scheme = ActiveScheme(); var list = new List<PowerSetting>();
        string Label(Guid sub, Guid? set)
        {
            uint size = 1024; var b = stackalloc byte[1024]; var g = set ?? default;
            return PowerReadSettingName(0, scheme, sub, set is null ? null : &g, b, ref size) == 0 && size > 2 ? new string((char*)b) : (set ?? sub).ToString();
        }
        for (uint i = 0; ; i++)
        {
            uint n = 16; if (PowerEnumerateSub(0, scheme, null, 17, i, out var sub, ref n) != 0) break;
            var group = Label(sub, null);
            for (uint j = 0; ; j++)
            {
                n = 16; if (PowerEnumerateSub(0, scheme, &sub, 18, j, out var set, ref n) != 0) break;
                list.Add(new(group, Label(sub, set), PowerReadACValueIndex(0, scheme, sub, set, out var ac) == 0 ? ac : null, PowerReadDCValueIndex(0, scheme, sub, set, out var dc) == 0 ? dc : null));
            }
        }
        return list;
    }
    public static void SetPowerAcValue(Guid scheme, Guid sub, Guid setting, uint value) { Check(PowerWriteACValueIndex(0, scheme, sub, setting, value)); if (ActiveScheme() == scheme) SetActiveScheme(scheme); }
    private static void Check(uint r) { if (r != 0) throw new System.ComponentModel.Win32Exception((int)r); }

    // ---- Pantallas ----
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public short SpecVersion, DriverVersion, Size, DriverExtra;
        public int Fields, PositionX, PositionY, Orientation, FixedOutput;
        public short Color, Duplex, YResolution, TTOption, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
        public short LogPixels;
        public int BitsPerPel, Width, Height, DisplayFlags, Frequency, IcmMethod, IcmIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
    }
#pragma warning disable SYSLIB1054 // estructuras con cadenas embebidas: requieren DllImport
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplayDevices(string? device, uint index, ref DisplayDevice d, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettings(string device, int mode, ref DevMode m);
#pragma warning restore SYSLIB1054
    public sealed record Display(string Device, string Adapter, int Width, int Height, int Hz, int MaxHz);
    public static IReadOnlyList<Display> Displays()
    {
        var list = new List<Display>();
        for (uint i = 0; ; i++)
        {
            var d = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
            if (!EnumDisplayDevices(null, i, ref d, 0)) return list;
            if ((d.Flags & 1) == 0) continue;
            var cur = new DevMode { Size = (short)Marshal.SizeOf<DevMode>() };
            if (!EnumDisplaySettings(d.Name, -1, ref cur)) continue;
            var max = cur.Frequency;
            for (var m = 0; ; m++)
            {
                var x = new DevMode { Size = (short)Marshal.SizeOf<DevMode>() };
                if (!EnumDisplaySettings(d.Name, m, ref x)) break;
                if (x.Width == cur.Width && x.Height == cur.Height) max = Math.Max(max, x.Frequency);
            }
            list.Add(new(d.Name, d.Description, cur.Width, cur.Height, cur.Frequency, max));
        }
    }
}

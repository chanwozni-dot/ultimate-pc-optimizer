using System.Runtime.InteropServices;

namespace Upo.Windows;

public sealed record GpuReading(double? Mhz, double? MaxMhz, double? MemoryMhz, double? Temperature, double? PowerPercent, double? FanRpm, string? Limited = null);
public sealed record HardwareScheduling(bool Supported, bool Enabled);

/// <summary>Sensores de la gráfica por la misma vía que usa el Administrador de tareas (D3DKMTQueryAdapterInfo). No carga controladores ni necesita administrador.</summary>
public sealed unsafe partial class GpuSensor : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] private struct FromLuid { public long Luid; public uint Handle; }
    [StructLayout(LayoutKind.Sequential)] private struct Info { public uint Handle; public int Type; public void* Data; public uint Size; }
    [StructLayout(LayoutKind.Sequential)] private struct Adapter { public uint Physical; public ulong MemoryHz, MaxMemoryHz, MaxMemoryHzOc, MemoryBandwidth, PcieBandwidth; public uint Fan, Power, Temperature; public byte State; }
    [StructLayout(LayoutKind.Sequential)] private struct Node { public uint Ordinal, Physical; public ulong Hz, MaxHz, MaxHzOc; public uint Volt, VoltMax, VoltMaxOc; public ulong Latency, Reserved; }
    [LibraryImport("gdi32.dll")] private static partial int D3DKMTOpenAdapterFromLuid(ref FromLuid a);
    [LibraryImport("gdi32.dll")] private static partial int D3DKMTQueryAdapterInfo(ref Info i);
    [LibraryImport("gdi32.dll")] private static partial int D3DKMTCloseAdapter(ref uint handle);
    private uint _handle; private readonly Nvml? _nv;
    public Dxgi.Adapter Gpu { get; }
    /// <summary>Así nombran los contadores de Windows a esta gráfica.</summary>
    public string Counter => $"luid_0x{(uint)(Gpu.Luid >> 32):X8}_0x{(uint)Gpu.Luid:X8}";

    private GpuSensor(Dxgi.Adapter gpu, uint handle) { Gpu = gpu; _handle = handle; if (gpu.VendorId == Nvml.Vendor) _nv = Nvml.Open(gpu.DeviceId); }
    public NvidiaLink? Link => _nv?.Link();
    /// <summary>La gráfica principal: la que tiene más memoria propia. null si no hay ninguna.</summary>
    public static GpuSensor? Open()
    {
        var g = Dxgi.Enumerate().Where(a => !a.Software).MaxBy(a => a.Dedicated); if (g is null) return null;
        var o = new FromLuid { Luid = g.Luid }; return D3DKMTOpenAdapterFromLuid(ref o) == 0 ? new(g, o.Handle) : null;
    }
    private bool Query<T>(int type, ref T data) where T : unmanaged { fixed (T* p = &data) { var i = new Info { Handle = _handle, Type = type, Data = p, Size = (uint)sizeof(T) }; return _handle != 0 && D3DKMTQueryAdapterInfo(ref i) == 0; } }
    public GpuReading Read()
    {
        // Un cero significa que el controlador no informa ese sensor, no que valga cero.
        static double? N(double v) => v > 0 ? v : null; var a = new Adapter(); var n = new Node(); var node = false;
        // El motor 3D no siempre es el nodo 0: vale el primero que publique su frecuencia.
        for (uint i = 0; i < 4 && !node; i++) { n = new Node { Ordinal = i }; node = Query(61, ref n) && n.Hz > 0; }
        var ad = Query(62, ref a);
        var r = new GpuReading(node ? N(n.Hz / 1e6) : null, node ? N(n.MaxHz / 1e6) : null, ad ? N(a.MemoryHz / 1e6) : null, ad && a.Temperature is > 0 and < 1500 ? a.Temperature / 10.0 : null, ad ? N(a.Power / 10.0) : null, ad ? N(a.Fan) : null);
        // En NVIDIA manda su propia biblioteca; lo que no dé se completa con lo de Windows.
        return _nv?.Read() is { } v ? new(v.Mhz ?? r.Mhz, v.MaxMhz ?? r.MaxMhz, v.MemoryMhz ?? r.MemoryMhz, v.Temperature ?? r.Temperature, v.PowerPercent ?? r.PowerPercent, r.FanRpm, v.Limited) : r;
    }
    public HardwareScheduling? Scheduling() { uint caps = 0; return Query(70, ref caps) ? new((caps & 1) != 0, (caps & 2) != 0) : null; }
    public void Dispose() { _nv?.Dispose(); if (_handle != 0) { _ = D3DKMTCloseAdapter(ref _handle); _handle = 0; } }
}

using System.Runtime.InteropServices;

namespace Upo.Windows;

/// <summary>Conexión PCI Express: la generación baja en reposo, el ancho no debería.</summary>
public sealed record NvidiaLink(uint Generation, uint MaxGeneration, uint Width, uint MaxWidth);

/// <summary>Sensores de NVIDIA con NVML, la biblioteca oficial que instala su controlador. Solo lee: no usa ninguna función que cambie la gráfica.</summary>
public sealed unsafe class Nvml : IDisposable
{
    public const uint Vendor = 0x10DE;
    [StructLayout(LayoutKind.Sequential)] private struct Pci { public fixed byte Legacy[16]; public uint Domain, Bus, Device, Id, SubId; public fixed byte BusId[32]; }
    private readonly Func<string, nint> _export; private nint _device; private bool _open;
    private Nvml(Func<string, nint> export) => _export = export;

    /// <summary>Solo se carga desde las carpetas donde la instala el controlador, nunca desde la carpeta actual.</summary>
    public static Nvml? Open(uint deviceId)
    {
        foreach (var path in new[] { Path.Combine(Environment.SystemDirectory, "nvml.dll"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"NVIDIA Corporation\NVSMI\nvml.dll") })
            if (File.Exists(path) && NativeLibrary.TryLoad(path, out var lib)) return Open(deviceId, n => NativeLibrary.TryGetExport(lib, n, out var f) ? f : 0);
        return null;
    }
    /// <summary>Permite probar las llamadas sin una gráfica NVIDIA.</summary>
    public static Nvml? Open(uint deviceId, Func<string, nint> export)
    {
        var n = new Nvml(export); var init = export("nvmlInit_v2"); if (init == 0 || ((delegate* unmanaged[Cdecl]<int>)init)() != 0) return null; n._open = true;
        uint count = 0; var getCount = export("nvmlDeviceGetCount_v2"); var byIndex = export("nvmlDeviceGetHandleByIndex_v2"); var pci = export("nvmlDeviceGetPciInfo_v3");
        if (getCount != 0 && byIndex != 0 && ((delegate* unmanaged[Cdecl]<uint*, int>)getCount)(&count) == 0)
            for (uint i = 0; i < count; i++)
            {
                nint d = 0; Pci p = default; if (((delegate* unmanaged[Cdecl]<uint, nint*, int>)byIndex)(i, &d) != 0) continue;
                // El identificador une dispositivo (16 bits altos) y fabricante. Con una sola tarjeta no hace falta comparar.
                if (count == 1 || pci != 0 && ((delegate* unmanaged[Cdecl]<nint, Pci*, int>)pci)(d, &p) == 0 && p.Id >> 16 == deviceId) { n._device = d; return n; }
            }
        n.Dispose(); return null;
    }
    private uint? Get(string name) { uint v = 0; var f = _export(name); return f != 0 && ((delegate* unmanaged[Cdecl]<nint, uint*, int>)f)(_device, &v) == 0 ? v : null; }
    private uint? Get(string name, int kind) { uint v = 0; var f = _export(name); return f != 0 && ((delegate* unmanaged[Cdecl]<nint, int, uint*, int>)f)(_device, kind, &v) == 0 ? v : null; }
    private ulong? Reasons() { foreach (var name in new[] { "nvmlDeviceGetCurrentClocksEventReasons", "nvmlDeviceGetCurrentClocksThrottleReasons" }) { ulong v = 0; var f = _export(name); if (f != 0 && ((delegate* unmanaged[Cdecl]<nint, ulong*, int>)f)(_device, &v) == 0) return v; } return null; }

    /// <summary>Motivo por el que la gráfica no sube más, según su controlador. null si nada la frena o no lo informa.</summary>
    public static string? Explain(ulong? r) => r is not { } x ? null : (x & 0x60) != 0 ? "temperatura" : (x & 0x80) != 0 ? "la fuente o el conector de energía" : (x & 0x4) != 0 ? "su límite de energía" : (x & 0x8) != 0 ? "calor o energía" : null;
    public GpuReading Read()
    {
        var limit = Get("nvmlDeviceGetEnforcedPowerLimit");
        return new(Get("nvmlDeviceGetClockInfo", 0), Get("nvmlDeviceGetMaxClockInfo", 0), Get("nvmlDeviceGetClockInfo", 2), Get("nvmlDeviceGetTemperature", 0), limit > 0 ? 100.0 * Get("nvmlDeviceGetPowerUsage") / limit : null, null, Explain(Reasons()));
    }
    public NvidiaLink? Link() => Get("nvmlDeviceGetCurrPcieLinkGeneration") is { } g && Get("nvmlDeviceGetMaxPcieLinkGeneration") is { } mg && Get("nvmlDeviceGetCurrPcieLinkWidth") is { } w && Get("nvmlDeviceGetMaxPcieLinkWidth") is { } mw ? new(g, mg, w, mw) : null;
    public void Dispose() { if (!_open) return; _open = false; var f = _export("nvmlShutdown"); if (f != 0) _ = ((delegate* unmanaged[Cdecl]<int>)f)(); }
}

using System.Runtime.InteropServices;
using Upo.Core;
using Upo.Windows;

namespace Upo.Diagnostics;

/// <summary>Lecturas en vivo de CPU, gráfica y memoria. No genera carga apreciable ni necesita administrador.</summary>
public sealed class LiveSensors : IDisposable
{
    private readonly GpuSensor? _gpu; private readonly Native.CpuSampler _cpu = new(); private readonly Native.CoreSampler _cores = new();
    private int _pid; private long _at; private Dictionary<int, TimeSpan> _threads = [];
    public LiveSensors() { try { _gpu = GpuSensor.Open(); } catch (Exception e) when (e is COMException or DllNotFoundException or EntryPointNotFoundException) { } }
    public string? GpuName => _gpu?.Gpu.Name;
    private static List<Dictionary<string, object?>> Ask(string q, CancellationToken ct) { try { return Wmi.Query(q, ct: ct); } catch (Exception e) when (e is System.Management.ManagementException or COMException or UnauthorizedAccessException) { return []; } }

    public HardwareSample Read(CancellationToken ct = default)
    {
        var cpu = _cpu.Next(); var rows = Ask("SELECT Name,PercentProcessorPerformance,PercentPerformanceLimit,ProcessorFrequency FROM Win32_PerfFormattedData_Counters_ProcessorInformation WHERE Name='_Total'", ct);
        var total = rows.FirstOrDefault(); var top = _cores.Next().DefaultIfEmpty(cpu).Max(); var ghz = (double?)total?.Num("ProcessorFrequency") * total?.Num("PercentProcessorPerformance") / 100_000.0;
        double? use = null, vram = null; bool? seen = null; var g = _gpu?.Read();
        if (_gpu is not null)
        {
            // Cada proceso publica su parte de cada motor: se suman por motor y se toma el más ocupado.
            var e = Ask($"SELECT Name,UtilizationPercentage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine WHERE Name LIKE '%{_gpu.Counter}%engtype_3D'", ct);
            if (e.Count > 0) use = Math.Min(100, e.GroupBy(r => { var n = r.Str("Name"); return n[n.IndexOf("_luid", StringComparison.Ordinal)..]; }).Max(x => x.Sum(r => r.Num("UtilizationPercentage") ?? 0)));
            var busy = e.GroupBy(r => r.Str("Name").Split('_') is ["pid", var id, ..] && int.TryParse(id, out var n) ? n : 0).Select(x => (Pid: x.Key, Use: x.Sum(r => r.Num("UtilizationPercentage") ?? 0))).Where(x => x.Pid > 4).OrderByDescending(x => x.Use).FirstOrDefault();
            if (busy.Use >= 10) { var t = Thread(busy.Pid); seen = t is not null; top = Math.Max(top, t ?? 0); }
            var m = Ask($"SELECT DedicatedUsage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUAdapterMemory WHERE Name LIKE '{_gpu.Counter}%'", ct); if (m.Count > 0) vram = m.Sum(r => r.Num("DedicatedUsage") ?? 0) / 1073741824.0;
        }
        var ram = Native.Memory();
        return new(cpu, top, ghz > 0 ? ghz : null, total?.Num("PercentPerformanceLimit"), use, g?.Mhz, g?.MaxMhz, g?.Temperature, g?.PowerPercent, g?.FanRpm, vram, _gpu is null ? null : _gpu.Gpu.Dedicated / 1073741824.0, ram.AvailPhys / 1073741824.0, ram.TotalPhys / 1073741824.0, g?.Limited, seen);
    }
    /// <summary>Hilo más cargado del programa que más usa la gráfica. Windows lo mueve de núcleo, así que mirar solo los núcleos lo ocultaría. null si el programa no permite leerlo.</summary>
    private double? Thread(int pid)
    {
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(pid); var now = new Dictionary<int, TimeSpan>(); var at = System.Diagnostics.Stopwatch.GetTimestamp();
            foreach (System.Diagnostics.ProcessThread t in p.Threads) try { now[t.Id] = t.TotalProcessorTime; } catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            var (old, before, same) = (_threads, _at, _pid == pid); (_threads, _at, _pid) = (now, at, pid); if (!same || now.Count == 0) return null;
            var time = System.Diagnostics.Stopwatch.GetElapsedTime(before, at); return Math.Clamp(now.Where(t => old.ContainsKey(t.Key)).Select(t => 100 * (t.Value - old[t.Key]) / time).DefaultIfEmpty(0).Max(), 0, 100);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
    }
    public static IReadOnlyList<HardwareSample> Watch(TimeSpan time, IProgress<double>? progress, CancellationToken ct)
    {
        using var s = new LiveSensors(); var l = new List<HardwareSample>(); var clock = System.Diagnostics.Stopwatch.StartNew(); ct.WaitHandle.WaitOne(1000);
        while (clock.Elapsed < time) { ct.ThrowIfCancellationRequested(); l.Add(s.Read(ct)); progress?.Report(Math.Min(100, 100 * clock.Elapsed / time)); ct.WaitHandle.WaitOne(1500); }
        ct.ThrowIfCancellationRequested(); return l;
    }
    public void Dispose() => _gpu?.Dispose();
}

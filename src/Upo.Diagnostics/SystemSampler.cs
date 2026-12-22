using System.Diagnostics;
using Upo.Core;
using Upo.Windows;

namespace Upo.Diagnostics;

/// <summary>Mide el estado del equipo sin generar carga. Sirve para comparar antes y después de un cambio.</summary>
public static class SystemSampler
{
    public static IReadOnlyList<Metric> Run(TimeSpan duration, IProgress<double>? progress, CancellationToken ct)
    {
        List<double> cpu = [], ram = [], commit = [], procs = [], disk = [], dpc = []; var s = new Native.CpuSampler(); var clock = Stopwatch.StartNew();
        while (clock.Elapsed < duration)
        {
            ct.WaitHandle.WaitOne(TimeSpan.FromSeconds(2)); ct.ThrowIfCancellationRequested();
            cpu.Add(s.Next()); var m = Native.Memory(); var p = Native.Performance(); ram.Add((m.TotalPhys - m.AvailPhys) / 1073741824.0); commit.Add((double)p.CommitTotal * p.PageSize / 1073741824.0); procs.Add(p.ProcessCount);
            if (Wmi.Query("SELECT PercentIdleTime FROM Win32_PerfFormattedData_PerfDisk_PhysicalDisk WHERE Name='_Total'", ct: ct).FirstOrDefault()?.Num("PercentIdleTime") is { } idle) disk.Add(100 - Math.Min(100, idle));
            if (Wmi.Query("SELECT PercentDPCTime,PercentInterruptTime FROM Win32_PerfFormattedData_PerfOS_Processor WHERE Name='_Total'", ct: ct).FirstOrDefault() is { } i) dpc.Add((i.Num("PercentDPCTime") ?? 0) + (i.Num("PercentInterruptTime") ?? 0));
            progress?.Report(Math.Min(100, 100 * clock.Elapsed / duration));
        }
        var l = new List<Metric>(); void A(string n, string u, List<double> v, bool? h = false) { if (v.Count > 0) l.Add(Measurements.Of(n, u, v, h)); }
        A("Uso de CPU", "%", cpu); A("Memoria en uso", "GB", ram); A("Memoria comprometida", "GB", commit); A("Procesos", "", procs); A("Disco ocupado", "%", disk); A("Interrupciones", "%", dpc);
        return l;
    }
}

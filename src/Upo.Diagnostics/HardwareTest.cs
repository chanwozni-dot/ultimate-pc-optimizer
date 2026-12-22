using Upo.Core;
using Upo.Windows;

namespace Upo.Diagnostics;

/// <summary>Prueba corta de procesador y gráfica con resultados comparables entre sí.</summary>
public static class HardwareTest
{
    public const string Kind = "CPU y GPU"; private static readonly TimeSpan Part = TimeSpan.FromSeconds(6);
    public static IReadOnlyList<Metric> Run(IProgress<(string Text, double Percent)>? progress, CancellationToken ct)
    {
        var l = new List<Metric>(); void Add(string n, string u, IReadOnlyList<double> v) => l.Add(Measurements.Of(n, u, v, true));
        progress?.Report(("Procesador, un núcleo", 0)); Add("Procesador: un núcleo", "Mop/s", HardwareBench.Cpu(1, Part, ct));
        progress?.Report(("Procesador, todos los núcleos", 25)); Add("Procesador: todos los núcleos", "Mop/s", HardwareBench.Cpu(Environment.ProcessorCount, Part, ct));
        progress?.Report(("Gráfica", 50)); using var g = GpuSensor.Open(); if (g is not null) foreach (var s in HardwareBench.Gpu(g.Gpu.Luid, Part, false, ct)) Add(s.Name, s.Unit, s.Values);
        progress?.Report(("Listo", 100)); return l;
    }
}

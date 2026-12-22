namespace Upo.Core;

/// <summary>Media de una magnitud y su variación entre bloques de la misma medición.</summary>
public sealed record Metric(string Name, string Unit, double Mean, double Spread, bool? HigherIsBetter);
public sealed record Measurement(long Id, DateTimeOffset At, string Label, string Kind, double Seconds, IReadOnlyList<Metric> Metrics);
public sealed record MetricDelta(Metric Before, Metric After, string Verdict, bool Clear);

public static class Measurements
{
    public const string System = "Sistema", Fps = "Juego";
    private const int Blocks = 6;

    public static Metric Of(string name, string unit, IReadOnlyList<double> samples, bool? higher)
    {
        var blocks = samples.Chunk(Math.Max(1, (int)Math.Ceiling(samples.Count / (double)Blocks))).Select(b => b.Average()).ToList(); var mean = samples.Average(); var m = blocks.Average();
        return new(name, unit, mean, blocks.Count < 2 ? 0 : Math.Sqrt(blocks.Sum(b => (b - m) * (b - m)) / (blocks.Count - 1)), higher);
    }

    /// <summary>FPS y tiempos de fotograma a partir de los intervalos reales, en milisegundos.</summary>
    public static IReadOnlyList<Metric> FromFrames(IReadOnlyList<double> ms)
    {
        if (ms.Count < 60) throw new InvalidOperationException("Hay menos de 60 fotogramas: no bastan para medir.");
        static double Fps(IEnumerable<double> x) => 1000 / x.Average();
        static double Low(double[] x) => 1000 / x.OrderDescending().Take(Math.Max(1, x.Length / 100)).Average();
        static double P99(double[] x) { var o = x.Order().ToArray(); return o[Math.Min(o.Length - 1, (int)(o.Length * 0.99))]; }
        var all = ms.ToArray(); var parts = all.Chunk((int)Math.Ceiling(all.Length / (double)Blocks)).ToList();
        Metric M(string n, string u, Func<double[], double> f, bool higher) { var v = parts.Select(f).ToList(); var a = v.Average(); return new(n, u, f(all), Math.Sqrt(v.Sum(x => (x - a) * (x - a)) / Math.Max(1, v.Count - 1)), higher); }
        return [M("FPS medios", "FPS", x => Fps(x), true), M("FPS del 1 % más lento", "FPS", Low, true), M("Tiempo de fotograma, percentil 99", "ms", P99, false)];
    }

    /// <summary>Solo se habla de diferencia si supera la variación propia de las dos mediciones y el 3 %.</summary>
    public static IReadOnlyList<MetricDelta> Compare(Measurement before, Measurement after)
    {
        if (before.Kind != after.Kind) throw new InvalidOperationException("No se pueden comparar mediciones de distinto tipo.");
        return before.Metrics.Join(after.Metrics, m => m.Name, m => m.Name, (b, a) =>
        {
            var d = a.Mean - b.Mean; var clear = Math.Abs(d) > b.Spread + a.Spread && Math.Abs(d) > Math.Abs(b.Mean) * 0.03;
            var verdict = !clear ? "Sin diferencia clara: está dentro de la variación normal" : a.HigherIsBetter is not { } h ? (d > 0 ? "Aumentó" : "Bajó") : d > 0 == h ? "Mejoró" : "Empeoró";
            return new MetricDelta(b, a, verdict, clear);
        }).ToList();
    }
}

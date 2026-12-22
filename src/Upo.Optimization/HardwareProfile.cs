using Upo.Core;

namespace Upo.Optimization;

public enum Tier { Unknown, UltraLow, Low, Medium, High }

/// <summary>Clasificación orientativa por el componente más débil. No predice FPS.</summary>
public sealed record HardwareProfile(Tier Tier, IReadOnlyList<string> Limits, IReadOnlyList<string> Unknown)
{
    public string Name => Tier switch { Tier.UltraLow => "Ultra bajo", Tier.Low => "Bajo", Tier.Medium => "Medio", Tier.High => "Alto", _ => "Sin determinar" };
    public bool IsConstrained => Tier is Tier.UltraLow or Tier.Low;

    public static HardwareProfile From(AuditReport a)
    {
        var parts = new List<(Tier Tier, string Text)>(); var unknown = new List<string>();
        if (a.Number("cpu.cores") is { } cores && a.Number("cpu.threads") is { } th)
            parts.Add((cores <= 2 ? Tier.UltraLow : cores <= 4 && th <= 4 ? Tier.Low : cores < 6 ? Tier.Medium : Tier.High, $"Procesador: {cores} núcleos y {th} hilos"));
        else unknown.Add("Procesador");
        if ((a.Number("mem.installed") ?? a.Number("mem.total")) is { } ram)
            parts.Add((ram < 7 ? Tier.UltraLow : ram < 12 ? Tier.Low : ram < 24 ? Tier.Medium : Tier.High, $"Memoria: {ram:0.#} GB"));
        else unknown.Add("Memoria");
        if (a.Data.Get<GpuInfo>() is { Count: > 0 } gpus)
        {
            var g = gpus.OrderBy(x => x.IsIntegratedHeuristic).ThenByDescending(x => x.DedicatedBytes).First(); var gb = g.DedicatedBytes / 1073741824.0;
            parts.Add((g.IsIntegratedHeuristic ? Tier.UltraLow : gb < 3.5 ? Tier.Low : gb < 7.5 ? Tier.Medium : Tier.High, g.IsIntegratedHeuristic ? $"Gráficos: {g.Name} (integrada)" : $"Gráficos: {g.Name}, {gb:0.#} GB"));
        }
        else unknown.Add("Gráficos");
        if (a.Fact("disk.system.media")?.Value is string media && (media == "SSD" || media.StartsWith("HDD"))) parts.Add((media != "SSD" ? Tier.Low : Tier.High, $"Disco del sistema: {media}"));
        else unknown.Add("Disco del sistema");
        // Con datos incompletos no se clasifica: evitaría recomendar por suposición.
        if (unknown.Contains("Procesador") || unknown.Contains("Memoria") || unknown.Contains("Gráficos")) return new(Tier.Unknown, [], unknown);
        var min = parts.Min(p => p.Tier);
        return new(min, min == Tier.High ? [] : parts.Where(p => p.Tier == min).Select(p => p.Text).ToList(), unknown);
    }
}

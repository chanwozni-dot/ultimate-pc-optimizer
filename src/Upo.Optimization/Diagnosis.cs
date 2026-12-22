using System.Text.Encodings.Web;
using System.Text.Json;
using Upo.Core;

namespace Upo.Optimization;

public sealed record LocalPriority(string Id, string Title, string Why, string? Action);

/// <summary>Resume la auditoría para el analista. La versión local funciona sin internet ni clave.</summary>
public static class Diagnosis
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly Category[] Order = [Category.Seguridad, Category.Windows, Category.Almacenamiento, Category.Memoria, Category.Hardware, Category.Gpu, Category.Cpu, Category.Servicios, Category.Aplicaciones, Category.Procesos, Category.Videojuegos, Category.Red];
    private static IEnumerable<Finding> Relevant(AuditSummary s) => s.Catalog.Findings.Where(f => f.State is FindingState.Problem or FindingState.Opportunity or FindingState.Improvable).OrderBy(f => f.State).ThenBy(f => Array.IndexOf(Order, f.Category));

    public static IReadOnlyList<LocalPriority> Local(AuditSummary s, int max = 10) => Relevant(s).Take(max).Select(f => new LocalPriority(f.Id, f.Title, f.Detail, f.ManualAction)).ToList();
    public static IReadOnlySet<string> Ids(AuditSummary s) => Relevant(s).Select(f => f.Id).Concat(s.Catalog.Items.Where(o => o.IsActionable).Select(o => o.Id)).ToHashSet();
    public static string? TitleOf(AuditSummary s, string id) => s.Catalog.Findings.FirstOrDefault(f => f.Id == id)?.Title ?? s.Catalog.Items.FirstOrDefault(o => o.Id == id)?.Definition.Name;

    /// <summary>Contenido exacto que se enviaría. Sin rutas personales, series ni listas de programas o procesos.</summary>
    public static string ToJson(AuditSummary s, Func<string, string> scrub)
    {
        var r = s.Report; string C(string? t) => scrub(t ?? "");
        return JsonSerializer.Serialize(new
        {
            equipo = new { perfil = HardwareProfile.From(r).Name, limitaciones = HardwareProfile.From(r).Limits, procesador = r.Text("cpu.name"), nucleos = r.Text("cpu.cores"), graficos = (r.Data.Get<GpuInfo>() ?? []).Select(g => $"{g.Name}, {g.DedicatedBytes / 1073741824.0:0.#} GB"), memoria = r.Text("mem.installed"), memoria_libre = r.Text("mem.available"), discos = (r.Data.Get<DiskInfo>() ?? []).Select(d => $"{d.Media}, {d.SizeBytes / 1073741824.0:0} GB, salud {d.Health}"), windows = $"{r.Text("os.name")} {r.Text("os.display")}", plan_energia = r.Text("power.scheme") },
            hallazgos = Relevant(s).Select(f => new { id = f.Id, tipo = f.State switch { FindingState.Problem => "problema", FindingState.Opportunity => "oportunidad", _ => "mejorable" }, titulo = C(f.Title), detalle = C(f.Detail), accion = C(f.ManualAction) }),
            optimizaciones = s.Catalog.Items.Where(o => o.IsActionable).Select(o => new { id = o.Id, nombre = C(o.Definition.Name), actual = C(o.Current), propuesto = C(o.Proposed), riesgo = o.Definition.Risk switch { RiskLevel.Low => "bajo", RiskLevel.Medium => "medio", _ => "alto" }, beneficio = C(o.Definition.Benefit) }),
            sin_analizar = r.Modules.SelectMany(m => m.Gaps.Select(g => C($"{m.Name}: {g.What}"))).Take(20)
        }, Json);
    }
}

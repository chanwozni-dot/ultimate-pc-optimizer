using System.Text;
using Upo.Core;
using Upo.Optimization.Rules;

namespace Upo.Optimization;

/// <summary>Reúne el resultado de una auditoría. Cada contador mide una sola cosa.</summary>
public sealed record AuditSummary(AuditLevel Level, AuditReport Report, CatalogResult Catalog, IReadOnlyList<SourceInfo>? Sources)
{
    public IReadOnlyList<(string Label, string Value)> Counters()
    {
        var r = Catalog.Rules; var i = Catalog.Items; int F(params FindingState[] s) => Catalog.Findings.Count(f => s.Contains(f.State)); int Rn(RuleOutcome o) => r.Count(x => x.Outcome == o);
        var l = new List<(string, string)>();
        void Add(string a, long n) => l.Add((a, n.ToString("N0")));
        Add("Datos de los módulos", Report.Modules.Sum(m => m.Facts.Count));
        if (Sources is not null)
        {
            var d = DiscoveryStats.From(Sources);
            Add("Fuentes descubiertas", d.Discovered); Add("Fuentes analizadas", d.Analyzed); Add("Fuentes fallidas", d.Failed); Add("Requieren administrador", d.NeedAdmin); Add("Excluidas a propósito", d.Excluded); Add("Aplazadas a otro nivel", d.Deferred);
            Add("Propiedades descubiertas", d.PropertiesDiscovered); Add("Propiedades consultadas", d.PropertiesRead); Add("Instancias consultadas", d.Instances);
            Add("Datos recopilados", d.Collected); Add("Datos únicos", d.Unique); Add("Datos duplicados", d.Duplicated); Add("Datos no disponibles", d.Missing); Add("Omitidos por privacidad", d.Redacted); Add("Datos fallidos", d.FailedValues);
        }
        Add("Reglas evaluadas", r.Count); Add("Reglas que se cumplen", Rn(RuleOutcome.Matched)); Add("Reglas sin datos suficientes", Rn(RuleOutcome.MissingData)); Add("Reglas no aplicables", Rn(RuleOutcome.NotApplicable)); Add("Reglas con error", Rn(RuleOutcome.Error));
        Add("Problemas detectados", F(FindingState.Problem)); Add("Oportunidades manuales", F(FindingState.Opportunity, FindingState.Improvable));
        Add("Optimizaciones evaluadas", i.Count); Add("Optimizaciones validadas", i.Count(o => o.IsActionable)); Add("Descartadas", i.Count(o => o.State is FindingState.AlreadyOptimal or FindingState.DoNotModify)); Add("Incompatibles", i.Count(o => o.State == FindingState.Incompatible));
        return l;
    }

    /// <summary>Informe legible. Usa la misma protección de datos personales que el descubrimiento.</summary>
    public string ToMarkdown(Func<string, string> scrub)
    {
        var b = new StringBuilder(); void L(string s = "") => b.AppendLine(scrub(s)); static string One(string s) => s.ReplaceLineEndings(" ").Replace("|", "\\|");
        L("# Informe de Ultimate PC Optimizer"); L(); L($"- Fecha: {Report.StartedAt.LocalDateTime:g}"); L($"- Nivel: {Level switch { AuditLevel.Quick => "Rápido", AuditLevel.Deep => "Auditoría profunda", _ => "Análisis especializado" }}"); L($"- Permisos: {(Report.Elevated ? "administrador" : "usuario normal")}"); L("- La auditoría solo leyó información."); L();
        L("## Resumen"); L(); L("| Concepto | Cantidad |"); L("|---|---:|"); foreach (var (k, v) in Counters()) L($"| {k} | {v} |"); L();
        foreach (var (title, st) in new[] { ("Problemas", FindingState.Problem), ("Oportunidades", FindingState.Opportunity), ("Mejorable", FindingState.Improvable), ("Incompatibilidades", FindingState.Incompatible) })
        { var f = Catalog.Findings.Where(x => x.State == st).OrderByDescending(x => x.Category == Category.Seguridad).ToList(); if (f.Count == 0) continue; L($"## {title}"); L(); foreach (var x in f) L($"- **{One(x.Title)}** {One(x.Detail)}{(x.ManualAction is null ? "" : " " + One(x.ManualAction))}"); L(); }
        L("## Optimizaciones aplicables"); L(); var a = Catalog.Items.Where(o => o.IsActionable).ToList(); if (a.Count == 0) L("Ninguna."); foreach (var o in a) L($"- **{One(o.Definition.Name)}** {o.Current} → {o.Proposed}. {One(o.Assessment)}"); L();
        L("## Áreas no analizadas"); L(); foreach (var m in Report.Modules) foreach (var g in m.Gaps) L($"- {m.Name}: {One(g.What)}. {One(g.Reason)}");
        foreach (var g in (Sources ?? []).Where(s => s.State is SourceState.RequiresAdmin or SourceState.Failed or SourceState.TimedOut).GroupBy(s => (s.State, s.Area))) L($"- {g.Key.Area}: {g.Count()} fuentes, {g.Key.State switch { SourceState.RequiresAdmin => "requieren administrador", SourceState.TimedOut => "sin respuesta a tiempo", _ => "con error del proveedor" }}."); L();
        L("## Reglas"); L(); L("| Regla | Resultado | Explicación |"); L("|---|---|---|"); foreach (var r in Catalog.Rules) L($"| {One(r.Rule.Name)} | {Name(r.Outcome)} | {One(r.Explanation)} |");
        return b.ToString();
    }
    public static string Name(RuleOutcome o) => o switch { RuleOutcome.Matched => "Se cumple", RuleOutcome.NotMatched => "No se cumple", RuleOutcome.MissingData => "Faltan datos", RuleOutcome.NotApplicable => "No aplica", _ => "Error" };
}

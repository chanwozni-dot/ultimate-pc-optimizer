using Upo.Core;

namespace Upo.Optimization.Rules;

/// <summary>Datos disponibles para una regla y recogida de sus resultados. Pedir un dato ausente termina en «faltan datos».</summary>
public sealed class RuleContext(RuleDefinition rule, AuditReport report, SettingHandlers handlers, IObservationQuery? observations)
{
    internal List<Finding> Findings { get; } = [];
    internal List<Core.Optimization> Offers { get; } = [];
    internal HashSet<string> Replaced { get; } = [];
    internal string? Note { get; private set; }
    public AuditReport Report { get; } = report;
    public SettingHandlers Handlers { get; } = handlers;
    public HardwareProfile Profile { get; } = HardwareProfile.From(report);

    public IReadOnlyList<T> Need<T>() => Report.Data.Get<T>() ?? throw new MissingDataException($"No se pudo leer: {typeof(T).Name}.");
    public double Num(string key) => Report.Number(key) ?? throw new MissingDataException($"Dato no disponible: {key}.");
    public bool Flag(string key) => Report.Flag(key) ?? throw new MissingDataException($"Dato no disponible: {key}.");
    public IReadOnlyList<Observation> Deep(string source)
    {
        if (observations is null) throw new MissingDataException("Requiere la auditoría profunda.");
        var l = observations.OfSource(source, 200_000);
        return l.Count > 0 ? l : throw new MissingDataException("La fuente no devolvió datos (puede requerir administrador).");
    }
    public void Require(bool ok, string why) { if (!ok) throw new NotApplicableException(why); }
    public void Say(FindingState state, string title, string detail, string? action = null, string? doc = null, string? key = null)
        => Findings.Add(new(rule.Id + (key is null ? "" : ":" + key), rule.Category, state, title, detail, action, doc));
    public void Offer(Core.Optimization o) => Offers.Add(o);
    /// <summary>La correlación sustituye a un hallazgo simple para no contar dos veces el mismo problema.</summary>
    public void Replaces(string findingId) => Replaced.Add(findingId);
    public void Explain(string text) => Note = text;
}

public sealed record Rule(RuleDefinition Definition, Action<RuleContext> Evaluate);

public sealed record CatalogResult(IReadOnlyList<Core.Optimization> Items, IReadOnlyList<string> Errors, IReadOnlyList<RuleResult> Rules, IReadOnlyList<Finding> Findings);

public static class RuleEngine
{
    /// <summary>Evalúa todas las reglas. Un error en una regla no afecta a las demás. ID o cambio repetido se rechaza.</summary>
    public static CatalogResult Run(IReadOnlyList<Rule> rules, AuditReport report, SettingHandlers handlers, IObservationQuery? observations)
    {
        if (rules.GroupBy(r => r.Definition.Id).FirstOrDefault(g => g.Count() > 1) is { } dup) throw new InvalidOperationException("Regla repetida: " + dup.Key);
        var results = new List<RuleResult>(); var items = new List<Core.Optimization>(); var errors = new List<string>(); var replaced = new HashSet<string>();
        var ids = new HashSet<string>(); var targets = new HashSet<(string, string)>();
        foreach (var rule in rules)
        {
            var d = rule.Definition; var c = new RuleContext(d, report, handlers, observations);
            try { rule.Evaluate(c); }
            catch (MissingDataException e) { results.Add(new(d, RuleOutcome.MissingData, e.Message, [], [])); continue; }
            catch (NotApplicableException e) { results.Add(new(d, RuleOutcome.NotApplicable, e.Message, [], [])); continue; }
            catch (Exception e) { var m = ModuleResult.Describe(e); errors.Add($"{d.Name}: {m}"); results.Add(new(d, RuleOutcome.Error, m, [], [])); continue; }
            var ok = new List<Core.Optimization>();
            foreach (var o in c.Offers)
            {
                if (!ids.Add(o.Id)) { errors.Add($"{d.Name}: identificador repetido {o.Id}"); continue; }
                if (o.IsActionable && o.Changes.Any(x => !handlers.IsAllowed(x.Handler, x.Address))) { errors.Add($"{d.Name}: destino no permitido en {o.Id}"); continue; }
                if (o.IsActionable && o.Changes.Any(x => targets.Contains((x.Handler, x.Address.ToUpperInvariant())))) { errors.Add($"{d.Name}: cambio duplicado en {o.Id}"); continue; }
                if (o.IsActionable) foreach (var x in o.Changes) targets.Add((x.Handler, x.Address.ToUpperInvariant()));
                ok.Add(o);
            }
            items.AddRange(ok); replaced.UnionWith(c.Replaced);
            var hit = ok.Any(o => o.IsActionable) || c.Findings.Any(f => f.State is FindingState.Problem or FindingState.Opportunity or FindingState.Improvable or FindingState.Incompatible);
            var actionable = ok.Count(o => o.IsActionable);
            results.Add(new(d, hit ? RuleOutcome.Matched : RuleOutcome.NotMatched, c.Note ?? (hit ? $"Hallazgos: {c.Findings.Count}. Optimizaciones aplicables: {actionable}." : "La condición no se cumple en este equipo."), c.Findings, ok));
        }
        return new(items, errors, results, [.. report.Findings.Where(f => !replaced.Contains(f.Id)), .. results.SelectMany(r => r.Findings).Where(f => !replaced.Contains(f.Id))]);
    }
}

using Upo.Core;
using Upo.Data;
using Upo.Diagnostics;
using Upo.Diagnostics.Discovery;
using Upo.Diagnostics.Modules;
using Upo.Optimization;
using Upo.Windows;

// Auditoría de solo lectura. Opciones: --quick | --deep (predeterminada) | --specialized [--long], --sim, --facts, --sources, --out <informe.md>
Console.OutputEncoding = System.Text.Encoding.UTF8;
bool Has(string a) => args.Contains(a);
var level = Has("--quick") ? AuditLevel.Quick : Has("--specialized") ? AuditLevel.Specialized : AuditLevel.Deep;
using var stop = new CancellationTokenSource(); Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
if (Has("--bench")) { foreach (var m in HardwareTest.Run(null, stop.Token)) Console.WriteLine($"{m.Name}: {m.Mean:N1} {m.Unit} (± {m.Spread:N1})"); return 0; }
if (Has("--live")) { foreach (var x in LiveSensors.Watch(TimeSpan.FromSeconds(10), null, stop.Token)) Console.WriteLine(x); return 0; }
var handlers = WindowsHandlers.Create(); var catalog = Catalog.CreateDefault(); var clock = System.Diagnostics.Stopwatch.StartNew();
try
{
    var report = await AuditEngine.CreateDefault().RunAsync(null, stop.Token); Console.WriteLine($"Módulos: {clock.Elapsed.TotalSeconds:0.0} s");
    if (level == AuditLevel.Specialized) { report = await AuditEngine.ExtendAsync(report, [new SamplingModule(Has("--long") ? SamplingModule.Long : 60)], null, stop.Token); Console.WriteLine($"Medición sostenida: {clock.Elapsed.TotalSeconds:0.0} s"); }
    ObservationStore? store = null; IReadOnlyList<SourceInfo>? sources = null;
    if (level != AuditLevel.Quick) { store = new(Path.Combine(Path.GetTempPath(), "upo-audit", "observaciones.db")); store.Clear(); sources = await DiscoveryEngine.CreateDefault().RunAsync(level, store, null, stop.Token); Console.WriteLine($"Descubrimiento: {clock.Elapsed.TotalSeconds:0.0} s"); }
    var result = catalog.Evaluate(report, handlers, store); var sum = new AuditSummary(level, report, result, sources);
    foreach (var m in report.Modules)
    {
        Console.WriteLine($"[{m.Status}] {m.Name}: {m.Facts.Count} datos en {m.Duration.TotalSeconds:0.0} s");
        if (Has("--facts")) foreach (var f in m.Facts) Console.WriteLine($"    {f.Label}: {f.Display}  <{f.Source}>");
        foreach (var g in m.Gaps) Console.WriteLine($"    NO ANALIZADO {g.What}: {g.Reason}");
    }
    if (Has("--sources")) foreach (var s in sources ?? []) Console.WriteLine($"  {s.State} {s.Id} inst={s.Instances} datos={s.Collected} únicos={s.Unique} {s.Duration.TotalSeconds:0.0}s {s.Note}");
    Console.WriteLine("\nHALLAZGOS"); foreach (var f in result.Findings.OrderBy(f => f.State)) Console.WriteLine($"  [{f.State}] {f.Title}: {f.Detail}");
    Console.WriteLine("\nREGLAS"); foreach (var r in result.Rules) Console.WriteLine($"  {AuditSummary.Name(r.Outcome),-13} {r.Rule.Id}: {r.Explanation}");
    Console.WriteLine("\nOPTIMIZACIONES"); foreach (var o in result.Items.Where(o => o.IsActionable)) Console.WriteLine($"  {o.Definition.Name}: {o.Current} -> {o.Proposed}. {o.Assessment}{(o.Definition.RequiresAdmin ? " [admin]" : "")}{(o.SelectedByDefault ? " [marcada]" : "")}");
    Console.WriteLine("\nRESUMEN"); foreach (var (k, v) in sum.Counters()) Console.WriteLine($"  {k}: {v}");
    Console.WriteLine($"  Tiempo total: {clock.Elapsed.TotalSeconds:0.0} s, memoria: {Environment.WorkingSet / 1048576} MB");
    if (Has("--sim")) foreach (var (n, pc) in Simulator.Presets.Prepend(("Este equipo", Simulator.From(report))))
    {
        Console.WriteLine($"\nSIMULACRO {n}"); foreach (var x in Simulator.Compare(pc)) Console.WriteLine($"  [{x.Fit}] {x.Part}: {x.Yours} | mín. {x.Minimum}. {x.Note}");
        foreach (var x in Simulator.Ladder(pc)) Console.WriteLine($"  {x.Fps:0} FPS {(x.Measured ? "publicado" : "estimado")}: {x.Name}"); Console.WriteLine("  " + Simulator.Verdict(pc)); var sol = Simulator.Solutions(pc); Console.WriteLine($"  {sol.Count} soluciones: " + string.Join(", ", sol.GroupBy(x => x.Who).Select(g => $"{g.Key} {g.Count()}")));
    }
    if (Array.IndexOf(args, "--out") is >= 0 and var i && i + 1 < args.Length) File.WriteAllText(args[i + 1], sum.ToMarkdown(Privacy.Scrub));
    foreach (var e in result.Errors) Console.Error.WriteLine("ERROR " + e);
    return result.Errors.Count == 0 && report.Modules.All(m => m.Status != ModuleStatus.Failed) ? 0 : 1;
}
catch (OperationCanceledException) { Console.Error.WriteLine("Cancelado."); return 2; }

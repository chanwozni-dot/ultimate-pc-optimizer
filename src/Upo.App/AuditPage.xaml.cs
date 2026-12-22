using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Upo.Core;
using Upo.Optimization;

namespace Upo.App;

public sealed record ModuleRow(string Id, string Name, string Status);
public sealed record DetailRow(string Kind, string Title, string Detail, Brush Brush);

public sealed partial class AuditPage : Page
{
    private static AppState S => App.State;
    private string _id = "*";
    private bool _busy;
    public AuditPage() { InitializeComponent(); Loaded += (_, _) => { S.Changed += Render; Render(); }; Unloaded += (_, _) => S.Changed -= Render; }
    private static Brush B(string k) => (Brush)Application.Current.Resources[k];

    private void Render()
    {
        Info.Text = S.Scanning ? "Análisis en curso." : S.Report is null ? "Todavía no hay resultados. Empieza el análisis desde el Panel." : "Cada dato indica su fuente. Lo que no se pudo comprobar aparece como «No analizado».";
        var rows = new List<ModuleRow> { new("*", "Todos los hallazgos", S.Report is null ? "Sin resultados" : $"{S.Summary!.Catalog.Findings.Count} hallazgos"), new("#", "Reglas", S.Summary is null ? "Sin evaluar" : $"{S.Summary.Catalog.Rules.Count} evaluadas, {S.Summary.Catalog.Rules.Count(r => r.Outcome == RuleOutcome.Matched)} se cumplen") };
        rows.AddRange(S.Audit.Modules.Select(m => (m.Id, m.Name)).Concat((S.Report?.Modules ?? []).Select(m => (m.Id, m.Name))).DistinctBy(m => m.Id).Select(m => S.Progress.TryGetValue(m.Id, out var r) ? new ModuleRow(m.Id, m.Name, r.Status == ModuleStatus.Running ? Texts.Of(r.Status) : $"{Texts.Of(r.Status)}, {r.Facts.Count} datos") : new ModuleRow(m.Id, m.Name, S.Scanning ? "En espera" : "Sin analizar")));
        _busy = true; Modules.ItemsSource = rows; Modules.SelectedItem = rows.First(r => r.Id == _id); _busy = false;
        Show();
    }
    private void OnModule(object s, SelectionChangedEventArgs e) { if (!_busy && Modules.SelectedItem is ModuleRow r) { _id = r.Id; Show(); } }
    private void Show()
    {
        if (S.Report is not { } rep) { Details.ItemsSource = null; return; }
        if (_id == "#")
        {
            Details.ItemsSource = S.Summary!.Catalog.Rules.OrderBy(r => r.Outcome).Select(r => new DetailRow(AuditSummary.Name(r.Outcome), r.Rule.Name, $"{r.Explanation}\nCondición: {r.Rule.Condition}.\nFuentes: {r.Rule.Sources}. Identificador: {r.Rule.Id}", r.Outcome switch { RuleOutcome.Matched => B("Warn"), RuleOutcome.Error => B("Bad"), RuleOutcome.NotMatched => B("Good"), _ => B("Muted") })).ToList(); return;
        }
        var ms = rep.Modules.Where(m => _id == "*" || m.Id == _id).ToList();
        var rows = (_id == "*" ? S.Summary!.Catalog.Findings : ms.SelectMany(m => m.Findings)).OrderBy(f => f.State).ThenByDescending(f => f.Category == Category.Seguridad).Select(f => new DetailRow(Texts.Of(f.State), f.Title, string.Join("\n", new[] { f.Detail, f.ManualAction is null ? null : "Qué hacer: " + f.ManualAction, f.Documentation }.OfType<string>()), f.State switch { FindingState.Problem => B("Bad"), FindingState.Opportunity or FindingState.Improvable => B("Warn"), FindingState.AlreadyOptimal => B("Good"), _ => B("Muted") }))
            .Concat(ms.SelectMany(m => m.Gaps).Select(g => new DetailRow("No analizado", g.What, g.Reason, B("Muted"))));
        if (_id == "*") rows = rows.Concat(S.Summary!.Catalog.Errors.Select(x => new DetailRow("Error del catálogo", x, "", B("Bad"))));
        else rows = rows.Concat(ms.SelectMany(m => m.Facts).Select(f => new DetailRow(f.Display.Length > 40 ? "Dato" : f.Display, f.Display.Length > 40 ? $"{f.Label}: {f.Display}" : f.Label, "Fuente: " + f.Source, B("Muted"))));
        Details.ItemsSource = rows.ToList();
    }
}

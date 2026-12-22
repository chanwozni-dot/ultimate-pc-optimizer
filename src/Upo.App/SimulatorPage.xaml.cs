using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Upo.Core;
using Upo.Optimization;

namespace Upo.App;

public sealed record SolutionRow(string Title, string Meta, string Why, string How, string Source);

public sealed partial class SimulatorPage : Page
{
    private static AppState S => App.State;
    private static readonly double[] Rams = [8, 12, 16, 32];
    private bool _filling;
    private IReadOnlyList<Solution> _all = [];
    public SimulatorPage()
    {
        InitializeComponent(); _filling = true;
        PcBox.ItemsSource = Simulator.Presets.Select(p => p.Name).Append(S.Report is null ? "Este equipo (analízalo primero)" : "Este equipo").ToList();
        RamBox.ItemsSource = Rams.Select(r => $"{r:0} GB").ToList(); SticksBox.ItemsSource = new[] { "Uno", "Dos" }; SpeedBox.ItemsSource = new[] { "Apagado", "Activado" }; DiskBox.ItemsSource = new[] { "SSD", "Disco mecánico" };
        WhoBox.ItemsSource = new[] { "Todas" }.Concat(Enum.GetValues<Who>().Select(w => Simulator.Name(w))).ToList(); WhoBox.SelectedIndex = 0; PcBox.SelectedIndex = 0; Load(); _filling = false;
        Loaded += (_, _) => { S.Changed += Render; Render(); }; Unloaded += (_, _) => S.Changed -= Render;
    }
    private bool Mine => PcBox.SelectedIndex == Simulator.Presets.Count;
    private void Load()
    {
        if (Mine) return; var p = Simulator.Presets[PcBox.SelectedIndex].Pc;
        RamBox.SelectedIndex = Math.Max(0, Array.IndexOf(Rams, p.Ram ?? 8)); SticksBox.SelectedIndex = p.Sticks == 1 ? 0 : 1; SpeedBox.SelectedIndex = p.RamSpeed < p.RamRated ? 0 : 1; DiskBox.SelectedIndex = p.Ssd == false ? 1 : 0;
    }
    private SimPc? Current()
    {
        if (Mine) return S.Report is null ? null : Simulator.From(S.Report);
        var p = Simulator.Presets[PcBox.SelectedIndex].Pc;
        return p with { Ram = Rams[RamBox.SelectedIndex], Sticks = SticksBox.SelectedIndex + 1, RamSpeed = SpeedBox.SelectedIndex == 1 ? p.RamRated : p.RamSpeed, Ssd = DiskBox.SelectedIndex == 0 };
    }
    private void Render()
    {
        RamBox.IsEnabled = SticksBox.IsEnabled = SpeedBox.IsEnabled = DiskBox.IsEnabled = !Mine;
        if (Current() is not { } p) { Compare.ItemsSource = Ladder.ItemsSource = null; _all = []; Verdict.Text = "Analiza este equipo desde el Panel, con el nivel Rápido basta."; Show(); return; }
        Compare.ItemsSource = Simulator.Compare(p).Select(r => new Row($"{r.Part}: {r.Fit switch { Fit.Ok => "cumple el mínimo", Fit.Short => "no llega al mínimo", _ => "sin comprobar" }}", $"Equipo: {r.Yours}. Mínimo: {r.Minimum}. Recomendado: {r.Recommended}.{(r.Note.Length > 0 ? "\n" + r.Note : "")}")).ToList();
        Ladder.ItemsSource = Simulator.Ladder(p).Select(s => new Row($"{(s.Measured ? "" : "≈ ")}{s.Fps:0} FPS · {s.Name}", (s.Measured ? "Publicado. " : "Estimado. ") + s.Basis)).ToList();
        Verdict.Text = Simulator.Verdict(p); _all = Simulator.Solutions(p); Show();
    }
    private void Show()
    {
        var l = WhoBox.SelectedIndex <= 0 ? _all : _all.Where(s => (int)s.Who == WhoBox.SelectedIndex - 1).ToList(); if (Mine) l = l.OrderBy(s => s.Catalog is not null && Found(s) is { } i && !i.Any(o => o.IsActionable)).ToList(); Count.Text = $"{l.Count} soluciones";
        Solutions.ItemsSource = l.Select(s => new SolutionRow(s.Title, $"{Simulator.Name(s.Who)} · {Texts.Of(s.Area)} · Importancia {Simulator.Name(s.Weight)}{(Mine ? State(s) : "")}", s.Why, s.How, s.Source is null ? "Recomendación habitual, sin medición publicada." : "Fuente: " + s.Source)).ToList();
    }
    private static List<Core.Optimization>? Found(Solution s) => s.Catalog is null || S.Selection is null ? null : S.Selection.Items.Select(x => x.Value).Where(o => o.Id.StartsWith(s.Catalog, StringComparison.OrdinalIgnoreCase)).ToList();
    /// <summary>En este equipo se dice si hace falta de verdad, según lo que comprobó el catálogo.</summary>
    private static string State(Solution s)
    {
        if (Found(s) is not { } i) return ""; var n = i.Count(o => o.IsActionable);
        return n > 0 ? n == 1 ? " · Disponible aquí" : $" · {n} disponibles aquí" : i.Count == 0 ? " · No detectado aquí" : i.All(o => o.State == FindingState.Incompatible) ? " · No aplicable aquí" : i.Any(o => o.State == FindingState.AlreadyOptimal) ? " · Aquí ya está bien" : " · Aquí se respeta lo configurado";
    }
    private void OnPc(object s, SelectionChangedEventArgs e) { if (_filling) return; _filling = true; Load(); _filling = false; Render(); }
    private void OnPart(object s, SelectionChangedEventArgs e) { if (!_filling) Render(); }
    private void OnFilter(object s, SelectionChangedEventArgs e) { if (!_filling) Show(); }
    private void OnOptimizations(object s, RoutedEventArgs e) => App.Window?.Go("Optimizations");
    private void OnTurbo(object s, RoutedEventArgs e) => App.Window?.Go("Turbo");
}

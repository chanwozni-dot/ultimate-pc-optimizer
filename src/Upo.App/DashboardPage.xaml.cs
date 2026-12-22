using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Upo.Core;
using Upo.Windows;

namespace Upo.App;

public sealed record Row(string Label, string Value);

public sealed partial class DashboardPage : Page
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly Native.CpuSampler _cpu = new();
    private static AppState S => App.State;
    public DashboardPage()
    {
        InitializeComponent();
        Level.SelectedIndex = int.TryParse(S.Db?.GetPreference("nivel"), out var n) && n is >= 0 and <= 3 ? n : 1;
        _timer.Tick += (_, _) => Live();
        Loaded += (_, _) => { S.Changed += Render; Render(); Ram(); _timer.Start(); };
        Unloaded += (_, _) => { S.Changed -= Render; _timer.Stop(); };
    }
    private void Live() { var c = _cpu.Next(); CpuText.Text = $"{c:0} %"; CpuBar.Value = c; Ram(); }
    private void Ram() { var m = Native.Memory(); RamText.Text = $"{(m.TotalPhys - m.AvailPhys) / 1073741824.0:0.0} de {m.TotalPhys / 1073741824.0:0.0} GB"; RamBar.Value = m.Load; }

    private void Render()
    {
        var r = S.Report;
        var done = S.Progress.Values.Count(m => m.Status is not (ModuleStatus.Running or ModuleStatus.Pending));
        ScanButton.Content = S.Scanning ? "Cancelar análisis" : "ANALIZAR TODA MI PC";
        ScanButton.IsEnabled = !S.Applying; Level.IsEnabled = !S.Scanning; var bg = S.Background;
        Bar.Visibility = S.Scanning ? Visibility.Visible : Visibility.Collapsed; Bar.Maximum = bg is null ? S.Audit.Modules.Count : 100; Bar.Value = bg is null ? done : S.BackgroundPercent;
        Title.Text = bg is not null ? "Resultados rápidos listos" : S.Scanning ? "Analizando tu PC" : r is null ? "Analiza tu PC" : "Análisis terminado";
        var gaps = r?.Modules.Sum(m => m.Gaps.Count) ?? 0;
        Subtitle.Text = bg is not null ? $"La auditoría sigue en segundo plano: {bg}. Ya puedes revisar y marcar optimizaciones; podrás aplicarlas al terminar." : S.Scanning ? $"{done} de {S.Audit.Modules.Count} áreas. En curso: {string.Join(", ", S.Progress.Values.Where(m => m.Status == ModuleStatus.Running).Select(m => m.Name))}"
            : S.ScanMessage ?? (r is null && S.DbError is { } de ? de : r is null ? "La auditoría solo lee información. No cambia nada ni la envía fuera del equipo." : S.Sources is { } so && DiscoveryStats.From(so) is var ds ? $"{ds.Unique:N0} datos únicos de {ds.Analyzed:N0} fuentes en {r.Duration.TotalSeconds:0} s. {S.Summary!.Catalog.Rules.Count} reglas evaluadas." : $"{r.Modules.Sum(m => m.Facts.Count):N0} datos leídos en {r.Duration.TotalSeconds:0} s. {gaps} comprobaciones no se pudieron hacer.");
        SummaryCard.Visibility = StatsCard.Visibility = HardwareCard.Visibility = r is null ? Visibility.Collapsed : Visibility.Visible;
        if (r is null) return;
        ProfileText.Text = $"Perfil de hardware: {S.Profile!.Name}";
        LimitText.Text = (S.Profile.Limits.Count > 0 ? "Lo que más limita: " + string.Join("; ", S.Profile.Limits) + ". " : "") + (S.Profile.Unknown.Count > 0 ? "Sin datos de: " + string.Join(", ", S.Profile.Unknown) + ". " : "") + "Clasificación orientativa: no predice FPS.";
        ProblemsButton.Content = $"Ver {S.Summary!.Catalog.Findings.Count(f => f.State == FindingState.Problem)} problemas detectados";
        OptButton.Content = $"Revisar {S.Selection!.Total:N0} optimizaciones";
        Counters.ItemsSource = S.Summary.Counters().Select(c => new Row(c.Label, c.Value)).ToList();
        var gpus = r.Data.Get<GpuInfo>() ?? [];
        Hardware.ItemsSource = new List<Row> {
            new("Procesador", $"{r.Text("cpu.name")} ({r.Text("cpu.cores")} núcleos, {r.Text("cpu.threads")} hilos)"),
            new("Gráficos", gpus.Count == 0 ? "No disponible" : string.Join("\n", gpus.Select(g => $"{g.Name}, {g.DedicatedBytes / 1073741824.0:0.#} GB de VRAM"))),
            new("Memoria", $"{r.Text("mem.installed")} en {r.Text("mem.modules")} módulos"),
            new("Almacenamiento", r.Data.Get<DiskInfo>() is { } d ? string.Join("\n", d.Select(x => $"{x.Name}: {x.Media}, {x.SizeBytes / 1073741824.0:0} GB, salud {x.Health.ToLowerInvariant()}")) : "No disponible"),
            new("Temperaturas", r.Modules.First(m => m.Id == "thermal").Facts is { Count: > 0 } t ? string.Join(", ", t.Select(f => $"{f.Label}: {f.Display}")) : "No disponibles en este equipo"),
            new("Procesos", r.Text("proc.count")), new("Windows", $"{r.Text("os.name")} {r.Text("os.display")} ({r.Text("os.build")})"), new("Plan de energía", r.Text("power.scheme")) };
    }
    private async void OnScan(object s, RoutedEventArgs e) { if (S.Scanning) S.CancelScan(); else { S.Db?.SetPreference("nivel", Level.SelectedIndex.ToString()); await S.ScanAsync((AuditLevel)Math.Min(2, Level.SelectedIndex), seconds: Level.SelectedIndex == 3 ? Upo.Diagnostics.Modules.SamplingModule.Long : 60); } }
    private void OnReport(object s, RoutedEventArgs e)
    {
        try { ReportText.Text = "Informe guardado en " + S.SaveReport(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ReportText.Text = "No se pudo guardar: " + ex.Message; }
    }
    private void OnAudit(object s, RoutedEventArgs e) => App.Window.Go("Audit");
    private void OnOpt(object s, RoutedEventArgs e) => App.Window.Go("Optimizations");
}

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Upo.Core;
using Upo.Diagnostics;
using Upo.Data;
using Upo.Online;
using Upo.Optimization;
using Upo.Windows;

namespace Upo.App;

public sealed record ReqRow(string Label, string Minimum, string Recommended, string Yours);
public sealed record AdviceRow(string Kind, string Title, string Detail);

public sealed partial class GamesPage : Page
{
    private static AppState S => App.State;
    private readonly Dictionary<string, GameRequirements> _req = [];
    private CancellationTokenSource? _cts;
    private IReadOnlyList<GameInfo> _games = [];
    private AuditReport? _shown;
    private GameDetails? _details;
    private readonly GameConfigHandler _config = new();
    public GamesPage() { InitializeComponent(); PresetBox.ItemsSource = Enum.GetValues<GamePreset>().Select(GamePresets.Name).ToList(); Loaded += (_, _) => { S.Changed += Load; Load(); }; Unloaded += (_, _) => { S.Changed -= Load; _cts?.Cancel(); }; }
    private void Load()
    {
        AllButton.IsEnabled = ApplyButton.IsEnabled = !S.Applying && !S.Scanning && S.Engine is not null; AllButton.Visibility = S.Report?.Data.Get<GameInfo>()?.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (S.Report == _shown && _shown is not null) return;
        _shown = S.Report; if (S.Report is { } rep) PresetBox.SelectedIndex = (int)GamePresets.Recommended(rep); _games = S.Report?.Data.Get<GameInfo>()?.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList() ?? [];
        Info.Text = S.Report is null ? "Analiza el equipo desde el Panel para encontrar tus juegos." : _games.Count == 0 ? "No se encontraron juegos de Steam, Epic, GOG, Xbox, EA, Ubisoft, Rockstar, Battle.net ni Riot." : $"{_games.Count} juegos. Se comparan con tu equipo; las recomendaciones son orientativas y no predicen FPS.";
        var keep = (GameList.SelectedItem as ModuleRow)?.Id; var rows = _games.Select(g => new ModuleRow(g.Folder, g.Name, g.Platform + (g.SizeBytes is { } b ? $", {b / 1073741824.0:0.#} GB" : ""))).ToList();
        GameList.ItemsSource = rows; GameList.SelectedItem = rows.FirstOrDefault(r => r.Id == keep) ?? rows.FirstOrDefault();
    }
    private async void OnGame(object s, SelectionChangedEventArgs e)
    {
        if (GameList.SelectedItem is not ModuleRow r || S.Report is not { } report) return;
        _cts?.Cancel(); var cts = _cts = new(); var g = _games.First(x => x.Folder == r.Id); _details = null;
        GameTitle.Text = g.Name; GameInfoText.Text = "Examinando los archivos del juego…"; ReqPanel.Visibility = Visibility.Collapsed; ApplyPanel.Visibility = Visibility.Collapsed; ApplyText.Text = ""; AdviceList.ItemsSource = null; ReqTable.ItemsSource = null; ReqText.Text = "";
        try { var d = await Task.Run(() => GameInspector.Inspect(g, report.Data.Get<DiskInfo>(), cts.Token)); if (cts.IsCancellationRequested) return; _details = d; Show(); }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { if (!cts.IsCancellationRequested) GameInfoText.Text = "No se pudo leer la carpeta del juego: " + ex.Message; }
    }
    private void Show()
    {
        if (_details is not { } d || S.Report is not { } report) return;
        GameInfoText.Text = string.Join("\n", new[] { $"{d.Game.Platform}. Motor: {d.Engine ?? "no identificado"}. Disco: {d.Disk ?? "desconocido"}.", d.Game.Folder, d.Settings.Count > 0 ? "Configuración actual: " + string.Join(", ", d.Settings.Select(x => $"{x.Label} {x.Value}")) : null, d.Partial ? "Tiene demasiados archivos: se examinó solo una parte." : null }.Where(x => x is not null));
        var can = GamePresets.Build(d, GamePreset.Performance, report, _config) is not null; ApplyPanel.Visibility = can ? Visibility.Visible : Visibility.Collapsed;
        if (ApplyText.Text.Length == 0) ApplyText.Text = can ? $"Para este equipo se recomienda «{GamePresets.Name(GamePresets.Recommended(report))}». Se guarda la configuración original y puedes deshacerlo en Historial." : "Este juego se configura desde su propio menú: la aplicación no conoce su formato o el juego aún no creó el archivo.";
        ReqPanel.Visibility = d.Game.StoreId is null ? Visibility.Collapsed : Visibility.Visible;
        var req = d.Game.StoreId is { } id ? _req.GetValueOrDefault(id) : null; ReqButton.IsEnabled = true; ReqButton.Visibility = req is null ? Visibility.Visible : Visibility.Collapsed;
        if (req is not null) { ReqText.Text = $"Publicados en {req.Source}. Los nombres de procesador y gráfica no se puntúan: compáralos tú."; ReqTable.ItemsSource = GameAdvisor.Table(report, req).Select(t => new ReqRow(t.Label, t.Minimum, t.Recommended, t.Yours)).Prepend(new("", "Mínimo", "Recomendado", "Tu equipo")).ToList(); }
        else if (d.Game.StoreId is not null) ReqText.Text = "Se conecta a Steam y solo envía el número del juego.";
        AdviceList.ItemsSource = GameAdvisor.Advise(d, report, req).OrderBy(a => a.Kind).Select(a => new AdviceRow(a.Kind switch { AdviceKind.Limit => "Limitación", AdviceKind.Reduce => "Reducir", AdviceKind.Keep => "Mantener", AdviceKind.Technology => "Tecnología", _ => "Información" }, a.Title, a.Detail)).ToList();
    }
    private async void OnApply(object s, RoutedEventArgs e) { if (_details is { } d && S.Report is { } r && PresetBox.SelectedIndex >= 0) await Apply(GamePresets.Build(d, (GamePreset)PresetBox.SelectedIndex, r, _config) is { } o ? [o] : []); }
    private async void OnAll(object s, RoutedEventArgs e)
    {
        if (S.Report is not { } r || S.Applying) return;
        AllButton.IsEnabled = false; ApplyText.Text = "Buscando la configuración de cada juego…"; var preset = GamePresets.Recommended(r); List<Upo.Core.Optimization> l;
        try { l = await Task.Run(() => _games.Select(g => { try { return GamePresets.Build(GameInspector.Inspect(g, r.Data.Get<DiskInfo>()), preset, r, _config); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; } }).OfType<Upo.Core.Optimization>().DistinctBy(o => o.Id).ToList()); }
        finally { AllButton.IsEnabled = true; }
        await Apply(l);
    }
    private async Task Apply(List<Upo.Core.Optimization> all)
    {
        var l = all.Where(o => o.IsActionable).ToList(); if (S.Engine is null || S.Applying) return;
        if (l.Count == 0) { ApplyText.Text = all.Count == 0 ? "No hay juegos con un formato conocido." : "Ya está todo en ese nivel. No hay nada que cambiar."; return; }
        S.Applying = true; Load(); string text;
        try
        {
            var plan = await Task.Run(() => S.Engine.Prepare(l)); var body = new StackPanel { Spacing = 12 };
            foreach (var i in plan.Items) { body.Children.Add(new TextBlock { Text = i.Optimization.Definition.Name, TextWrapping = TextWrapping.Wrap, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold }); body.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Text = i.BlockReason ?? $"Ahora: {i.Optimization.Current}\nQuedará: {i.Optimization.Proposed}" }); }
            body.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Text = "Cierra los juegos antes de continuar. No se garantiza una cantidad de FPS: mídelos en la sección Medir." });
            var ask = new ContentDialog { XamlRoot = XamlRoot, Title = "Cambiar la configuración gráfica", Content = new ScrollViewer { Content = body, MaxHeight = 420 }, PrimaryButtonText = "Aplicar", CloseButtonText = "Cancelar", IsPrimaryButtonEnabled = plan.ReadyCount > 0, DefaultButton = ContentDialogButton.Close };
            if (await ask.ShowAsync() != ContentDialogResult.Primary) text = "No se cambió nada.";
            else { var res = await S.Engine.ExecuteAsync(plan, false); var ok = res.Items.Count(i => i.Status == OperationStatus.Applied); text = $"{ok} de {res.Items.Count} juegos configurados y verificados. Puedes deshacerlo en Historial." + string.Concat(res.Items.Where(i => i.Status != OperationStatus.Applied).Select(i => $"\n{i.Name}: {i.Message}")); }
        }
        catch (Exception ex) { ErrorLog.Write("gráficos", ex); text = "No se pudo completar: " + ModuleResult.Describe(ex); }
        finally { S.Applying = false; }
        Load(); if (_details is { } d) { try { _details = await Task.Run(() => GameInspector.Inspect(d.Game, S.Report?.Data.Get<DiskInfo>())); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
        ApplyText.Text = text; Show();
    }
    private async void OnRequirements(object s, RoutedEventArgs e)
    {
        if (_details?.Game.StoreId is not { } id) return;
        ReqButton.IsEnabled = false; ReqText.Text = "Consultando Steam…"; var mine = _details;
        string? error = null;
        try { using var http = Http.Create(TimeSpan.FromSeconds(20)); if (await new SteamStore(http).RequirementsAsync(id) is { } r) _req[id] = r; else error = "Steam no publica requisitos para este juego."; }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { error = "No se pudo consultar Steam: " + ex.Message; }
        if (_details != mine) return;
        Show(); if (error is not null) ReqText.Text = error;
    }
}

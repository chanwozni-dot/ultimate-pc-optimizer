using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Upo.Core;
using Upo.Diagnostics;
using Upo.Online;
using Upo.Optimization;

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
    public GamesPage() { InitializeComponent(); Loaded += (_, _) => { S.Changed += Load; Load(); }; Unloaded += (_, _) => { S.Changed -= Load; _cts?.Cancel(); }; }
    private void Load()
    {
        if (S.Report == _shown && _shown is not null) return;
        _shown = S.Report; _games = S.Report?.Data.Get<GameInfo>()?.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList() ?? [];
        Info.Text = S.Report is null ? "Analiza el equipo desde el Panel para encontrar tus juegos." : _games.Count == 0 ? "No se encontraron juegos de Steam, Epic, GOG, Xbox, EA, Ubisoft, Rockstar, Battle.net ni Riot." : $"{_games.Count} juegos. Se comparan con tu equipo; las recomendaciones son orientativas y no predicen FPS.";
        var keep = (GameList.SelectedItem as ModuleRow)?.Id; var rows = _games.Select(g => new ModuleRow(g.Folder, g.Name, g.Platform + (g.SizeBytes is { } b ? $", {b / 1073741824.0:0.#} GB" : ""))).ToList();
        GameList.ItemsSource = rows; GameList.SelectedItem = rows.FirstOrDefault(r => r.Id == keep) ?? rows.FirstOrDefault();
    }
    private async void OnGame(object s, SelectionChangedEventArgs e)
    {
        if (GameList.SelectedItem is not ModuleRow r || S.Report is not { } report) return;
        _cts?.Cancel(); var cts = _cts = new(); var g = _games.First(x => x.Folder == r.Id); _details = null;
        GameTitle.Text = g.Name; GameInfoText.Text = "Examinando los archivos del juego…"; ReqPanel.Visibility = Visibility.Collapsed; AdviceList.ItemsSource = null; ReqTable.ItemsSource = null; ReqText.Text = "";
        try { var d = await Task.Run(() => GameInspector.Inspect(g, report.Data.Get<DiskInfo>(), cts.Token)); if (cts.IsCancellationRequested) return; _details = d; Show(); }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { if (!cts.IsCancellationRequested) GameInfoText.Text = "No se pudo leer la carpeta del juego: " + ex.Message; }
    }
    private void Show()
    {
        if (_details is not { } d || S.Report is not { } report) return;
        GameInfoText.Text = string.Join("\n", new[] { $"{d.Game.Platform}. Motor: {d.Engine ?? "no identificado"}. Disco: {d.Disk ?? "desconocido"}.", d.Game.Folder, d.Settings.Count > 0 ? "Configuración actual: " + string.Join(", ", d.Settings.Select(x => $"{x.Label} {x.Value}")) : null, d.Partial ? "Tiene demasiados archivos: se examinó solo una parte." : null }.Where(x => x is not null));
        ReqPanel.Visibility = d.Game.StoreId is null ? Visibility.Collapsed : Visibility.Visible;
        var req = d.Game.StoreId is { } id ? _req.GetValueOrDefault(id) : null; ReqButton.IsEnabled = true; ReqButton.Visibility = req is null ? Visibility.Visible : Visibility.Collapsed;
        if (req is not null) { ReqText.Text = $"Publicados en {req.Source}. Los nombres de procesador y gráfica no se puntúan: compáralos tú."; ReqTable.ItemsSource = GameAdvisor.Table(report, req).Select(t => new ReqRow(t.Label, t.Minimum, t.Recommended, t.Yours)).Prepend(new("", "Mínimo", "Recomendado", "Tu equipo")).ToList(); }
        else if (d.Game.StoreId is not null) ReqText.Text = "Se conecta a Steam y solo envía el número del juego.";
        AdviceList.ItemsSource = GameAdvisor.Advise(d, report, req).OrderBy(a => a.Kind).Select(a => new AdviceRow(a.Kind switch { AdviceKind.Limit => "Limitación", AdviceKind.Reduce => "Reducir", AdviceKind.Keep => "Mantener", AdviceKind.Technology => "Tecnología", _ => "Información" }, a.Title, a.Detail)).ToList();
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

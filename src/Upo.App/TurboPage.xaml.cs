using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Upo.Core;
using Upo.Data;
using Upo.Optimization;
using Upo.Windows;

namespace Upo.App;

public sealed partial class TurboPage : Page
{
    private static AppState S => App.State;
    private IReadOnlyList<BackgroundApp> _apps = [];
    private IReadOnlyList<(int Width, int Height)> _res = [];
    private AuditReport? _shown;
    private bool _busy, _loaded;
    public TurboPage()
    {
        InitializeComponent(); Loaded += (_, _) => { _loaded = true; S.Changed += Render; Render(); _ = LoadApps(); }; Unloaded += (_, _) => { _loaded = false; S.Changed -= Render; };
    }
    private static IReadOnlyList<string> Games => S.Report?.Data.Get<GameInfo>()?.Select(g => g.Folder).ToList() ?? [];
    private void Render()
    {
        var on = S.Turbo.Active; var ready = S.Report is not null && !S.Scanning && !S.Applying && !_busy;
        Toggle.Content = _busy ? "Un momento…" : on ? "Terminar y restaurar" : "ACTIVAR"; Toggle.IsEnabled = on ? !_busy : ready;
        BackgroundBox.IsEnabled = PowerBox.IsEnabled = ResBox.IsEnabled = Apps.IsEnabled = ForceBox.IsEnabled = AllApps.IsEnabled = RefreshApps.IsEnabled = !on && !_busy;
        Info.Text = on ? "Activo. Abre tu juego: al cerrarlo, todo vuelve a como estaba." : S.Scanning ? "Espera a que termine el análisis." : S.Report is null ? "Primero analiza el equipo desde el Panel, con el nivel Rápido basta." : "Pone toda la PC a trabajar para el juego y restaura lo que cambió al terminar. No toca la configuración de los juegos ni la seguridad de Windows.";
        if (S.TurboLog is { } log) Result.Text = log;
        if (S.Report == _shown) return;
        _shown = S.Report; if (_shown is null) return;
        var gpu = HardwareCeiling.Main(_shown); var shared = gpu?.IsIntegratedHeuristic == true;
        PowerNote.Text = shared ? "Con gráficos integrados, el procesador y la gráfica comparten la energía. Se usa el modo de Windows que los equilibra: forzar la CPU al 100 % restaría FPS." : "Activa el plan Alto rendimiento si está disponible.";
        try { _res = Turbo.LowerResolutions(); } catch (System.ComponentModel.Win32Exception) { _res = []; }
        ResBox.ItemsSource = new[] { "No cambiarla" }.Concat(_res.Select(r => $"{r.Width} × {r.Height}")).ToList(); ResBox.SelectedIndex = shared && _res.Count > 0 ? _res.Count : 0;
        ResNote.Text = _res.Count == 0 ? "La pantalla no ofrece resoluciones menores con la misma proporción." : "Es lo que más alivia a unos gráficos integrados: a 1280 × 720 se dibujan menos de la mitad de los píxeles que a 1920 × 1080. Se ve menos nítido.";
        var c = HardwareCeiling.Of(_shown); CeilingCard.Visibility = c.Count > 0 ? Visibility.Visible : Visibility.Collapsed; Ceiling.ItemsSource = c.Select(x => new Row(x.Title, x.Detail)).ToList();
        _ = LoadApps();
    }
    private async Task LoadApps()
    {
        var g = Games; var l = await Task.Run(() => Turbo.Apps(g)); if (!_loaded) return; _apps = l.Where(a => a.Bytes >= 40 << 20).ToList();
        Apps.ItemsSource = _apps.Select(a => new ModuleRow(a.Path, a.Company is { Length: > 0 } c ? $"{a.Name} ({c})" : a.Name, $"{a.Bytes / 1048576.0:N0} MB en {a.Pids.Count} {(a.Pids.Count == 1 ? "proceso" : "procesos")}")).ToList(); OnApps(this, null);
    }
    private List<BackgroundApp> Chosen => Apps.SelectedItems.OfType<ModuleRow>().Select(r => _apps.First(a => a.Path == r.Id)).ToList();
    private void OnApps(object s, SelectionChangedEventArgs? e) { var c = Chosen; AppsInfo.Text = c.Count == 0 ? "Marca lo que no necesites mientras juegas. Los programas cerrados no se vuelven a abrir solos." : $"{c.Count} marcados: usan unos {c.Sum(a => a.Bytes) / 1073741824.0:0.0} GB. Guarda tu trabajo antes de activar."; }
    private void OnAllApps(object s, RoutedEventArgs e) => Apps.SelectAll();
    private async void OnRefresh(object s, RoutedEventArgs e) => await LoadApps();

    private async void OnToggle(object s, RoutedEventArgs e)
    {
        if (_busy) return;
        if (!S.Turbo.Active && (S.Saver.Active || S.Saver.Pending)) { S.TurboLog = "Detén primero el Ahorro total: los dos modos cambian la prioridad de los mismos procesos."; Render(); return; }
        _busy = true; Render();
        try
        {
            if (S.Turbo.Active) { await S.StopTurboAsync("Modo terminado."); return; }
            (int, int)? res = ResBox.SelectedIndex > 0 ? _res[ResBox.SelectedIndex - 1] : null; var o = new TurboOptions(Chosen, ForceBox.IsChecked == true, PowerBox.IsChecked == true, S.Report is { } r && HardwareCeiling.Main(r)?.IsIntegratedHeuristic == true, BackgroundBox.IsChecked == true, res, Games);
            Result.Text = "Activando…"; await S.StartTurboAsync(o);
            if (res is not null && S.Turbo.Active && !await KeepResolution()) await S.StopTurboAsync("Se restauró la resolución y se terminó el modo.");
        }
        catch (Exception ex) { ErrorLog.Write("modo rendimiento", ex); S.TurboLog = "No se pudo completar: " + ModuleResult.Describe(ex); }
        finally { _busy = false; if (_loaded) { Render(); await LoadApps(); } }
    }
    /// <summary>Si la pantalla quedó ilegible, a los 15 segundos se vuelve atrás sin tocar nada.</summary>
    private async Task<bool> KeepResolution()
    {
        var left = 15; var text = new TextBlock { Text = $"Si no respondes, se restaura en {left} s.", TextWrapping = TextWrapping.Wrap }; var d = new ContentDialog { XamlRoot = XamlRoot, Title = "¿Se ve bien la pantalla?", Content = text, PrimaryButtonText = "Sí, mantener", CloseButtonText = "Restaurar", DefaultButton = ContentDialogButton.Close };
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) }; t.Tick += (_, _) => { text.Text = $"Si no respondes, se restaura en {--left} s."; if (left <= 0) d.Hide(); }; t.Start();
        try { return await d.ShowAsync() == ContentDialogResult.Primary; } finally { t.Stop(); }
    }
}

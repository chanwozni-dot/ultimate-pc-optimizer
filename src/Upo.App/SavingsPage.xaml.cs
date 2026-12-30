using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Upo.Core;
using Upo.Data;
using Upo.Optimization;
using Upo.Windows;

namespace Upo.App;

public sealed partial class SavingsPage : Page
{
    private static AppState S => App.State;
    private bool _busy, _loaded;
    public SavingsPage()
    {
        InitializeComponent();
        Loaded += (_, _) => { _loaded = true; S.Changed += Render; Render(); };
        Unloaded += (_, _) => { _loaded = false; S.Changed -= Render; };
    }
    private static IReadOnlyList<Upo.Core.Optimization> Chosen => SavingsPlan.Select(S.Selection?.Items.Select(i => i.Value) ?? []);

    private void Render()
    {
        var on = S.Saver.Active || S.Saver.Pending;
        var ready = S.Report is not null && !S.Scanning && !S.Applying && !_busy && !S.Turbo.Active;
        Toggle.Content = _busy ? "Un momento…" : on ? "DETENER AHORRO" : "ACTIVAR AHORRO TOTAL";
        Toggle.IsEnabled = !_busy && (on || ready);
        Info.Text = on ? "Activo. Los programas de fondo ya trabajan en modo de ahorro; se revisan cada 20 segundos." : _busy ? "Trabajando…" : S.Turbo.Active ? "Termina primero el modo máximo rendimiento: los dos modos cambian la prioridad de los mismos procesos." : S.Scanning ? "Espera a que termine el análisis." : "Un solo botón: aplica de una vez todos los ajustes de ahorro de CPU, RAM, gráfica y red, y vigila los programas de fondo mientras está activo.";
        if (S.SavingsLog is { } log) Result.Text = log;
        if (S.Report is null) { What.Text = "Pulsa el botón: si aún no hay análisis, la aplicación lo hace primero (nivel rápido) y después aplica los ajustes. Todo se guarda y se puede deshacer."; Counts.ItemsSource = null; return; }
        var c = Chosen;
        int Count(params string[] prefixes) => c.Count(o => prefixes.Any(p => o.Id.StartsWith(p, StringComparison.Ordinal)));
        var rows = new List<Row> {
            new("Ajustes que se aplicarán ahora", $"{c.Count} en total, cada uno con su valor original guardado y comprobado al aplicarlo."),
            new("Edge", $"{Count("lean.edge.", "opt.edge.", "sav.edge.")} directivas: pestañas dormidas, sin procesos al cerrar, sin cargas ni avisos en segundo plano."),
            new("Chrome", $"{Count("lean.chrome.", "opt.chrome.", "sav.chrome.")} directivas: ahorro de memoria, sin procesos al cerrar, sin IA ni sincronización en segundo plano."),
            new("Windows", $"{Count("opt.win.", "sav.win.", "lean.win.")} directivas y preferencias: sin telemetría opcional, sin widgets, sin Copilot, sin búsqueda web, sin contenido en la nube."),
            new("Gráfica y VRAM", $"{Count("windows.visual.")} ajustes: animaciones, sombras, transparencias y efectos visuales fuera; la interfaz deja de ocupar memoria de vídeo."),
            new("Energía", $"{Count("savings.power.saver")} ajuste: plan Economizador cuando está disponible (pide administrador)."),
            new("Programas de fondo", "Vigilancia activa mientras esté encendido: modo de eficiencia, menos prioridad y RAM liberada cada 20 segundos.") };
        What.Text = S.Elevated ? "Se aplica todo lo aplicable a este equipo. Ningún cambio toca seguridad, archivos ni actualizaciones en curso." : "Ahora mismo sin permisos de administrador: lo que requiere administrador quedará bloqueado y se indica en la lista. Ábrela como administrador para aplicarlo todo.";
        Counts.ItemsSource = rows;
    }

    private async void OnToggle(object s, RoutedEventArgs e)
    {
        if (_busy) return; _busy = true; Render();
        try
        {
            if (S.Saver.Active || S.Saver.Pending) { await S.StopSavingsAsync("Ahorro detenido."); return; }
            if (S.Turbo.Active) { Result.Text = "Termina primero el modo máximo rendimiento."; return; }
            if (S.Report is null)
            {
                Result.Text = "Analizando el equipo para saber qué se puede ahorrar…";
                await S.ScanAsync(AuditLevel.Quick);
                if (S.Selection is null) { Result.Text = "No se pudo analizar el equipo. Inténtalo desde el Panel."; return; }
            }
            var chosen = Chosen;
            if (chosen.Count > 0)
            {
                S.Applying = true;
                bool applied;
                try { applied = await ApplyFlow.RunAsync(XamlRoot, chosen, t => Result.Text = t); }
                finally { S.Applying = false; }
                if (!applied) { Result.Text = "No se aplicó ningún cambio."; return; }
            }
            await S.StartSavingsAsync();
            if (!S.Scanning) await S.ScanAsync(AuditLevel.Quick, refresh: true);
        }
        catch (Exception ex) { ErrorLog.Write("ahorro total", ex); Result.Text = "No se pudo completar: " + ModuleResult.Describe(ex); }
        finally { S.Applying = false; _busy = false; if (_loaded) Render(); }
    }
}

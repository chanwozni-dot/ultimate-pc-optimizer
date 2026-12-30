using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Upo.Core;
using Upo.Data;
using Upo.Windows;

namespace Upo.App;

public sealed partial class PotatoPage : Page
{
    private static AppState S => App.State;
    private bool _busy, _loaded;
    private string? _install;
    private bool _detected;
    private IReadOnlyList<FortniteMatch> _matches = [];
    public PotatoPage()
    {
        InitializeComponent();
        Loaded += (_, _) => { _loaded = true; S.Changed += Render; Render(); _ = DetectAsync(); };
        Unloaded += (_, _) => { _loaded = false; S.Changed -= Render; };
    }

    private async Task DetectAsync()
    {
        try { _install = await Task.Run(FortnitePotato.FindInstall); } catch (Exception ex) { ErrorLog.Write("modo potato", ex); _install = null; }
        try { _matches = await Task.Run(() => FortniteStats.History()); } catch (Exception ex) { ErrorLog.Write("modo potato", ex); _matches = []; }
        _detected = true;
        if (_loaded) { Render(); RefreshChanges(); RefreshFps(); }
    }

    private void Render()
    {
        var applied = S.Potato.Applied; var state = S.Potato.ReadState();
        var hasConfig = File.Exists(FortnitePotato.DefaultConfigPath);
        Toggle.Content = _busy ? "Un momento…" : applied ? "RESTAURAR GRÁFICOS ORIGINALES" : "APLICAR MODO POTATO";
        Toggle.IsEnabled = !_busy && _detected && (applied || (_install is not null && hasConfig));
        Info.Text = _busy ? "Trabajando…" : applied ? "Modo Potato activo en Fortnite: gráficos al mínimo, sin tope de FPS y prioridad alta para el juego. Pulsa el botón para volver a tu configuración original." : "Exclusivo para Fortnite: detecta el juego, lleva los gráficos al mínimo y suma ajustes seguros para ganar FPS. Un solo botón; todo se puede restaurar.";
        Install.Text = !_detected ? "Buscando Fortnite en este equipo…" : _install is { } i ? $"Juego detectado en: {i}. Configuración en: {FortnitePotato.DefaultConfigPath}." : "No se encontró Fortnite. Se busca en los registros de Epic Games y en las carpetas habituales (C:\\Fortnite, C:\\Program Files\\Epic Games\\Fortnite, etc.).";
        Config.Text = _detected && _install is not null && !hasConfig ? "Todavía no existe el archivo de configuración: abre Fortnite una vez, ciérralo y vuelve aquí." : "";
        Status.Text = applied && state is not null ? $"Estado: modo Potato aplicado el {state.At:dd/MM/yyyy a las HH:mm}. Abre Fortnite para jugar con los gráficos al mínimo." : "Estado: sin aplicar. Tus ajustes actuales del juego no se han tocado."
            + (S.Elevated ? "" : " Abriste la aplicación sin permisos de administrador: algunas funciones pueden quedar bloqueadas.");
        if (!_detected) return;
        RefreshChanges();
    }

    private void RefreshChanges()
    {
        if (!_detected) return;
        var current = ReadCurrent(FortnitePotato.DefaultConfigPath);
        var rows = FortnitePotato.Changes.Select(c => new Row(c.Name, current.TryGetValue((c.Section, c.Key), out var v) ? $"{v} → {c.Value}" : $"(no estaba) → {c.Value}")).ToList();
        Changes.ItemsSource = rows.Count > 0 ? rows : null;
        var extra = FortnitePotato.EngineChanges.Select(c => new Row(c.Name, $"Engine.ini: {c.Key}={c.Value}"))
            .Concat(FortnitePotato.WindowsTweakNames.Select(n => new Row(n, "Solo Fortnite · se deshace al restaurar")))
            .Concat([new Row("Prioridad alta del juego mientras juegas", "Automático · se aplica al abrir Fortnite")])
            .ToList();
        Extra.ItemsSource = extra;
        Summary.Text = $"Se ponen {FortnitePotato.Changes.Count} valores en la configuración del juego (la izquierda es tu valor actual y la derecha, el valor Potato). Además se añaden {FortnitePotato.EngineChanges.Count} ajustes al motor en Engine.ini y 4 ajustes de Windows y prioridad, solo para Fortnite. Todo se revierte con el botón de restaurar.";
    }

    /// <summary>FPS reales que Fortnite anota en su registro al terminar cada partida.</summary>
    private void RefreshFps()
    {
        if (_matches.Count == 0)
        {
            FpsSummary.Text = "Todavía no hay partidas registradas por Fortnite en este equipo. Cuando termines una partida, aquí aparecerán sus FPS medios reales.";
            FpsList.ItemsSource = null;
            return;
        }
        var best = _matches.Max(m => m.AvgFps); var avg = _matches.Average(m => m.AvgFps);
        FpsSummary.Text = $"Fortnite anota los FPS de cada partida en su registro. Estas son las últimas {_matches.Count}: mejor {best:0.0} FPS, media {avg:0.0} FPS. Compara partidas parecidas (misma zona y duración); una partida corta da un número distinto.";
        FpsList.ItemsSource = _matches.Select(m => new Row($"{m.At.ToLocalTime():dd/MM HH:mm} · {m.AvgFps:0.0} FPS medios", $"{m.Frames:N0} fotogramas · {m.HitchesPerMinute:0.0} tirones por minuto · {m.File}")).ToList();
    }

    /// <summary>Valores actuales del archivo, por sección y clave, para mostrar antes → después.</summary>
    private static Dictionary<(string, string), string> ReadCurrent(string path)
    {
        var map = new Dictionary<(string, string), string>();
        try
        {
            if (!File.Exists(path)) return map;
            var section = "";
            foreach (var line in File.ReadLines(path))
            {
                var t = line.Trim();
                if (t.Length > 1 && t[0] == '[' && t[^1] == ']') { section = t; continue; }
                if (t.Length == 0 || t[0] is ';' or '#') continue;
                var eq = t.IndexOf('=');
                if (eq > 0) map[(section, t[..eq].Trim())] = t[(eq + 1)..].Trim();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { ErrorLog.Write("modo potato", e); }
        return map;
    }

    private async void OnToggle(object s, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true; Render(); Result.Text = "";
        try
        {
            var restored = S.Potato.Applied;
            var text = await Task.Run(() =>
            {
                if (restored)
                {
                    var notes = S.Potato.Restore();
                    FortnitePotato.ResetGamePriority();
                    return "Configuración restaurada. " + string.Join(" ", notes);
                }
                var r = S.Potato.Apply();
                return $"Modo Potato aplicado. {string.Join(" ", r.Notes)} Abre Fortnite para jugar con los gráficos al mínimo.";
            });
            Result.Text = text;
            if (restored) S.StopPotatoWatch(); else S.StartPotatoWatch();
        }
        catch (Exception ex) when (ex is InvalidOperationException or FileNotFoundException or IOException or UnauthorizedAccessException)
        {
            Result.Text = ex.Message; ErrorLog.Write("modo potato", ex);
        }
        catch (Exception ex) { Result.Text = "No se pudo completar: " + ModuleResult.Describe(ex); ErrorLog.Write("modo potato", ex); }
        finally { _busy = false; if (_loaded) Render(); }
    }
}

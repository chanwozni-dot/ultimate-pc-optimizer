using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Upo.Core;
using Upo.Data;
using Upo.Diagnostics;
using Upo.Windows;

namespace Upo.App;

public sealed partial class MeasurePage : Page
{
    private static AppState S => App.State;
    private static CancellationTokenSource? _cts;
    private List<Measurement> _all = [];
    public MeasurePage()
    {
        InitializeComponent(); Loaded += (_, _) => { S.Changed += Buttons; Reload([]); }; Unloaded += (_, _) => { S.Changed -= Buttons; _cts?.Cancel(); };
        if (!S.Elevated) Notice.Text = "Medir FPS requiere abrir la aplicación como administrador (en Privacidad y sistema): Windows lo exige para leer los fotogramas.";
    }
    private void Reload(long[] select)
    {
        if (S.Db is null) { Notice.Text = S.DbError; Buttons(); return; }
        _all = [.. S.Db.MeasurementList()]; var rows = _all.Select(m => new ModuleRow(m.Id.ToString(), m.Label, $"{m.Kind}, {m.At.LocalDateTime:g}")).ToList(); List.ItemsSource = rows;
        foreach (var r in rows.Where(r => select.Contains(long.Parse(r.Id)))) List.SelectedItems.Add(r);
        Buttons(); Show();
    }
    private void Buttons()
    {
        var idle = _cts is null && S.Db is not null && !S.Scanning && !S.Applying;
        SystemButton.IsEnabled = LabelBox.IsEnabled = idle; FpsButton.IsEnabled = idle && S.Elevated; StopButton.Visibility = Bar.Visibility = _cts is null ? Visibility.Collapsed : Visibility.Visible; DeleteButton.IsEnabled = idle && List.SelectedItems.Count > 0;
    }
    private List<Measurement> Chosen => List.SelectedItems.OfType<ModuleRow>().Select(r => _all.First(m => m.Id == long.Parse(r.Id))).OrderBy(m => m.At).ToList();
    private void OnSelect(object s, SelectionChangedEventArgs e) { Buttons(); Show(); }
    private static string V(Metric m) => $"{m.Mean:0.##}{(m.Unit == "" ? "" : " " + m.Unit)} (± {m.Spread:0.##})";
    private void Show()
    {
        var c = Chosen; Results.ItemsSource = null;
        if (c.Count == 1) { ResultTitle.Text = c[0].Label; Results.ItemsSource = c[0].Metrics.Select(m => new Row(m.Name, V(m))).ToList(); }
        else if (c.Count == 2 && c[0].Kind == c[1].Kind) { ResultTitle.Text = $"{c[0].Label} → {c[1].Label}"; Results.ItemsSource = Measurements.Compare(c[0], c[1]).Select(d => new Row($"{d.Before.Name}: {d.Verdict}", $"{V(d.Before)} → {V(d.After)}")).Append(new("Cómo leerlo", "El signo ± indica cuánto osciló el valor durante la medición. Una sola prueba no demuestra la causa: repítela para confirmarlo.")).ToList(); }
        else ResultTitle.Text = c.Count == 0 ? "" : c.Count == 2 ? "Son de distinto tipo y no se pueden comparar" : "Marca una para verla o dos para compararlas";
    }
    private string Named(string fallback) => LabelBox.Text.Trim() is { Length: > 0 } t ? t : fallback;

    private async void OnSystem(object s, RoutedEventArgs e) => await Run(async ct =>
    {
        Notice.Text = "Midiendo. Deja el equipo tal como lo usas normalmente."; Bar.IsIndeterminate = false; var p = new Progress<double>(v => Bar.Value = v);
        var m = await Task.Run(() => SystemSampler.Run(TimeSpan.FromSeconds(60), p, ct)); return [S.Db!.SaveMeasurement(Named("Sistema"), Measurements.System, 60, m)];
    });
    private async void OnFps(object s, RoutedEventArgs e) => await Run(async ct =>
    {
        Bar.IsIndeterminate = false; for (var i = 10; i > 0; i--) { Notice.Text = $"Vuelve al juego. La medición empieza en {i} s."; Bar.Value = 100 - i * 10; await Task.Delay(1000, ct); }
        Notice.Text = "Midiendo fotogramas durante 60 s. Repite siempre la misma escena."; Bar.IsIndeterminate = true;
        var apps = await Task.Run(() => PresentTrace.Capture(TimeSpan.FromSeconds(60), ct));
        // El compositor y esta ventana también presentan fotogramas; no son el juego.
        var games = apps.Where(a => a.Name is not ("dwm" or "UltimatePcOptimizer")).Take(3).ToList(); if (games.Count == 0) throw new InvalidOperationException("Ningún programa mostró fotogramas de DirectX. Los juegos que usan Vulkan u OpenGL no siempre se pueden medir.");
        return games.Select(a => S.Db!.SaveMeasurement($"{Named("FPS")} · {a.Name}", Measurements.Fps, 60, Measurements.FromFrames(a.FrameMs))).Take(1).ToArray();
    });
    private async Task Run(Func<CancellationToken, Task<long[]>> work)
    {
        if (_cts is not null) return;
        using var cts = _cts = new CancellationTokenSource(); Buttons(); long[] ids = [];
        try { ids = await work(cts.Token); Notice.Text = "Medición guardada."; }
        catch (OperationCanceledException) { Notice.Text = "Medición cancelada. No se guardó nada."; }
        catch (Exception ex) { ErrorLog.Write("medición", ex); Notice.Text = "No se pudo medir: " + (ex is InvalidOperationException ? ex.Message : ModuleResult.Describe(ex)); }
        finally { _cts = null; Reload(ids); }
    }
    private void OnStop(object s, RoutedEventArgs e) => _cts?.Cancel();
    private void OnDelete(object s, RoutedEventArgs e) { foreach (var m in Chosen) S.Db!.DeleteMeasurement(m.Id); Reload([]); }
}

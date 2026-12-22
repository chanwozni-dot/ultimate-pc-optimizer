using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Upo.Core;
using Upo.Data;
using Upo.Diagnostics;
using Upo.Optimization;
using Upo.Optimization.Providers;
using Upo.Windows;

namespace Upo.App;

public sealed record HardwareRow(OptRow Row, string Detail);

public sealed partial class HardwarePage : Page
{
    private static AppState S => App.State;
    private static CancellationTokenSource? _work;
    /// <summary>El trabajo es único, pero la página se crea de nuevo al volver: avisa a la que esté a la vista.</summary>
    private static event Action? WorkChanged;
    private CancellationTokenSource? _live;
    private SelectionModel? _model;

    public HardwarePage()
    {
        InitializeComponent();
        Loaded += (_, _) => { S.Changed += Bind; WorkChanged += Buttons; Bind(); Last(); _live = new(); _ = Live(_live.Token); };
        Unloaded += (_, _) => { S.Changed -= Bind; WorkChanged -= Buttons; if (_model is not null) _model.Changed -= Buttons; _model = null; _live?.Cancel(); _work?.Cancel(); };
    }
    private const string None = "No disponible";
    private static string F(double? v, string format, string unit) => v is { } x ? x.ToString(format) + " " + unit : None;

    // ---- En vivo ----
    private async Task Live(CancellationToken ct)
    {
        LiveSensors? s = null;
        try
        {
            s = await Task.Run(() => new LiveSensors()); GpuName.Text = s.GpuName ?? "Gráfica";
            while (!ct.IsCancellationRequested)
            {
                // Con la ventana minimizada o durante una prueba no se gasta nada en refrescar.
                if (App.Window?.Visible == true && _work is null) { var x = await Task.Run(() => s.Read(ct), ct); if (!ct.IsCancellationRequested) Show(x); }
                await Task.Delay(2000, ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { ErrorLog.Write("sensores", ex); Notice.Text = "No se pudieron leer los sensores: " + ModuleResult.Describe(ex); Notice.Visibility = Visibility.Visible; }
        finally { s?.Dispose(); }
    }
    private void Show(HardwareSample x)
    {
        CpuBar.Value = x.Cpu; GpuBar.Value = x.Gpu ?? 0;
        CpuRows.ItemsSource = new List<Row> { new("Uso total", F(x.Cpu, "0", "%")), new("Núcleo o hilo más cargado", F(x.TopCore, "0", "%")), new("Frecuencia media", F(x.CpuGhz, "0.00", "GHz")), new("Límite impuesto por Windows o la placa", x.CpuLimit is { } l ? l >= 100 ? "Ninguno" : $"{l:0} %" : None), new("RAM libre", $"{x.RamFreeGb:0.0} de {x.RamTotalGb:0.0} GB") };
        GpuRows.ItemsSource = new List<Row> { new("Uso 3D", F(x.Gpu, "0", "%")), new("Temperatura", F(x.GpuTemp, "0", "°C")), new("Memoria de vídeo", x.VramGb is { } v ? $"{v:0.0} de {x.VramTotalGb:0.0} GB" : None), new("Frecuencia", F(x.GpuMhz, "0", "MHz")), new("Consumo, sobre su máximo", F(x.GpuPower, "0", "%")), new("Qué la frena ahora", x.GpuLimited is { } why ? "Limitada por " + why : "Nada o sin dato"), new("Ventilador", x.FanRpm is { } f ? $"{f:0} rpm" : "Parado o sin dato") };
    }

    // ---- Trabajo en curso: solo uno a la vez ----
    private async Task Run(ProgressBar bar, TextBlock text, Func<CancellationToken, Task> work)
    {
        if (_work is not null) return; using var cts = _work = new(); bar.Value = 0; bar.Visibility = Visibility.Visible; WorkChanged?.Invoke();
        try { await work(cts.Token); }
        catch (OperationCanceledException) { text.Text = "Cancelado. No se guardó nada."; }
        catch (Exception ex) { ErrorLog.Write("cpu y gpu", ex); text.Text = "No se pudo completar: " + (ex is InvalidOperationException ? ex.Message : ModuleResult.Describe(ex)); }
        finally { _work = null; bar.Visibility = Visibility.Collapsed; WorkChanged?.Invoke(); }
    }
    private void OnStop(object s, RoutedEventArgs e) => _work?.Cancel();

    private async void OnWatch(object s, RoutedEventArgs e) => await Run(WatchBar, WatchText, async ct =>
    {
        WatchRows.ItemsSource = null; for (var i = 10; i > 0; i--) { WatchText.Text = $"Vuelve al juego. Empieza en {i} s."; await Task.Delay(1000, ct); }
        WatchText.Text = "Midiendo durante 45 segundos. Sigue jugando."; var p = new Progress<double>(v => WatchBar.Value = v);
        var l = await Task.Run(() => LiveSensors.Watch(TimeSpan.FromSeconds(45), p, ct)); var r = Bottleneck.Judge(l); WatchText.Text = $"{r.Title}. {r.Detail}";
        static string Join(IReadOnlyList<string> x) => string.Join("\n", x.Select(t => "• " + t));
        WatchRows.ItemsSource = new List<Row> { new("Atención", Join(r.Warnings)), new("Para ganar FPS", Join(r.ForFps)), new("Para ganar calidad", Join(r.ForQuality)) }.Where(x => x.Value.Length > 0).ToList();
    });
    private async void OnBench(object s, RoutedEventArgs e) => await Run(BenchBar, BenchText, async ct =>
    {
        if (S.Db is null) throw new InvalidOperationException(S.DbError); BenchRows.ItemsSource = null;
        var p = new Progress<(string Text, double Percent)>(v => { if (_work is null) return; BenchText.Text = $"Probando: {v.Text}."; BenchBar.Value = v.Percent; });
        var m = await Task.Run(() => HardwareTest.Run(p, ct)); S.Db.SaveMeasurement("Prueba de CPU y GPU", HardwareTest.Kind, 24, m); await Task.Yield(); Last();
    });
    private void Last()
    {
        if (S.Db is null) { BenchText.Text = S.DbError; return; }
        var l = S.Db.MeasurementList().Where(m => m.Kind == HardwareTest.Kind).Take(2).ToList(); static string V(Metric m) => $"{m.Mean:N1} {m.Unit} (± {m.Spread:N1})";
        if (l.Count == 0) { BenchText.Text = "Todavía no hay pruebas."; return; }
        if (l.Count == 1) { BenchText.Text = $"Prueba del {l[0].At.LocalDateTime:g}. Repítela después de un ajuste para compararla."; BenchRows.ItemsSource = l[0].Metrics.Select(m => new Row(m.Name, V(m))).ToList(); return; }
        BenchText.Text = $"Prueba del {l[1].At.LocalDateTime:g} frente a la del {l[0].At.LocalDateTime:g}. El historial completo está en Medir.";
        BenchRows.ItemsSource = Measurements.Compare(l[1], l[0]).Select(d => new Row($"{d.Before.Name}: {d.Verdict}", $"{V(d.Before)} → {V(d.After)}, {100 * (d.After.Mean - d.Before.Mean) / d.Before.Mean:+0.0;-0.0;0.0} %")).ToList();
    }

    // ---- Ajustes ----
    private void Bind()
    {
        if (_model != S.Selection)
        {
            if (_model is not null) _model.Changed -= Buttons; _model = S.Selection; if (_model is not null) _model.Changed += Buttons;
            Settings.ItemsSource = Mine().OrderByDescending(i => i.Value.IsActionable).ThenBy(i => i.Value.Definition.Name, StringComparer.CurrentCulture).Select(i => new HardwareRow(new OptRow(i), i.Value.IsActionable ? $"{i.Value.Assessment} {i.Value.Definition.Benefit} {i.Value.Definition.Risks}" : i.Value.Assessment)).ToList();
        }
        if (S.Report?.Fact("cpu.name")?.Value is string n) CpuName.Text = n.Trim(); Tips(); Buttons();
    }
    private List<SelectableOptimization> Mine() => _model?.Items.Where(i => i.Value.Id.StartsWith(CpuGpuProvider.Prefix, StringComparison.Ordinal) || i.Value.Definition.Category is Category.Cpu or Category.Gpu).ToList() ?? [];
    private void Buttons()
    {
        var idle = _work is null && !S.Scanning && !S.Applying; var mine = Mine(); var can = mine.Count(i => i.Value.IsActionable); var on = mine.Count(i => i.IsSelected);
        WatchButton.IsEnabled = BenchButton.IsEnabled = _work is null && !S.Applying && !S.Scanning; ScanButton.IsEnabled = idle; ApplyButton.IsEnabled = idle && on > 0 && S.Engine is not null;
        WatchStop.Visibility = WatchBar.Visibility; BenchStop.Visibility = BenchBar.Visibility;
        SetText.Text = S.Scanning ? "Analizando el equipo…" : _model is null ? "Analiza el equipo para saber cuáles le convienen." : can == 0 ? $"Se revisaron {mine.Count} ajustes y no hay nada que mejorar: Windows ya está bien configurado aquí." : $"Se revisaron {mine.Count}. Puedes cambiar {can} y hay {on} marcados. Todos se deshacen desde Historial y restauración.";
    }
    private async void OnScan(object s, RoutedEventArgs e) { try { await S.ScanAsync(AuditLevel.Quick); } catch (Exception ex) { ErrorLog.Write("analizar", ex); ApplyText.Text = ModuleResult.Describe(ex); } }
    private async void OnApply(object s, RoutedEventArgs e)
    {
        if (S.Applying || S.Engine is null) return; S.Applying = true; Buttons();
        try
        {
            if (!await ApplyFlow.RunAsync(XamlRoot, Mine().Where(i => i.IsSelected).Select(i => i.Value).ToList(), t => ApplyText.Text = t)) return;
            ApplyText.Text = "Actualizando el análisis…"; S.Applying = false; await S.ScanAsync(AuditLevel.Quick, refresh: true); ApplyText.Text = "Repite la prueba para ver si mejoró. Puedes deshacerlo en Historial y restauración.";
        }
        catch (Exception ex) { ErrorLog.Write("aplicar", ex); ApplyText.Text = "No se pudo completar: " + ModuleResult.Describe(ex); }
        finally { S.Applying = false; Buttons(); }
    }
    private void Tips()
    {
        var g = S.Report is null ? null : HardwareCeiling.Main(S.Report); var l = new List<Row>();
        if (g?.VendorId is null or 0x1002) l.Add(new("AMD Software: Adrenalin", "Radeon Super Resolution sube los FPS en juegos sin FSR. Anti-Lag baja la latencia. Radeon Image Sharpening recupera nitidez."));
        if (g?.VendorId is null or 0x10DE) l.Add(new("Aplicación de NVIDIA", "Image Scaling sube los FPS en juegos sin DLSS. El modo de baja latencia ayuda cuando la gráfica está al 100 %."));
        if (g?.VendorId == 0x10DE)
        {
            l.Add(new("NVIDIA: energía", "En Panel de control > Controlar la configuración 3D, pon «Modo de control de energía» en máximo rendimiento solo para tus juegos."));
            l.Add(new("NVIDIA: fluidez", "Con un monitor compatible, activa G-SYNC. Evita cortes en la imagen sin el retraso de la sincronización vertical."));
            l.Add(new("NVIDIA: calidad", "Prefiere DLSS en Calidad a bajar la resolución. Si te sobran FPS, DLAA mejora el suavizado."));
        }
        if (g?.VendorId is null or 0x8086) l.Add(new("Intel Graphics Software", "Activa XeSS en los juegos que lo ofrezcan y mantén el controlador al día."));
        l.Add(new("En la BIOS", "Activa XMP o EXPO para que la RAM vaya a su velocidad, y Resizable BAR si tu placa y tu gráfica lo admiten."));
        l.Add(new("Temperatura", "Limpia el polvo y revisa la pasta térmica. Un equipo caliente baja su velocidad y ningún ajuste lo compensa."));
        l.Add(new("Overclock y voltajes", "No se incluyen: pueden colgar el equipo y dependen de cada unidad."));
        Manual.ItemsSource = l;
    }
}

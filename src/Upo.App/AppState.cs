using Upo.Core;
using Upo.Data;
using Upo.Diagnostics;
using Upo.Diagnostics.Discovery;
using Upo.Diagnostics.Modules;
using Upo.Optimization;
using Upo.Windows;

namespace Upo.App;

/// <summary>Estado compartido entre pantallas. Todos los eventos se emiten en el hilo de la interfaz.</summary>
public sealed class AppState
{
    private CancellationTokenSource? _cts;
    private bool _applying;
    public Database? Db { get; }
    public string? DbError { get; }
    public ObservationStore? Store { get; private set; }
    public SettingHandlers Handlers { get; } = WindowsHandlers.Create();
    public Catalog Catalog { get; } = Catalog.CreateDefault();
    public AuditEngine Audit { get; } = AuditEngine.CreateDefault();
    public ExecutionEngine? Engine { get; }
    public bool Elevated { get; } = Native.IsElevated();
    public AuditSummary? Summary { get; private set; }
    public AuditReport? Report => Summary?.Report;
    public IReadOnlyList<SourceInfo>? Sources => Summary?.Sources;
    public HardwareProfile? Profile { get; private set; }
    public SelectionModel? Selection { get; private set; }
    public Dictionary<string, ModuleResult> Progress { get; } = [];
    public bool Scanning => _cts is not null;
    /// <summary>Segunda fase: ya hay resultados rápidos y el resto continúa en segundo plano.</summary>
    public string? Background { get; private set; }
    public double BackgroundPercent { get; private set; }
    public bool Applying { get => _applying; set { if (_applying == value) return; _applying = value; Changed?.Invoke(); } }
    public string? ScanMessage { get; private set; }
    public Turbo Turbo { get; } = new(Turbo.DefaultPath);
    public string? TurboLog { get; set; }
    private Microsoft.UI.Xaml.DispatcherTimer? _turboTimer;
    public async Task StartTurboAsync(TurboOptions o)
    {
        TurboLog = string.Join("\n", await Task.Run(() => Turbo.Start(o))); var busy = false;
        _turboTimer = new() { Interval = TimeSpan.FromSeconds(5) };
        _turboTimer.Tick += async (_, _) => { if (busy) return; busy = true; try { if (await Task.Run(Turbo.Tick)) await StopTurboAsync("Cerraste el juego y el modo terminó."); } catch (Exception ex) { ErrorLog.Write("modo rendimiento", ex); } finally { busy = false; } };
        _turboTimer.Start(); Changed?.Invoke();
    }
    public async Task StopTurboAsync(string message)
    {
        _turboTimer?.Stop(); _turboTimer = null; if (!Turbo.Active && !Turbo.Pending) return;
        var p = await Task.Run(Turbo.Stop); TurboLog = message + (p.Count == 0 ? " Energía, prioridades y pantalla restauradas." : " Quedó algo sin restaurar: " + string.Join(" ", p)); Changed?.Invoke();
    }
    /// <summary>Modo Potato para Fortnite: detecta el juego y deja su configuración gráfica al mínimo con copia para restaurar.</summary>
    public FortnitePotato Potato { get; } = FortnitePotato.CreateDefault();
    private Microsoft.UI.Xaml.DispatcherTimer? _potatoTimer;
    /// <summary>Mientras el modo Potato está activo: cada 5 segundos pone el proceso de Fortnite en prioridad alta si se está abriendo o jugando.</summary>
    public void StartPotatoWatch()
    {
        if (_potatoTimer is not null) return;
        _potatoTimer = new() { Interval = TimeSpan.FromSeconds(5) };
        _potatoTimer.Tick += (_, _) => { try { FortnitePotato.BoostGamePriority(); } catch (Exception ex) { ErrorLog.Write("modo potato", ex); } };
        _potatoTimer.Start();
    }
    public void StopPotatoWatch() { _potatoTimer?.Stop(); _potatoTimer = null; }
    /// <summary>Vigilancia del botón Ahorro total: programas de fondo en modo eficiencia y su RAM liberada.</summary>
    public Savings Saver { get; } = new(Savings.DefaultPath);
    public string? SavingsLog { get; set; }
    private Microsoft.UI.Xaml.DispatcherTimer? _savingsTimer;
    public async Task StartSavingsAsync()
    {
        SavingsLog = string.Join("\n", await Task.Run(Saver.Start));
        _savingsTimer?.Stop(); _savingsTimer = new() { Interval = TimeSpan.FromSeconds(20) };
        _savingsTimer.Tick += (_, _) => { try { Saver.Tick(); } catch (Exception ex) { ErrorLog.Write("modo ahorro", ex); } };
        _savingsTimer.Start(); Changed?.Invoke();
    }
    public async Task StopSavingsAsync(string message)
    {
        _savingsTimer?.Stop(); _savingsTimer = null; if (!Saver.Active && !Saver.Pending) return;
        var p = await Task.Run(Saver.Stop); SavingsLog = message + (p.Count == 0 ? " Prioridades de los programas restauradas." : " Quedó algo sin restaurar: " + string.Join(" ", p)); Changed?.Invoke();
    }
    /// <summary>Duplicar FPS: proceso externo Upo.FrameGen.exe que captura la ventana del juego e interpola fotogramas.</summary>
    public FrameBoost Boost { get; } = new();
    private Microsoft.UI.Xaml.DispatcherTimer? _boostTimer;
    public bool StartFrameBoost(long hwnd, int pid, string windowName, int multiplier = 2)
    {
        if (Boost.Running) return true;
        try { Boost.Start(hwnd, pid, windowName, multiplier); }
        catch (Exception ex) { ErrorLog.Write("duplicar fps", ex); Boost.Fail("No se pudo iniciar el generador de fotogramas: " + ex.Message); Changed?.Invoke(); return false; }
        _boostTimer?.Stop();
        _boostTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
        _boostTimer.Tick += (_, _) => { Boost.Refresh(); if (!Boost.Running) { _boostTimer?.Stop(); _boostTimer = null; } Changed?.Invoke(); };
        _boostTimer.Start(); Changed?.Invoke();
        return true;
    }
    public void StopFrameBoost()
    {
        _boostTimer?.Stop(); _boostTimer = null;
        Boost.Stop(); Changed?.Invoke();
    }
    public event Action? Changed;

    public AppState(Database? db, string? error) { Db = db; DbError = error; Engine = db is null ? null : new(Handlers, db, Native.IsElevated); if (Potato.Applied) StartPotatoWatch(); }

    /// <param name="refresh">Tras aplicar cambios: repite los módulos y conserva los datos profundos ya obtenidos.</param>
    public async Task ScanAsync(AuditLevel level, bool refresh = false, int seconds = 60)
    {
        if (Scanning || Applying) return;
        using var cts = _cts = new CancellationTokenSource();
        var old = refresh ? Summary : null; if (old is not null) level = old.Level;
        Progress.Clear(); ScanMessage = null; Changed?.Invoke();
        var published = false;
        try
        {
            var modules = new Progress<ModuleResult>(m => { if (Scanning) { Progress[m.Id] = m; Changed?.Invoke(); } });
            var report = await Audit.RunAsync(modules, cts.Token);
            if (old is not null) { var extra = old.Report.Modules.Where(m => report.Modules.All(x => x.Id != m.Id)).ToList(); var data = new AuditData(); data.Merge(old.Report.Data); data.Merge(report.Data); report = new(report.StartedAt, report.Duration, report.Elevated, report.Modules.Concat(extra).ToList(), data); }
            await PublishAsync(old?.Level ?? AuditLevel.Quick, report, old?.Sources); published = true;
            if (old is null && level != AuditLevel.Quick)
            {
                if (level == AuditLevel.Specialized)
                {
                    Step($"Midiendo el uso del equipo durante {(seconds < 120 ? seconds + " s" : seconds / 60 + " min")}. Úsalo como siempre", 0); report = await AuditEngine.ExtendAsync(report, new IScanModule[] { new SamplingModule(seconds) }, modules, cts.Token);
                    await PublishAsync(AuditLevel.Quick, report, null);
                }
                Step("Descubriendo fuentes de información de Windows", 0);
                await Task.Run(OpenStore);
                var started = System.Diagnostics.Stopwatch.StartNew();
                var progress = new Progress<DiscoveryProgress>(p => { if (Scanning) Step($"{p.Done:N0} de {p.Total:N0} fuentes", 100.0 * p.Done / p.Total); });
                var sources = await Task.Run(() => DiscoveryEngine.CreateDefault().RunAsync(level, Store!, progress, cts.Token));
                await PublishAsync(level, new(report.StartedAt, report.Duration + started.Elapsed, report.Elevated, report.Modules, report.Data), sources);
            }
        }
        catch (OperationCanceledException) { if (!published) Progress.Clear(); ScanMessage = published ? "Auditoría profunda cancelada. Se conservan los resultados rápidos." : "Análisis cancelado. No se guardaron resultados parciales."; }
        catch (Exception ex) { ErrorLog.Write("auditoría", ex); ScanMessage = (published ? "La parte profunda falló; se conservan los resultados rápidos: " : "El análisis falló: ") + ModuleResult.Describe(ex); }
        finally
        {
            // También se guarda cuando solo terminó la parte rápida.
            if (published) try { Db?.SaveAudit(Report!, Summary!.Catalog.Findings.Count(f => f.State == FindingState.Problem), Selection!.Total); } catch (Exception ex) { ErrorLog.Write("guardar auditoría", ex); ScanMessage ??= "El análisis terminó, pero no se pudo guardar en el historial."; }
            _cts = null; Background = null; Changed?.Invoke();
        }
    }
    public void CancelScan() => _cts?.Cancel();
    private void Step(string text, double percent) { (Background, BackgroundPercent) = (text, percent); Changed?.Invoke(); }

    private async Task PublishAsync(AuditLevel level, AuditReport report, IReadOnlyList<SourceInfo>? sources)
    {
        var result = await Task.Run(() => Catalog.Evaluate(report, Handlers, sources is null ? null : Store));
        foreach (var m in report.Modules) Progress[m.Id] = m;
        Selection = new SelectionModel(result.Items, Selection); Profile = HardwareProfile.From(report); Summary = new(level, report, result, sources);
        Changed?.Invoke();
    }
    private void OpenStore()
    {
        // Son datos regenerables: si el archivo está dañado se crea otro.
        try { Store ??= new ObservationStore(ObservationStore.DefaultPath); Store.Clear(); }
        catch (Microsoft.Data.Sqlite.SqliteException ex) { ErrorLog.Write("observaciones", ex); File.Delete(ObservationStore.DefaultPath); Store = new ObservationStore(ObservationStore.DefaultPath); }
    }
    public string SaveReport()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Ultimate PC Optimizer"); Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"informe-{DateTime.Now:yyyyMMdd-HHmmss}.md"); File.WriteAllText(path, Summary!.ToMarkdown(Privacy.Scrub)); return path;
    }
}

public static class Texts
{
    public static string Of(FindingState s) => s switch { FindingState.Problem => "Problema", FindingState.Opportunity => "Oportunidad", FindingState.Improvable => "Mejorable", FindingState.AlreadyOptimal => "Ya optimizado", FindingState.DoNotModify => "No conviene modificar", _ => "Incompatible" };
    public static string Of(RiskLevel r) => r switch { RiskLevel.Low => "Riesgo bajo", RiskLevel.Medium => "Riesgo medio", RiskLevel.High => "Riesgo alto", _ => "No aplicable" };
    public static string Of(BenefitLevel b) => b switch { BenefitLevel.Minor => "Beneficio menor", BenefitLevel.Moderate => "Beneficio moderado", _ => "Beneficio alto" };
    public static string Of(RestartNeed r) => r switch { RestartNeed.None => "Sin reinicio", RestartNeed.AppRestart => "Reabrir la aplicación o el juego", RestartNeed.SignOut => "Efecto en el próximo inicio de sesión", _ => "Reiniciar el equipo" };
    public static string Of(ModuleStatus s) => s switch { ModuleStatus.Pending => "En espera", ModuleStatus.Running => "Analizando", ModuleStatus.Completed => "Completo", ModuleStatus.Partial => "Parcial", ModuleStatus.Unavailable => "No disponible", ModuleStatus.Failed => "Falló", _ => "Cancelado" };
    public static string Of(OperationStatus s) => s switch { OperationStatus.Applied => "Aplicada", OperationStatus.Blocked => "Bloqueada", OperationStatus.FailedRolledBack => "Falló, valor restaurado", OperationStatus.FailedNotRolledBack => "Falló, restauración sin confirmar", OperationStatus.Reverted => "Revertida", OperationStatus.RevertSkipped => "No revertida: cambió después", OperationStatus.RevertFailed => "No se pudo revertir", OperationStatus.Superseded => "Sustituida por otro cambio", _ => "Interrumpida" };
    public static string Of(SourceState s) => s switch { SourceState.Analyzed => "Analizada", SourceState.Truncated => "Analizada en parte", SourceState.Empty => "Sin datos en este equipo", SourceState.RequiresAdmin => "Requiere administrador", SourceState.TimedOut => "Sin respuesta a tiempo", SourceState.Failed => "Falló", SourceState.Excluded => "Excluida a propósito", SourceState.Deferred => "Solo en el nivel especializado", _ => "Descubierta" };
    public static string Of(SourceKind k) => k switch { SourceKind.WmiClass => "Clase WMI/CIM", SourceKind.PerformanceCounters => "Contador de rendimiento", SourceKind.Registry => "Registro", SourceKind.PowerSettings => "Energía", SourceKind.EventChannels => "Eventos", SourceKind.EtwProviders => "ETW", SourceKind.Files => "Archivos", SourceKind.Modules => "Bibliotecas en memoria", SourceKind.Packages => "Paquetes", _ => "Tareas programadas" };
    public static string Of(Category c) => c switch { Category.Gpu => "GPU", Category.Cpu => "Procesador", Category.Red => "Red", _ => c.ToString() };
}

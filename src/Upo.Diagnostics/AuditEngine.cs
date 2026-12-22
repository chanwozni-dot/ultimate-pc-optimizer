using System.Diagnostics;
using Upo.Core;
using Upo.Diagnostics.Modules;
using Upo.Windows;

namespace Upo.Diagnostics;

public sealed class AuditEngine(IReadOnlyList<IScanModule> modules)
{
    public static AuditEngine CreateDefault() => new([
        new CpuModule(), new MemoryModule(), new GpuModule(), new DisplayModule(), new StorageModule(), new BoardModule(), new ThermalModule(), new DriversModule(),
        new SystemModule(), new PowerModule(), new VisualModule(), new FeaturesModule(), new EventsModule(), new ConfigModule(),
        new Modules.ProcessModule(), new ServicesModule(), new TasksModule(), new StartupModule(), new AppsModule(), new NetworkModule(), new SecurityModule(), new GamingModule(), new GamesModule()]);

    public IReadOnlyList<IScanModule> Modules => modules;

    /// <summary>Paralelismo limitado para no competir con el resto del equipo. Un módulo lento o roto no detiene a los demás.</summary>
    public async Task<AuditReport> RunAsync(IProgress<ModuleResult>? progress = null, CancellationToken ct = default)
    {
        var started = DateTimeOffset.Now;
        var clock = Stopwatch.StartNew();
        var data = new AuditData();
        var results = new ModuleResult[modules.Count];
        using var gate = new SemaphoreSlim(Math.Clamp(Environment.ProcessorCount / 2, 1, 4));
        await Task.WhenAll(modules.Select(async (m, i) =>
        {
            await gate.WaitAsync(ct);
            try { results[i] = await RunModule(m, data, progress, ct); }
            finally { gate.Release(); }
        }));
        ct.ThrowIfCancellationRequested();
        return new(started, clock.Elapsed, Native.IsElevated(), results, data);
    }

    /// <summary>Segundo tramo del nivel especializado: añade módulos sin repetir los ya hechos.</summary>
    public static async Task<AuditReport> ExtendAsync(AuditReport first, IReadOnlyList<IScanModule> extra, IProgress<ModuleResult>? progress = null, CancellationToken ct = default)
    {
        var more = await new AuditEngine(extra).RunAsync(progress, ct);
        var data = new AuditData(); data.Merge(first.Data); data.Merge(more.Data);
        return new(first.StartedAt, first.Duration + more.Duration, first.Elevated, [.. first.Modules, .. more.Modules], data);
    }

    private static async Task<ModuleResult> RunModule(IScanModule m, AuditData data, IProgress<ModuleResult>? progress, CancellationToken ct)
    {
        progress?.Report(new(m.Id, m.Name, m.Category) { Status = ModuleStatus.Running });
        var r = new ModuleResult(m.Id, m.Name, m.Category);
        var own = new AuditData(); // un módulo descartado por tiempo no puede aportar datos tarde
        var clock = Stopwatch.StartNew();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var work = Task.Factory.StartNew(() => m.Scan(r, own, cts.Token), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        try
        {
            await work.WaitAsync(m.Timeout, ct);
            data.Merge(own);
            r.Status = r.Gaps.Count == 0 ? ModuleStatus.Completed : r.Facts.Count > 0 ? ModuleStatus.Partial : ModuleStatus.Unavailable;
        }
        catch (TimeoutException)
        {
            cts.Cancel();
            // El hilo podría seguir escribiendo en r: se descarta y se informa como no analizado.
            _ = work.ContinueWith(t => _ = t.Exception, TaskScheduler.Default);
            r = new(m.Id, m.Name, m.Category) { Status = ModuleStatus.Failed };
            r.Gap(m.Name, $"Superó el tiempo máximo de {m.Timeout.TotalSeconds:0} s.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _ = work.ContinueWith(t => _ = t.Exception, TaskScheduler.Default);
            throw;
        }
        catch (Exception ex) { r.Status = ModuleStatus.Failed; r.Gap(m.Name, ModuleResult.Describe(ex)); }
        r.Duration = clock.Elapsed;
        progress?.Report(r);
        return r;
    }
}

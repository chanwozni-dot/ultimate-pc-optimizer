using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Upo.Core;
using Upo.Data;
using Upo.Diagnostics;
using Upo.Diagnostics.Discovery;
using Upo.Online;
using Upo.Optimization;
using Upo.Optimization.Rules;
using Upo.Windows;

namespace UpoTests;

public sealed class AdminFactAttribute : FactAttribute { public AdminFactAttribute() { if (!Native.IsElevated()) Skip = "Requiere administrador; se ejecuta en GitHub Actions."; } }

public sealed class ExtraTests
{
    private sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> f) : HttpMessageHandler
    {
        public List<(HttpRequestMessage M, string Body)> Seen { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage m, CancellationToken ct) { Seen.Add((m, m.Content is null ? "" : await m.Content.ReadAsStringAsync(ct))); return f(m); }
    }
    private static HttpResponseMessage Ok(string s) => new(HttpStatusCode.OK) { Content = new StringContent(s) };
    private static AuditReport Report(Action<ModuleResult, AuditData>? f = null) { var m = new ModuleResult("m", "m", Category.Windows); var d = new AuditData(); f?.Invoke(m, d); return new(DateTimeOffset.Now, TimeSpan.Zero, false, [m], d); }
    private const long G = 1L << 30;
    private static AuditReport Pc(double ram, long vram, uint vendor = 0x1002) => Report((m, d) => { m.Add("mem.installed", "", ram, ""); m.Add("cpu.cores", "", 4, ""); m.Add("cpu.threads", "", 8, ""); d.Set<GpuInfo>([new("GPU", vram, 0, vendor, false, "12_2", null, null)]); });

    // ---- Mediciones ----
    [Fact] public void Calcula_fps_y_peor_uno_por_ciento()
    {
        var f = Enumerable.Repeat(10.0, 990).Concat(Enumerable.Repeat(50.0, 10)).ToList(); var m = Measurements.FromFrames(f);
        Assert.Equal(1000 / 10.4, m[0].Mean, 3); Assert.Equal(20, m[1].Mean, 3); Assert.True(m[0].HigherIsBetter); Assert.Throws<InvalidOperationException>(() => Measurements.FromFrames([1, 2, 3]));
    }
    [Fact] public void No_llama_mejora_a_una_diferencia_dentro_de_la_variacion()
    {
        static Measurement M(double v, double s, string k = "a") => new(1, default, "", k, 60, [new("x", "FPS", v, s, true)]);
        Assert.False(Measurements.Compare(M(60, 5), M(65, 5))[0].Clear); Assert.False(Measurements.Compare(M(60, 0), M(61, 0))[0].Clear);
        Assert.Equal("Mejoró", Measurements.Compare(M(60, 2), M(70, 2))[0].Verdict); Assert.Equal("Empeoró", Measurements.Compare(M(70, 2), M(60, 2))[0].Verdict); Assert.Throws<InvalidOperationException>(() => Measurements.Compare(M(1, 1), M(1, 1, "b")));
    }
    [Fact] public void Guarda_lista_y_borra_mediciones()
    {
        var dir = Directory.CreateTempSubdirectory("upo-test"); try { var db = new Database(Path.Combine(dir.FullName, "a.db")); var id = db.SaveMeasurement("antes", "Sistema", 60, [new("CPU", "%", 5.5, 1, false), new("x", "", 1, 0, null)]); var m = Assert.Single(db.MeasurementList()); Assert.Equal(5.5, m.Metrics[0].Mean); Assert.Null(m.Metrics[1].HigherIsBetter); db.DeleteMeasurement(id); Assert.Empty(db.MeasurementList()); } finally { dir.Delete(true); }
    }
    [Fact] public void El_muestreo_del_sistema_devuelve_valores_reales()
    {
        var m = SystemSampler.Run(TimeSpan.FromSeconds(4), null, default); Assert.Contains(m, x => x.Name == "Uso de CPU" && x.Mean is >= 0 and <= 100); Assert.Contains(m, x => x.Name == "Procesos" && x.Mean > 10); Assert.Contains(m, x => x.Name == "Memoria en uso" && x.Mean > 0.1);
    }
    [Fact] public void Medir_fps_sin_administrador_se_rechaza_con_claridad() { if (!Native.IsElevated()) Assert.Throws<UnauthorizedAccessException>(() => PresentTrace.Capture(TimeSpan.FromSeconds(1), default)); }
    [AdminFact] public async Task Mide_los_fotogramas_reales_de_una_cadena_directx()
    {
        using var stop = new CancellationTokenSource(); var frames = 0; var draw = Task.Factory.StartNew(() => Presenter.Run(16, () => Interlocked.Increment(ref frames), stop.Token), TaskCreationOptions.LongRunning);
        try { var apps = await Task.Run(() => PresentTrace.Capture(TimeSpan.FromSeconds(6), default)); var me = Assert.Single(apps, a => a.Pid == Environment.ProcessId); Assert.True(frames > 60); var fps = Measurements.FromFrames(me.FrameMs)[0].Mean; Assert.InRange(fps, 25, 70); }
        finally { stop.Cancel(); await draw; }
    }
    [Fact] public void El_punto_de_restauracion_sin_permisos_no_se_da_por_creado() { if (!Native.IsElevated()) Assert.Equal(RestorePointState.NeedsAdmin, RestorePoints.Create("prueba").State); }

    // ---- Juegos ----
    [Fact] public void Reconoce_motor_tecnologias_y_configuracion()
    {
        var dir = Directory.CreateTempSubdirectory("upo-juego"); try
        {
            string P(params string[] p) { var f = Path.Combine([dir.FullName, .. p]); Directory.CreateDirectory(Path.GetDirectoryName(f)!); return f; }
            File.WriteAllText(P("juego", "Mundo", "Binaries", "Win64", "Mundo-Win64-Shipping.exe"), ""); File.WriteAllText(P("juego", "Engine", "Binaries", "Win64", "Crash.exe"), ""); File.WriteAllText(P("juego", "Engine", "nvngx_dlss.dll"), ""); File.WriteAllText(P("juego", "libxess.dll"), ""); File.WriteAllText(P("juego", "EasyAntiCheat", "EasyAntiCheat_EOS_Setup.exe"), "");
            File.WriteAllText(P("local", "Mundo", "Saved", "Config", "Windows", "GameUserSettings.ini"), "[ScalabilityGroups]\nsg.ShadowQuality=3\nsg.TextureQuality=2\nLastUserConfirmedResolutionSizeX=1\nOtra=1\n");
            var d = GameInspector.Inspect(new("Mundo", "Steam", Path.Combine(dir.FullName, "juego"), null, null), [new("H", "HDD", "SATA", 1, "", [dir.FullName[..2]])], default, Path.Combine(dir.FullName, "local"));
            Assert.Equal("Unreal Engine", d.Engine); Assert.Equal(["NVIDIA DLSS (escalado)", "Intel XeSS (escalado)"], d.Technologies); Assert.Equal(["Easy Anti-Cheat"], d.AntiCheat); Assert.Equal(2, d.Settings.Count); Assert.Equal("HDD", d.Disk);
            var a = GameAdvisor.Advise(d, Pc(8, 2 * G), null); Assert.Contains(a, x => x.Kind == AdviceKind.Reduce && x.Title == "Sombras: de alta a baja" || x.Title == "Sombras: de épica a baja"); Assert.DoesNotContain(a, x => x.Kind == AdviceKind.Technology && x.Title.Contains("DLSS")); Assert.Contains(a, x => x.Kind == AdviceKind.Technology && x.Title.Contains("XeSS")); Assert.Contains(a, x => x.Kind == AdviceKind.Limit && x.Title.Contains("disco mecánico"));
            Assert.DoesNotContain(a, x => (x.Title + x.Detail).Contains("% más FPS"));
        }
        finally { dir.Delete(true); }
    }
    [Fact] public void Compara_la_memoria_con_los_requisitos_publicados()
    {
        var d = new GameDetails(new("J", "Steam", @"C:\J", null, null), null, [], [], [], null, "SSD", false); var r = new GameRequirements("J", [("Memoria", "12 GB de RAM"), ("Gráficos", "GTX 1060 6GB")], [("Memoria", "16 GB de RAM")], "");
        Assert.Contains(GameAdvisor.Advise(d, Pc(8, 8 * G), r), x => x.Title.StartsWith("Falta memoria")); Assert.Contains(GameAdvisor.Advise(d, Pc(12, 8 * G), r), x => x.Title.StartsWith("Memoria por debajo")); Assert.DoesNotContain(GameAdvisor.Advise(d, Pc(16, 8 * G), r), x => x.Title.Contains("emoria") && x.Kind == AdviceKind.Limit);
        Assert.Equal(0.5, GameAdvisor.Gb("512 MB")); Assert.Null(GameAdvisor.Gb("mucha")); Assert.Equal("GTX 1060 6GB", GameAdvisor.Table(Pc(8, G), r).Single(x => x.Label == "Gráficos").Minimum);
    }
    [Fact] public async Task Lee_los_requisitos_de_steam_y_solo_envia_el_numero()
    {
        var f = new Fake(_ => Ok("""{"10":{"success":true,"data":{"name":"J","pc_requirements":{"minimum":"<strong>M\u00ednimo:</strong><br><ul><li>Requiere 64 bits<br></li><li><strong>Memoria:</strong> 12 GB de RAM<br></li><li><strong>SO *:</strong> Windows&nbsp;10</li></ul>"}}}}""")); using var h = new HttpClient(f);
        var r = await new SteamStore(h).RequirementsAsync("10"); Assert.Equal([("Memoria", "12 GB de RAM"), ("SO", "Windows 10")], r!.Minimum); Assert.Equal("https://store.steampowered.com/api/appdetails?appids=10&l=spanish&filters=basic", f.Seen[0].M.RequestUri!.ToString());
        await Assert.ThrowsAsync<ArgumentException>(() => new SteamStore(h).RequirementsAsync("10&x=1")); using var none = new HttpClient(new Fake(_ => Ok("""{"10":{"success":true,"data":{"name":"J","pc_requirements":[]}}}"""))); Assert.Null(await new SteamStore(none).RequirementsAsync("10"));
    }

    // ---- Actualizaciones ----
    private static string ReleaseJson(byte[] file, string? hash = null, string host = "https://github.com/" + Updater.Repository + "/releases/download/v9.1.0/") => JsonSerializer.Serialize(new { tag_name = "v9.1.0", body = "notas", html_url = "p", assets = new[] { new { name = "UltimatePcOptimizer-9.1.0-setup.exe", browser_download_url = host + "a-setup.exe", size = file.Length, digest = "sha256:" + (hash ?? Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant()) } } });
    [Fact] public async Task Descarga_solo_si_la_huella_coincide()
    {
        var file = Encoding.UTF8.GetBytes("instalador"); using var h = new HttpClient(new Fake(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(file) })); var r = Updater.Parse(ReleaseJson(file)); Assert.True(Updater.IsNewer(r, new(0, 2, 0, 0))); Assert.False(Updater.IsNewer(r, new(9, 1, 0, 0)));
        var p = await new Updater(h).DownloadAsync(r); Assert.Equal(file, File.ReadAllBytes(p)); File.WriteAllText(p, "cambiado"); Assert.Throws<InvalidDataException>(() => Updater.Launch(p, r.Sha256!)); Directory.Delete(Path.GetDirectoryName(p)!, true);
        await Assert.ThrowsAsync<InvalidDataException>(() => new Updater(h).DownloadAsync(Updater.Parse(ReleaseJson(file, new string('a', 64))))); Assert.Null(Updater.Parse(ReleaseJson(file, host: "https://otro.example/")).InstallerUrl);
    }

    // ---- Asistente ----
    private static string Reply(object advice, string stop = "end_turn") => JsonSerializer.Serialize(new { stop_reason = stop, content = new object[] { new { type = "thinking", thinking = "" }, new { type = "text", text = JsonSerializer.Serialize(advice) } } });
    [Fact] public async Task El_asistente_descarta_lo_que_no_esta_en_el_catalogo()
    {
        var f = new Fake(_ => Ok(Reply(new { resumen = "r", prioridades = new object[] { new { motivo = "m", precaucion = (string?)null, id = "ok" }, new { motivo = "borra todo", precaucion = "x", id = "format c:" } }, contradicciones = Array.Empty<string>() }))); using var h = new HttpClient(f);
        var a = await new ClaudeAdvisor(h).AskAsync("clave", "claude-opus-5-6", "{\"x\":1}", null, new HashSet<string> { "ok" }); Assert.Equal("ok", Assert.Single(a.Priorities).Id); Assert.Equal(1, a.Rejected);
        var (m, body) = f.Seen[0]; Assert.Equal("api.anthropic.com", m.RequestUri!.Host); Assert.Equal("Bearer clave", m.Headers.Authorization!.ToString()); Assert.DoesNotContain("clave", body); using var j = JsonDocument.Parse(body); Assert.False(j.RootElement.GetProperty("output_config").GetProperty("format").GetProperty("schema").GetProperty("additionalProperties").GetBoolean()); Assert.False(j.RootElement.TryGetProperty("tools", out _));
    }
    [Theory, InlineData("refusal"), InlineData("max_tokens"), InlineData("schema_enforcement_failed")] public void Una_respuesta_incompleta_no_se_muestra(string stop) => Assert.Throws<InvalidDataException>(() => ClaudeAdvisor.Parse(Reply(new { }, stop), new HashSet<string>()));
    [Fact] public async Task Una_clave_incorrecta_se_explica() { using var h = new HttpClient(new Fake(_ => new(HttpStatusCode.Unauthorized) { Content = new StringContent("{}") })); Assert.Contains("clave", (await Assert.ThrowsAsync<HttpRequestException>(() => new ClaudeAdvisor(h).AskAsync("k", "m", "{}", null, new HashSet<string>()))).Message); }
    [Fact] public void El_diagnostico_enviado_no_contiene_datos_personales()
    {
        var rep = Report((m, d) => { m.Report("p", FindingState.Problem, "Título", $@"C:\Users\{Environment.UserName}\x S-1-5-21-1-2-3-1001 en {Environment.MachineName}"); d.Set<InstalledApp>([new("ProgramaPrivado", null, null, null)]); }); var s = new AuditSummary(AuditLevel.Quick, rep, new Catalog([]).Evaluate(rep, WindowsHandlers.Create()), null);
        var j = Diagnosis.ToJson(s, Privacy.Scrub); Assert.Contains("\"id\": \"p\"", j); Assert.DoesNotContain("S-1-5-21-1", j); Assert.DoesNotContain("ProgramaPrivado", j); if (Environment.UserName.Length >= 3) Assert.DoesNotContain(Environment.UserName, j, StringComparison.OrdinalIgnoreCase); Assert.Equal("p", Assert.Single(Diagnosis.Local(s)).Id); Assert.Contains("p", Diagnosis.Ids(s));
    }

    // ---- Descubrimiento ampliado ----
    [Theory, InlineData(@"C:\Program Files\A\a.exe", @"C:\Program Files\A\x\b.dll", true), InlineData(@"C:\Program Files\A\a.exe", @"C:\Program Files\B\b.dll", false), InlineData(@"D:\steamapps\common\J\j.exe", @"D:\steamapps\common\K\k.dll", false), InlineData(@"C:\Users\u\AppData\Local\P\p.exe", @"C:\Users\u\AppData\Local\Q\q.dll", false)]
    public void Distingue_bibliotecas_propias_de_ajenas(string exe, string dll, bool same) => Assert.Equal(same, SoftwareRules.SameApp(exe, dll));
    private sealed class Memory : IObservationSink { public List<Observation> All { get; } = []; public void Write(IReadOnlyList<Observation> b) { lock (All) All.AddRange(b); } }
    [Fact] public async Task Las_fuentes_nuevas_leen_este_equipo()
    {
        var m = new Memory(); var s = await new DiscoveryEngine([new SystemFilesConnector(), new LoadedModulesConnector(), new PackagesConnector(), new EventStatsConnector()]).RunAsync(AuditLevel.Deep, m);
        Assert.True(s.Single(x => x.Name == SystemFilesConnector.Drivers).Unique > 100); Assert.True(s.Single(x => x.Kind == SourceKind.Modules).Unique > 20); Assert.Equal(SourceState.Deferred, s.Single(x => x.Name.StartsWith("Bibliotecas y")).State); Assert.DoesNotContain(s, x => x.State == SourceState.Failed);
    }
}

/// <summary>Presenta fotogramas reales con el dispositivo por software de Direct3D, sin ventana.</summary>
internal static unsafe class Presenter
{
    [DllImport("d3d11.dll")] private static extern int D3D11CreateDevice(nint adapter, int type, nint sw, uint flags, nint levels, uint n, uint sdk, out nint device, nint level, nint ctx);
    private static nint Query(nint o, Guid g, int slot = 0) { nint r; var h = ((delegate* unmanaged<nint, Guid*, nint*, int>)(*(void***)o)[slot])(o, &g, &r); Marshal.ThrowExceptionForHR(h); return r; }
    public static void Run(int everyMs, Action onFrame, CancellationToken ct)
    {
        Marshal.ThrowExceptionForHR(D3D11CreateDevice(0, 5, 0, 0x20, 0, 0, 7, out var dev, 0, 0));
        var dxgi = Query(dev, new("54ec77fa-1377-44e6-8c32-88fd5f44c84c")); nint adapter; Marshal.ThrowExceptionForHR(((delegate* unmanaged<nint, nint*, int>)(*(void***)dxgi)[7])(dxgi, &adapter));
        var factory = Query(adapter, new("50c83a1c-e072-4c48-87b0-3630fa36a6d0"), 6); var desc = stackalloc uint[12] { 64, 64, 87, 0, 1, 0, 0x20, 2, 0, 3, 1, 0 }; nint chain;
        Marshal.ThrowExceptionForHR(((delegate* unmanaged<nint, nint, uint*, nint, nint*, int>)(*(void***)factory)[24])(factory, dev, desc, 0, &chain));
        while (!ct.IsCancellationRequested) { Marshal.ThrowExceptionForHR(((delegate* unmanaged<nint, uint, uint, int>)(*(void***)chain)[8])(chain, 0, 0)); onFrame(); Thread.Sleep(everyMs); }
        foreach (var o in new[] { chain, factory, adapter, dxgi, dev }) Marshal.Release(o);
    }
}

/// <summary>Modifica Windows de verdad. Solo se activa en las máquinas desechables de GitHub Actions, nunca en un equipo personal.</summary>
public sealed class DisposableMachineFactAttribute : FactAttribute { public DisposableMachineFactAttribute() { if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true" || Environment.GetEnvironmentVariable("UPO_REAL_CHANGES") != "1") Skip = "Modifica Windows; solo se ejecuta en GitHub Actions."; } }

public sealed class RealChangesTests(Xunit.Abstractions.ITestOutputHelper log)
{
    [DisposableMachineFact] public async Task Aplica_verifica_y_revierte_cambios_reales()
    {
        var dir = Directory.CreateTempSubdirectory("upo-real"); var h = WindowsHandlers.Create(); var db = new Database(Path.Combine(dir.FullName, "a.db")); var engine = new ExecutionEngine(h, db, Native.IsElevated);
        var before = Catalog.CreateDefault().Evaluate(await AuditEngine.CreateDefault().RunAsync(null, default), h).Items.Where(o => o.IsActionable).ToList(); Assert.NotEmpty(before);
        var plan = engine.Prepare(before); foreach (var i in plan.Items) log.WriteLine($"{i.Optimization.Id}: {i.Optimization.Current} -> {i.Optimization.Proposed} {i.BlockReason}"); Assert.True(plan.ReadyCount > 0);
        var res = await engine.ExecuteAsync(plan, true); foreach (var i in res.Items) log.WriteLine($"aplicar {i.Id}: {i.Status} {i.Message}");
        var done = res.Items.Where(i => i.Status == OperationStatus.Applied).Select(i => i.Id).ToHashSet(); Assert.Equal(plan.ReadyCount, done.Count);
        var back = await engine.RevertAsync(db.Entries(res.SessionId!)); foreach (var r in back) log.WriteLine($"revertir {r.Name}: {r.Status} {r.Message}"); Assert.All(back, r => Assert.Equal(OperationStatus.Reverted, r.Status));
        var after = Catalog.CreateDefault().Evaluate(await AuditEngine.CreateDefault().RunAsync(null, default), h).Items.ToDictionary(o => o.Id);
        foreach (var o in before.Where(o => done.Contains(o.Id))) Assert.Equal(o.Current, after[o.Id].Current);
    }
    [DisposableMachineFact] public void El_punto_de_restauracion_informa_el_resultado_real() { var r = RestorePoints.Create("Ultimate PC Optimizer (prueba)"); log.WriteLine($"{r.State}: {r.Message}"); Assert.NotEqual(RestorePointState.NeedsAdmin, r.State); Assert.NotEmpty(r.Message); }
}

public sealed class TurboTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("upo-turbo"); private readonly List<System.Diagnostics.Process> _own = [];
    public void Dispose() { foreach (var p in _own) { if (!p.HasExited) p.Kill(); p.Dispose(); } Thread.Sleep(300); for (var i = 0; i < 20; i++) { try { _dir.Delete(true); return; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(300); } } }
    private string State => Path.Combine(_dir.FullName, "estado.json");
    /// <summary>Un proceso propio de la prueba, copiado a una carpeta que hace de instalación.</summary>
    private System.Diagnostics.Process Child(string folder)
    {
        var d = Directory.CreateDirectory(Path.Combine(_dir.FullName, folder)); var exe = Path.Combine(d.FullName, folder + ".exe"); File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), exe, true);
        var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "-n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!; _own.Add(p); Thread.Sleep(400); return p;
    }
    private static TurboOptions None(params string[] games) => new([], false, false, false, false, null, games);

    [Fact] public void Solo_ofrece_programas_que_se_pueden_tocar()
    {
        var a = Child("programa"); var g = Child("juego"); var folder = Path.GetDirectoryName(g.MainModule!.FileName)!; var l = Turbo.Apps([folder]);
        Assert.Contains(l, x => x.Pids.Contains(a.Id)); Assert.DoesNotContain(l, x => x.Pids.Contains(g.Id) || x.Pids.Contains(Environment.ProcessId)); Assert.DoesNotContain(l, x => x.Path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\", StringComparison.OrdinalIgnoreCase) || x.Name is "steam" or "Discord" || Vendors.IsProtected(x.Name, x.Path, x.Company));
    }
    [Fact] public void Cerrar_no_fuerza_salvo_que_se_pida()
    {
        var p = Child("sinventana"); var app = Turbo.Apps([]).Single(x => x.Pids.Contains(p.Id)); Assert.Equal(["sinventana"], Turbo.Close([app], false)); Assert.False(p.HasExited); Assert.Empty(Turbo.Close([app], true)); Assert.True(p.WaitForExit(2000));
    }
    [Fact] public void Restaura_tras_un_cierre_inesperado_y_no_toca_un_pid_reutilizado()
    {
        var p = Child("fondo"); var q = Child("otro"); p.PriorityClass = q.PriorityClass = System.Diagnostics.ProcessPriorityClass.BelowNormal; const int normal = (int)System.Diagnostics.ProcessPriorityClass.Normal;
        File.WriteAllText(State, JsonSerializer.Serialize(new TurboState(DateTimeOffset.Now, null, null, null, null, false, [new(p.Id, p.StartTime.Ticks, normal), new(q.Id, 1, normal)]))); var t = new Turbo(State);
        Assert.True(t.Pending); Assert.Empty(t.Stop()); p.Refresh(); q.Refresh(); Assert.Equal(System.Diagnostics.ProcessPriorityClass.Normal, p.PriorityClass); Assert.Equal(System.Diagnostics.ProcessPriorityClass.BelowNormal, q.PriorityClass); Assert.False(t.Pending);
    }
    [Fact] public void Detecta_cuando_el_juego_se_abre_y_se_cierra()
    {
        var t = new Turbo(State); var folder = Path.Combine(_dir.FullName, "partida"); t.Start(None(folder)); Assert.True(t.Active); Assert.True(File.Exists(State)); Assert.False(t.Tick());
        var g = Child("partida"); Assert.False(t.Tick()); Assert.True(t.GameSeen); g.Kill(); g.WaitForExit(); Thread.Sleep(200); Assert.True(t.Tick()); Assert.Empty(t.Stop()); Assert.False(t.Active); Assert.False(File.Exists(State));
    }
    [Fact] public void La_vigilancia_casi_no_consume()
    {
        var t = new Turbo(State); t.Start(None(@"Z:\nada")); t.Tick(); var c = System.Diagnostics.Stopwatch.StartNew(); for (var i = 0; i < 10; i++) t.Tick(); Assert.True(c.ElapsedMilliseconds < 1000, $"{c.ElapsedMilliseconds} ms"); t.Stop();
    }
    [Fact] public void Explica_los_frenos_de_los_graficos_integrados()
    {
        var m = new ModuleResult("m", "m", Category.Hardware); m.Add("mem.installed", "", 16.0, ""); var d = new AuditData(); d.Set<GpuInfo>([new("Radeon", 512L << 20, 0, 0x1002, true, "12_1", null, null)]); d.Set<MemoryStick>([new("A", 16L << 30, 2133, 3200)]);
        var l = HardwareCeiling.Of(new(DateTimeOffset.Now, TimeSpan.Zero, false, [m], d)); Assert.Equal(4, l.Count); Assert.Contains("un solo módulo", l[0].Title); Assert.Contains("XMP", l[1].Detail); Assert.Contains("UMA", l[2].Detail);
    }
    [DisposableMachineFact] public void Aplica_energia_fondo_y_resolucion_y_lo_restaura()
    {
        var a = Child("fondo"); var scheme = Native.ActiveScheme(); var res = Turbo.Current(); var lower = Turbo.LowerResolutions(); var t = new Turbo(State);
        var log = t.Start(new([], false, true, false, true, lower.Count > 0 ? lower[^1] : null, [])); foreach (var x in log) Console.WriteLine("turbo: " + x); Console.WriteLine($"turbo: resoluciones {lower.Count}, plan {Native.SchemeName(Native.ActiveScheme())}");
        a.Refresh(); Assert.Equal(System.Diagnostics.ProcessPriorityClass.BelowNormal, a.PriorityClass); if (lower.Count > 0) Assert.Equal(lower[^1], Turbo.Current()); Assert.DoesNotContain(log, x => x.Contains("no se pudo"));
        Assert.Empty(t.Stop()); a.Refresh(); Assert.Equal(System.Diagnostics.ProcessPriorityClass.Normal, a.PriorityClass); Assert.Equal(scheme, Native.ActiveScheme()); Assert.Equal(res, Turbo.Current());
    }
}

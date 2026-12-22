using Upo.Core;
using Upo.Data;
using Upo.Diagnostics.Discovery;
using Upo.Optimization;
using Upo.Optimization.Providers;
using Upo.Optimization.Rules;
using Upo.Windows;

namespace UpoTests;

using Optimization = Upo.Core.Optimization;

public sealed class RuleTests
{
    private static readonly SettingHandlers H = WindowsHandlers.Create();
    private static AuditReport Report(Action<ModuleResult, AuditData>? f = null) { var m = new ModuleResult("m", "m", Category.Windows); var d = new AuditData(); f?.Invoke(m, d); return new(DateTimeOffset.Now, TimeSpan.Zero, false, [m], d); }
    private static RuleResult One(string id, Action<ModuleResult, AuditData> f, IObservationQuery? q = null) => Catalog.CreateDefault().Evaluate(Report(f), H, q).Rules.Single(r => r.Rule.Id == id);
    private static TaskInfo T(string path, string? exe, bool exists = true, string? company = "Acme", bool enabled = true, string trigger = "LogonTrigger") => new(path, path[(path.LastIndexOf('\\') + 1)..], enabled, [trigger], exe, exe, exists, company, null, 0, false);

    [Fact] public void El_catalogo_no_repite_reglas_y_todas_estan_documentadas()
    {
        var r = Catalog.CreateDefault().Rules; Assert.Equal(r.Count, r.Select(x => x.Definition.Id).Distinct().Count());
        Assert.All(r, x => { Assert.NotEmpty(x.Definition.Name); Assert.NotEmpty(x.Definition.Sources); Assert.NotEmpty(x.Definition.Condition); });
    }
    [Fact] public void Sin_datos_ninguna_regla_inventa_resultados()
    {
        var r = Catalog.CreateDefault().Evaluate(Report(), H); Assert.Empty(r.Errors); Assert.Empty(r.Findings); Assert.DoesNotContain(r.Items, i => i.IsActionable); Assert.DoesNotContain(r.Rules, x => x.Outcome == RuleOutcome.Matched); Assert.Contains(r.Rules, x => x.Outcome == RuleOutcome.MissingData);
    }
    [Fact] public void El_motor_aisla_errores_rechaza_repetidos_y_no_cuenta_dos_veces()
    {
        Rule R(string id, Action<RuleContext> f) => new(new(id, id, Category.Windows, "s", "c"), f); Optimization O(string id, string addr) => new(EngineTests.Def(id), FindingState.Opportunity, "", "", "", [new("fake", addr, SettingValue.Missing, SettingValue.DWord(1))]);
        var rep = Report((m, _) => m.Report("viejo", FindingState.Problem, "t", "d"));
        var x = RuleEngine.Run([R("a", _ => throw new InvalidOperationException()), R("b", c => c.Require(false, "no")), R("c", c => { c.Offer(O("1", "k")); c.Offer(O("1", "z")); c.Offer(O("2", "K")); c.Offer(O("3", "prohibido")); }), R("d", c => { c.Replaces("viejo"); c.Say(FindingState.Problem, "nuevo", ""); })], rep, new([new FakeHandler()]), null);
        Assert.Equal([RuleOutcome.Error, RuleOutcome.NotApplicable, RuleOutcome.Matched, RuleOutcome.Matched], x.Rules.Select(r => r.Outcome)); Assert.Equal("1", Assert.Single(x.Items).Id); Assert.Equal(4, x.Errors.Count); Assert.Equal("nuevo", Assert.Single(x.Findings).Title);
        Assert.Throws<InvalidOperationException>(() => RuleEngine.Run([R("a", _ => { }), R("a", _ => { })], rep, H, null));
    }
    [Fact] public void Una_tarea_solo_es_huerfana_si_se_confirma_que_falta_el_programa()
    {
        var r = One("task.orphan", (_, d) => d.Set<TaskInfo>([T(@"\Rota", @"C:\no\existe.exe", false), T(@"\Bien", @"C:\a.exe"), T(@"\Microsoft\Rota", @"C:\no.exe", false), T(@"\Avast Rota", @"C:\no.exe", false), T(@"\Ya", @"C:\no.exe", false, enabled: false)]));
        Assert.Equal([@"task.orphan.\rota"], r.Optimizations.Where(o => o.IsActionable).Select(o => o.Id)); Assert.Equal(2, r.Optimizations.Count);
    }
    [Fact] public void Las_tareas_de_inicio_protegen_actualizadores_y_seguridad()
    {
        var r = One("task.logon", (_, d) => d.Set<TaskInfo>([T(@"\Lucecitas", @"C:\a.exe"), T(@"\AcmeUpdate", @"C:\b.exe"), T(@"\Cosa", @"C:\c.exe", company: "Realtek Semiconductor"), T(@"\Diaria", @"C:\d.exe", trigger: "CalendarTrigger"), T(@"\Pieza", @"C:\e.exe", company: "Windows (R) Win 7 DDK provider")]));
        var o = Assert.Single(r.Optimizations, o => o.IsActionable); Assert.Equal(@"task.logon.\lucecitas", o.Id); Assert.False(o.SelectedByDefault); Assert.Equal(3, r.Optimizations.Count);
    }
    [Theory, InlineData(@"C:\Users\x\AppData\Local\svchost.exe", true), InlineData(@"%W%\System32\svchost.exe", false), InlineData(@"C:\Apps\normal.exe", false)]
    public void Detecta_imitadores_solo_fuera_de_Windows(string p, bool bad)
        => Assert.Equal(bad ? RuleOutcome.Matched : RuleOutcome.NotMatched, One("sec.impostor", (_, d) => { d.Set<TaskInfo>([T(@"\X", p.Replace("%W%", Environment.GetFolderPath(Environment.SpecialFolder.Windows)))]); d.Set<ServiceInfo>([]); }).Outcome);
    [Fact] public void Una_tarea_de_otro_usuario_o_con_ruta_de_perfil_ajeno_no_se_da_por_huerfana()
    {
        using var me = System.Security.Principal.WindowsIdentity.GetCurrent(); const string p = @"%LOCALAPPDATA%\upo-no-existe\a.exe";
        Assert.True(Tasks.Missing(p, me.User!.Value)); Assert.True(Tasks.Missing(p, me.Name)); Assert.False(Tasks.Missing(p, "S-1-5-18")); Assert.False(Tasks.Missing(p, null)); Assert.True(Tasks.Missing(@"C:\upo-no-existe\a.exe", null)); Assert.False(Tasks.Missing("relativo-upo.exe", null));
        Assert.DoesNotContain(One("task.orphan", (_, d) => d.Set<TaskInfo>([T(@"\OneDrive Update", @"C:\no.exe", false), T(@"\Otra", @"C:\no.exe", false) with { Author = "Microsoft Corporation" }])).Optimizations, o => o.IsActionable);
    }
    [Fact] public void Un_archivo_imitador_cuenta_una_vez_y_la_carpeta_se_compara_completa()
    {
        var w = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var r = One("sec.impostor", (_, d) => { d.Set<TaskInfo>([T(@"\X", @"C:\X\svchost.exe"), T(@"\Y", w + @"X\svchost.exe")]); d.Set<ServiceInfo>([]); d.Set<ProcessInfo>([new(1, "svchost", @"C:\X\svchost.exe", null, 1, 0, 1, 1), new(2, "svchost", w + @"\System32\svchost.exe", null, 1, 0, 1, 1)]); });
        Assert.Equal(2, r.Findings.Count);
    }
    [Fact] public void El_consumo_sostenido_sustituye_al_pico_del_mismo_programa()
    {
        var f = Catalog.CreateDefault().Evaluate(Report((_, d) => { d.Set<ProcessGroup>([new("app", 1, 1, 40, null)]); d.Set<SustainedLoad>([new("app", null, 38)]); }), H).Findings; Assert.Equal("cpu.sustained:app", Assert.Single(f, x => x.Id.StartsWith("cpu.")).Id);
    }
    [Fact] public void Detecta_un_programa_de_inicio_inexistente()
        => Assert.Equal(RuleOutcome.Matched, One("startup.missing", (_, d) => d.Set<StartupEntry>([new("x", "\"C:\\NoExiste\\a.exe\"", @"C:\NoExiste\a.exe", null, @"HKCU\" + RegistryHandler.ApprovedRoot + "Run|x", true, false, "")])).Outcome);
    [Theory, InlineData("Avira Operations GmbH"), InlineData("Fortinet Inc."), InlineData("Emsisoft Ltd")]
    public void Protege_mas_fabricantes_de_seguridad(string c) => Assert.True(Vendors.IsProtected("servicio", c));
    [Fact] public void Los_juegos_en_HDD_solo_se_proponen_mover_si_caben()
    {
        const long G = 1L << 30; RuleResult Run(long free) => One("disk.games-hdd", (_, d) => { d.Set<DiskInfo>([new("S", "SSD", "NVMe", 500 * G, "", ["C:"]), new("H", "HDD", "SATA", 900 * G, "", ["D:"])]); d.Set<VolumeInfo>([new("C:", 500 * G, free), new("D:", 900 * G, 100 * G)]); d.Set<GameInfo>([new("Juego", "Steam", @"D:\J", 50 * G, null)]); });
        Assert.Contains("Caben", Run(200 * G).Findings.Single().Detail); Assert.Contains("Ninguno cabe", Run(100 * G).Findings.Single().Detail);
    }
    [Theory, InlineData(0, 0, "no permite saber"), InlineData(2, 0, "pantallazos"), InlineData(0, 3, "errores de hardware")]
    public void La_estabilidad_cruza_apagados_con_otros_errores(int bsod, int whea, string text)
        => Assert.Contains(text, One("win.stability", (m, _) => { m.Add("events.power", "", 5, ""); m.Add("events.bugcheck", "", bsod, ""); m.Add("events.whea", "", whea, ""); m.Add("events.disk", "", 0, ""); }).Findings.Single().Detail);
    [Fact] public void La_configuracion_alterada_ofrece_el_valor_predeterminado_y_la_de_seguridad_solo_informa()
    {
        void Set(ModuleResult _, AuditData d) => d.Set<ConfigValue>([new("cfg.responsiveness", 0), new("cfg.defender", 1), new("cfg.prefetch", 3)]);
        var a = One("cfg.responsiveness", Set).Optimizations.Single(); Assert.True(a.IsActionable); Assert.False(a.SelectedByDefault); Assert.Equal(20, a.Changes[0].Desired.AsInt); Assert.True(a.Definition.RequiresAdmin);
        var b = One("cfg.defender", Set); Assert.Empty(b.Optimizations); Assert.Equal(FindingState.Problem, b.Findings.Single().State); Assert.Equal(RuleOutcome.NotMatched, One("cfg.prefetch", Set).Outcome);
        Assert.All(ConfigChecks.All.Where(c => c.Category == Category.Seguridad), c => Assert.Null(c.Default));
    }
    [Fact] public void La_reevaluacion_conserva_la_seleccion_y_solo_preselecciona_riesgo_bajo()
    {
        Optimization O(string id, RiskLevel r = RiskLevel.Low) => new(EngineTests.Def(id) with { Risk = r }, FindingState.Opportunity, "", "", "", [new("fake", id, SettingValue.Missing, SettingValue.DWord(1))]);
        var a = new SelectionModel([O("a"), O("b"), O("m", RiskLevel.Medium)]); Assert.Equal(2, a.SelectedCount); a.Items[0].IsSelected = false; a.Items[2].IsSelected = true;
        Assert.Equal([false, true, true, true], new SelectionModel([O("a"), O("b"), O("m", RiskLevel.Medium), O("c")], a).Items.Select(i => i.IsSelected));
    }
    [Fact] public void El_inicio_se_clasifica_por_ejecutable_y_no_por_texto_parcial()
    {
        StartupEntry E(string n, string exe) => new(n, exe, exe, "Acme", "", true, false, "");
        Assert.False(StartupProvider.Classify(E("Herramienta", @"D:\Steam\zoomit.exe")).Optional); Assert.True(StartupProvider.Classify(E("x", @"C:\x\steam.exe")).Optional); Assert.True(StartupProvider.Classify(E("Lector", @"C:\nvda\nvda.exe")).Protected); Assert.True(StartupProvider.Classify(E("AcmeUpdate", @"C:\a.exe")).Protected);
    }
    [Fact] public void El_informe_separa_contadores_y_oculta_el_usuario()
    {
        var rep = Report((m, _) => m.Report("x", FindingState.Problem, "Falla " + Environment.UserName, "d")); var s = new AuditSummary(AuditLevel.Deep, rep, Catalog.CreateDefault().Evaluate(rep, H), [new(SourceKind.WmiClass, "A", "r") { State = SourceState.Analyzed, Collected = 5, Unique = 3, Duplicated = 2 }, new(SourceKind.WmiClass, "B", "r") { State = SourceState.RequiresAdmin }]);
        var c = s.Counters().ToDictionary(x => x.Label, x => x.Value); Assert.Equal(("2", "1", "5", "3", "2"), (c["Fuentes descubiertas"], c["Fuentes analizadas"], c["Datos recopilados"], c["Datos únicos"], c["Datos duplicados"]));
        var t = s.ToMarkdown(Privacy.Scrub); Assert.Contains("requieren administrador", t); if (Environment.UserName.Length >= 3) Assert.DoesNotContain("Falla " + Environment.UserName, t);
    }
}

public sealed class HandlerTests
{
    [Theory, InlineData("WinDefend"), InlineData("mpssvc"), InlineData("EventLog"), InlineData("Tcpip"), InlineData("no-existe-upo"), InlineData(@"..\x"), InlineData("")]
    public void El_inicio_de_servicios_rechaza_Windows_seguridad_y_controladores(string n) { var h = new ServiceStartHandler(); Assert.False(h.IsAllowed(n)); Assert.Throws<InvalidOperationException>(() => h.Write(n, SettingValue.Text("3;0"))); }
    [Fact] public void Un_servicio_permitido_nunca_se_puede_deshabilitar()
    {
        var h = new ServiceStartHandler(); var n = ServiceNames.All().FirstOrDefault(h.IsAllowed); if (n is null) return;
        Assert.Matches("^[234];[01]$", h.Read(n).Data!); Assert.Throws<InvalidOperationException>(() => h.Write(n, SettingValue.Text("4;0")));
    }
    [Theory, InlineData(@"\Microsoft\Windows\Defrag\ScheduledDefrag"), InlineData(@"\Avast Emergency Update"), InlineData(@"\a\..\Microsoft\x"), InlineData("sin-barra")]
    public void Las_tareas_protegidas_se_rechazan(string p) => Assert.Throws<InvalidOperationException>(() => new TaskHandler().Write(p, SettingValue.Bool(false)));
    [Theory, InlineData(@"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management|FeatureSettingsOverride"), InlineData(@"HKLM\SOFTWARE\Policies\Microsoft\Windows Defender|DisableAntiSpyware"), InlineData(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU|NoAutoUpdate")]
    public void Los_ajustes_de_seguridad_no_se_pueden_escribir(string a) => Assert.False(new RegistryHandler().IsAllowed(a));
    [Fact] public void Una_preferencia_DirectX_se_aplica_y_revierte_sin_tocar_las_demas()
    {
        const string path = @"Software\Microsoft\DirectX\UserGpuPreferences"; var exe = $@"C:\UpoPrueba\{Guid.NewGuid()}.exe"; var h = new DirectXTokenHandler(); var a = exe + "|GpuPreference";
        try
        {
            using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(path, true)) k.SetValue(exe, "AutoHDREnable=1;"); Assert.Equal(SettingValue.Missing, h.Read(a)); h.Write(a, SettingValue.Text("2")); Assert.Equal("2", h.Read(a).Data); h.Write(a, SettingValue.Missing);
            using var r = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(path)!; Assert.Equal("AutoHDREnable=1;", r.GetValue(exe));
        }
        finally { using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(path, true); k?.DeleteValue(exe, false); }
    }
    [Fact] public void Activa_y_desactiva_de_verdad_una_tarea_inerte()
    {
        // Tarea propia, sin desencadenadores: nunca se ejecuta. Se elimina al terminar.
        var name = "UpoPrueba-" + Guid.NewGuid(); dynamic s = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true)!)!; s.Connect(); dynamic root = s.GetFolder(@"\");
        root.RegisterTask(name, "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"><Actions><Exec><Command>C:\\Windows\\System32\\whoami.exe</Command></Exec></Actions></Task>", 2, null, null, 3);
        try { var h = new TaskHandler(); var p = "\\" + name; Assert.True(h.Read(p).AsBool); h.Write(p, SettingValue.Bool(false)); Assert.False(h.Read(p).AsBool); h.Write(p, SettingValue.Bool(true)); Assert.True(h.Read(p).AsBool); Assert.Contains(Tasks.All(), t => t.Path == p && t.ExecutableExists); }
        finally { root.DeleteTask(name, 0); }
    }
    [Fact] public void El_maximo_de_CPU_acepta_reescribir_el_valor_actual_y_rechaza_otros()
    {
        var h = new CpuMaxHandler(); var g = Native.ActiveScheme().ToString(); var v = h.Read(g); h.Write(g, v); Assert.Equal(v, h.Read(g)); Assert.Throws<InvalidOperationException>(() => h.Write(g, SettingValue.DWord(101)));
    }
    [Fact] public void Un_archivo_solo_falta_si_Windows_lo_confirma()
    {
        Assert.True(Images.IsMissing(@"C:\upo-no-existe\a.exe")); Assert.False(Images.IsMissing(Path.Combine(Environment.SystemDirectory, "notepad.exe"))); Assert.False(Images.IsMissing("relativo.exe"));
        var free = "ZYXWVUTSRQ".Select(c => $@"{c}:\").FirstOrDefault(d => !Directory.Exists(d)); if (free is not null) Assert.False(Images.IsMissing(free + "a.exe"));
    }
}
internal static class ServiceNames { public static string[] All() { using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services")!; return k.GetSubKeyNames(); } }

public sealed class JournalOrderTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("upo-test-").FullName;
    public void Dispose() => Directory.Delete(_dir, true);
    private static Optimization Set(string id, SettingValue from, int to) => new(EngineTests.Def(id), FindingState.Opportunity, "", "", "", [new("fake", "k", from, SettingValue.DWord(to))]);
    [Fact] public async Task Los_cambios_sobre_el_mismo_ajuste_se_revierten_del_ultimo_al_primero()
    {
        var h = new FakeHandler(); var db = new Database(Path.Combine(_dir, "a.db")); var e = new ExecutionEngine(new([h]), db, () => false);
        var s1 = (await e.ExecuteAsync(e.Prepare([Set("a", SettingValue.Missing, 1)]), false)).SessionId!; var s2 = (await e.ExecuteAsync(e.Prepare([Set("b", SettingValue.DWord(1), 2)]), false)).SessionId!;
        Assert.Contains("posterior", (await e.RevertAsync(db.Entries(s1))).Single().Message); Assert.Equal(2, h.Read("k").AsInt);
        Assert.Equal(OperationStatus.Reverted, (await e.RevertAsync(db.Entries(s2))).Single().Status); Assert.Equal(OperationStatus.Reverted, (await e.RevertAsync(db.Entries(s1))).Single().Status); Assert.Equal(SettingValue.Missing, h.Read("k"));
    }
    [Fact] public async Task Un_cambio_ya_sustituido_por_otra_via_no_se_ofrece_para_revertir()
    {
        var h = new FakeHandler(); var db = new Database(Path.Combine(_dir, "b.db")); var e = new ExecutionEngine(new([h]), db, () => false);
        var s1 = (await e.ExecuteAsync(e.Prepare([Set("a", SettingValue.Missing, 1)]), false)).SessionId!; h.Values["k"] = SettingValue.DWord(9); await e.ExecuteAsync(e.Prepare([Set("b", SettingValue.DWord(9), 2)]), false);
        var old = db.Entries(s1).Single(); Assert.Equal(OperationStatus.Superseded, old.Status); Assert.False(ExecutionEngine.CanRevert(old));
    }
}

public sealed class DiscoveryTests
{
    private sealed class Sink : IObservationSink { public readonly List<Observation> All = []; public void Write(IReadOnlyList<Observation> b) { lock (All) All.AddRange(b); } }
    private sealed class Src(string name, Action<SourceInfo, IObservationWriter, CancellationToken> read) : ISourceConnector
    {
        public string Name => name; public IEnumerable<SourceInfo> Discover(AuditLevel l, CancellationToken ct) => [new(SourceKind.WmiClass, name, "prueba")]; public void Read(SourceInfo s, IObservationWriter w, AuditLevel l, CancellationToken ct) => read(s, w, ct);
    }
    private static async Task<(Dictionary<string, SourceInfo> S, List<Observation> O)> Run(params ISourceConnector[] c) { var k = new Sink(); var s = await new DiscoveryEngine(c, TimeSpan.FromMilliseconds(400)).RunAsync(AuditLevel.Deep, k); return (s.ToDictionary(x => x.Name), k.All); }
    [Fact] public async Task Cuenta_por_separado_unicos_repetidos_vacios_y_privados()
    {
        void Add(SourceInfo s, IObservationWriter w, CancellationToken _) { s.Instances++; w.Add(s, "disco0", "Modelo", "X"); w.Add(s, "disco0", "Modelo", "X"); w.Add(s, "disco0", "Vacío", null); w.Add(s, "disco0", "SerialNumber", "SECRETO"); }
        var (s, o) = await Run(new Src("a", Add), new Src("b", Add)); var t = DiscoveryStats.From([.. s.Values]);
        Assert.Equal((4, 1, 3, 2, 2, 2, 2), (t.Collected, t.Unique, t.Duplicated, t.Missing, t.Redacted, t.Instances, t.PropertiesRead)); Assert.Single(o); Assert.DoesNotContain(o, x => x.Value == "SECRETO");
    }
    [Fact] public async Task Una_fuente_rota_denegada_o_bloqueada_no_detiene_a_las_demas()
    {
        using var never = new ManualResetEventSlim(); var (s, o) = await Run(new Src("bien", (i, w, _) => { i.Instances++; w.Add(i, "x", "p", 1); }), new Src("rota", (_, _, _) => throw new InvalidOperationException("x")), new Src("denegada", (_, _, _) => throw new UnauthorizedAccessException()),
            new Src("lenta", (i, w, _) => { never.Wait(1500); w.Add(i, "tarde", "p", 1); }), new Src("vacía", (_, _, _) => { }));
        Assert.Equal((SourceState.Analyzed, SourceState.Failed, SourceState.RequiresAdmin, SourceState.TimedOut, SourceState.Empty), (s["bien"].State, s["rota"].State, s["denegada"].State, s["lenta"].State, s["vacía"].State)); await Task.Delay(1500); Assert.DoesNotContain(o, x => x.Instance == "tarde");
    }
    [Fact] public async Task El_descubrimiento_se_puede_cancelar()
    { using var c = new CancellationTokenSource(100); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new DiscoveryEngine([new Src("x", (_, _, ct) => ct.WaitHandle.WaitOne(3000))]).RunAsync(AuditLevel.Deep, new Sink(), null, c.Token)); }
    [Theory, InlineData("MACAddress", true), InlineData("CommandLine", true), InlineData("OwnerSid", true), InlineData("Residual", false), InlineData("Capacity", false)]
    public void Reconoce_propiedades_personales(string p, bool s) => Assert.Equal(s, Privacy.IsSensitive(p));
    [Theory, InlineData("aa-bb-cc-dd-ee-0f", "<mac>"), InlineData("ff02::1 fe80::1c2a:3b%4", "ff02::1 <ip>"), InlineData("192.168.1.33", "<ip>"), InlineData("10.0.26100.1", "10.0.26100.1"), InlineData("ana@correo.es", "<correo>"), InlineData(@"USB\VID_0951&PID_1666\E0D55EA5", @"USB\VID_0951&PID_1666\<serie>"), InlineData("12:34:56", "12:34:56"), InlineData("{4d36e968-e325-11ce-bfc1-08002be10318}", "{4d36e968-e325-11ce-bfc1-08002be10318}")]
    public void Oculta_direcciones_y_series_sin_danar_versiones(string t, string esperado) => Assert.Equal(esperado, Privacy.Scrub(t));
    [Fact] public void El_almacen_guarda_busca_y_limita()
    {
        var d = Directory.CreateTempSubdirectory("upo-test-").FullName;
        try { var s = new ObservationStore(Path.Combine(d, "o.db")); s.Write(Enumerable.Range(0, 5000).Select(i => new Observation("f" + i % 2, "i" + i, "p", "v" + i)).ToList()); Assert.Equal(5000, s.Count()); Assert.Equal(500, s.OfSource("f1").Count); Assert.Single(s.Search("V4321")); s.Clear(); Assert.Equal(0, s.Count()); }
        finally { Directory.Delete(d, true); }
    }
}

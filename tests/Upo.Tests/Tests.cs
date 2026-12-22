using System.Diagnostics;
using Upo.Core;
using Upo.Data;
using Upo.Diagnostics;
using Upo.Optimization;
using Upo.Optimization.Providers;
using Upo.Windows;

namespace UpoTests;

using Optimization = Upo.Core.Optimization;

/// <summary>Sistema en memoria: ninguna prueba del motor modifica Windows.</summary>
internal sealed class FakeHandler : ISettingHandler
{
    public readonly Dictionary<string, SettingValue> Values = [];
    public readonly List<string> Writes = [];
    public Func<string, SettingValue, bool>? IgnoreWrite, ThrowOnWrite;
    public Action? BeforeWrite;
    public string Kind => "fake";
    public bool IsAllowed(string a) => !a.StartsWith("prohibido");
    public SettingValue Read(string a) => Values.GetValueOrDefault(a, SettingValue.Missing);
    public void Write(string a, SettingValue v)
    {
        BeforeWrite?.Invoke();
        if (ThrowOnWrite?.Invoke(a, v) == true) throw new UnauthorizedAccessException();
        if (IgnoreWrite?.Invoke(a, v) == true) return;
        Writes.Add(a);
        if (v.Kind == ValueKind.Missing) Values.Remove(a); else Values[a] = v;
    }
}

public sealed class EngineTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("upo-test-").FullName;
    private readonly FakeHandler _h = new();
    private readonly Database _db;
    private bool _admin;
    private readonly ExecutionEngine _engine;
    public EngineTests() { _db = new(Path.Combine(_dir, "t.db")); _engine = new(new([_h]), _db, () => _admin); }
    public void Dispose() => Directory.Delete(_dir, true);

    internal static OptimizationDefinition Def(string id) => new() { Id = id, Name = id, Category = Category.Windows, Description = "d", Reason = "r", Benefit = "b", Risks = "x", Compatibility = "c", ApplyMethod = "a", Documentation = "doc" };
    private static Optimization Opt(string id, Func<OptimizationDefinition, OptimizationDefinition>? f = null, params string[] addr)
        => new((f ?? (d => d))(Def(id)), FindingState.Opportunity, "", "", "", (addr.Length == 0 ? [id] : addr).Select(a => new SettingChange("fake", a, SettingValue.Missing, SettingValue.DWord(1))).ToList());

    [Fact] public async Task Aplica_verifica_registra_y_revierte_un_valor_que_no_existia()
    {
        var r = await _engine.ExecuteAsync(_engine.Prepare([Opt("a")]), false);
        Assert.Equal(OperationStatus.Applied, r.Items.Single().Status); Assert.Equal(1, _h.Read("a").AsInt);
        var rev = await _engine.RevertAsync(_db.Entries(r.SessionId!));
        Assert.Equal(OperationStatus.Reverted, rev.Single().Status); Assert.False(_h.Values.ContainsKey("a"));
        Assert.Equal(1, _db.Sessions().Single().Reverted);
    }
    [Fact] public async Task El_diario_se_guarda_antes_de_escribir()
    {
        var pending = false; _h.BeforeWrite = () => pending = _db.Entries(_db.Sessions().Single().Id).Single().Status == OperationStatus.Pending;
        await _engine.ExecuteAsync(_engine.Prepare([Opt("a")]), false); Assert.True(pending);
    }
    [Fact] public async Task Si_Windows_ignora_el_cambio_no_se_da_por_aplicado()
    {
        _h.IgnoreWrite = (_, _) => true;
        Assert.Equal(OperationStatus.FailedRolledBack, (await _engine.ExecuteAsync(_engine.Prepare([Opt("a")]), false)).Items.Single().Status);
    }
    [Fact] public async Task Un_fallo_parcial_restaura_los_cambios_previos()
    {
        _h.ThrowOnWrite = (a, _) => a == "a2";
        var r = await _engine.ExecuteAsync(_engine.Prepare([Opt("a", null, "a1", "a2"), Opt("b")]), false);
        Assert.Equal(OperationStatus.FailedRolledBack, r.Items[0].Status); Assert.False(_h.Values.ContainsKey("a1")); Assert.Equal(OperationStatus.Applied, r.Items[1].Status);
    }
    [Fact] public async Task Si_la_restauracion_falla_se_informa()
    {
        _h.ThrowOnWrite = (a, v) => a == "a2" || v.Kind == ValueKind.Missing;
        Assert.Equal(OperationStatus.FailedNotRolledBack, (await _engine.ExecuteAsync(_engine.Prepare([Opt("a", null, "a1", "a2")]), false)).Items.Single().Status);
    }
    [Fact] public async Task No_pisa_un_valor_modificado_despues()
    {
        var r = await _engine.ExecuteAsync(_engine.Prepare([Opt("a")]), false); _h.Values["a"] = SettingValue.DWord(7);
        Assert.Equal(OperationStatus.RevertSkipped, (await _engine.RevertAsync(_db.Entries(r.SessionId!))).Single().Status); Assert.Equal(7, _h.Read("a").AsInt);
    }
    [Fact] public async Task Detecta_cambios_entre_el_plan_y_la_ejecucion()
    {
        var plan = _engine.Prepare([Opt("a")]); _h.Values["a"] = SettingValue.DWord(5);
        Assert.Equal(OperationStatus.Blocked, (await _engine.ExecuteAsync(plan, false)).Items.Single().Status); Assert.Equal(5, _h.Read("a").AsInt);
    }
    [Fact] public void Bloquea_destino_prohibido_administrador_y_no_aplicable()
    {
        var plan = _engine.Prepare([Opt("x", null, "prohibido"), Opt("y", d => d with { RequiresAdmin = true }), Opt("z", d => d with { Risk = RiskLevel.NotApplicable }), Opt("w") with { State = FindingState.DoNotModify }]);
        Assert.Equal(0, plan.ReadyCount); _admin = true; Assert.Equal(1, _engine.Prepare([Opt("y", d => d with { RequiresAdmin = true })]).ReadyCount);
    }
    [Fact] public async Task El_riesgo_alto_exige_confirmacion()
    {
        var o = Opt("a", d => d with { Risk = RiskLevel.High });
        Assert.Equal(OperationStatus.Blocked, (await _engine.ExecuteAsync(_engine.Prepare([o]), false)).Items.Single().Status);
        Assert.Equal(OperationStatus.Applied, (await _engine.ExecuteAsync(_engine.Prepare([o]), true)).Items.Single().Status);
    }
    [Fact] public async Task Ordena_dependencias_y_bloquea_ciclos_ausencias_y_conflictos()
    {
        var plan = _engine.Prepare([Opt("b", d => d with { Dependencies = ["a"] }), Opt("a")]);
        Assert.Equal(["a", "b"], plan.Items.Select(i => i.Optimization.Id)); await _engine.ExecuteAsync(plan, false); Assert.Equal(["a", "b"], _h.Writes);
        Assert.Equal(0, _engine.Prepare([Opt("c", d => d with { Dependencies = ["d"] }), Opt("d", d => d with { Dependencies = ["c"] })]).ReadyCount);
        Assert.Equal(0, _engine.Prepare([Opt("e", d => d with { Dependencies = ["no"] })]).ReadyCount);
        Assert.Equal(1, _engine.Prepare([Opt("f", d => d with { Conflicts = ["g"] }), Opt("g")]).ReadyCount);
        Assert.Equal(1, _engine.Prepare([Opt("h", null, "mismo"), Opt("i", null, "MISMO")]).ReadyCount);
    }
    [Fact] public async Task La_cancelacion_no_deja_cambios_a_medias()
    {
        using var c = new CancellationTokenSource(); _h.BeforeWrite = c.Cancel;
        var r = await _engine.ExecuteAsync(_engine.Prepare([Opt("a"), Opt("b")]), false, null, c.Token);
        Assert.Equal([OperationStatus.Applied, OperationStatus.Blocked], r.Items.Select(i => i.Status));
    }
}

public sealed class CatalogTests
{
    [Fact] public void Diez_mil_elementos_contador_y_filtro_rapidos()
    {
        var m = new SelectionModel(Enumerable.Range(0, 10_000).Select(i => new Optimization(EngineTests.Def("id" + i), FindingState.Opportunity, "", "", "", [new("fake", "a" + i, SettingValue.Missing, SettingValue.DWord(1))])));
        Assert.Equal(10_000, m.SelectedCount); m.Items[5].IsSelected = false; m.Items[5].IsSelected = false; Assert.Equal((9_999, 1), (m.SelectedCount, m.DiscardedCount));
        var t = Stopwatch.StartNew(); Assert.Single(m.Filter(new("id9999"))); Assert.Single(m.Filter(new(Selected: false))); m.SetMany(m.Items, false);
        Assert.Equal(0, m.SelectedCount); Assert.True(t.ElapsedMilliseconds < 1000, $"{t.ElapsedMilliseconds} ms");
    }
    [Fact] public void Lo_no_aplicable_no_se_puede_seleccionar()
    {
        var m = new SelectionModel([new Optimization(EngineTests.Def("x"), FindingState.DoNotModify, "", "", "", [])]); m.SetMany(m.Items, true); Assert.Equal((0, 0), (m.Total, m.SelectedCount));
    }
    [Fact] public void Tokens_conservan_los_demas_ajustes()
    {
        Assert.Equal("VRROptimizeEnable=0;SwapEffectUpgradeEnable=1;", Tokens.Set("SwapEffectUpgradeEnable=0;VRROptimizeEnable=0;", "SwapEffectUpgradeEnable", "1")); Assert.Null(Tokens.Get("", "x"));
    }
    private static AuditReport Report(int cores, double ram, GpuInfo? gpu, params StartupEntry[] st)
    {
        var r = new ModuleResult("t", "t", Category.Windows); r.Add("cpu.cores", "", cores, ""); r.Add("cpu.threads", "", cores, ""); r.Add("mem.installed", "", ram, ""); r.Add("visual.MenuAnimation", "", true, "");
        var d = new AuditData(); if (gpu is not null) d.Set<GpuInfo>([gpu]); d.Set<StartupEntry>(st); return new(DateTimeOffset.Now, TimeSpan.Zero, false, [r], d);
    }
    private static readonly GpuInfo Igpu = new("Intel HD", 128L << 20, 4L << 30, 0x8086, true, "11_1", null, null), Dgpu = new("RTX", 12L << 30, 8L << 30, 0x10DE, false, "12_2", null, null);
    [Fact] public void El_perfil_depende_de_todo_el_hardware_y_no_solo_de_la_RAM()
    {
        Assert.Equal(Tier.UltraLow, HardwareProfile.From(Report(8, 32, Igpu)).Tier); Assert.Equal(Tier.High, HardwareProfile.From(Report(8, 32, Dgpu)).Tier);
        Assert.Equal(Tier.UltraLow, HardwareProfile.From(Report(2, 4, Dgpu)).Tier); Assert.Equal(Tier.Unknown, HardwareProfile.From(Report(8, 32, null)).Tier);
    }
    [Fact] public void Los_efectos_visuales_solo_se_recomiendan_en_equipos_limitados()
    {
        var h = WindowsHandlers.Create();
        Assert.True(new VisualEffectsProvider().Evaluate(Report(2, 4, Igpu), h).Single().SelectedByDefault); var o = new VisualEffectsProvider().Evaluate(Report(8, 32, Dgpu), h).Single(); Assert.Equal(FindingState.Improvable, o.State); Assert.False(o.SelectedByDefault);
    }
    [Fact] public void El_inicio_protege_seguridad_y_no_preselecciona_desconocidos()
    {
        StartupEntry E(string n, string p) => new(n, n, null, p, @"HKCU\" + RegistryHandler.ApprovedRoot + "Run|" + n, true, false, "");
        var o = new StartupProvider().Evaluate(Report(4, 8, Igpu, E("SecurityHealth", "Microsoft"), E("Steam", "Valve") with { Executable = @"C:\Steam\steam.exe" }, E("Raro", "Acme")), WindowsHandlers.Create()).ToList();
        Assert.Equal(FindingState.DoNotModify, o[0].State); Assert.True(o[1].SelectedByDefault); Assert.False(o[2].SelectedByDefault); Assert.Equal(RiskLevel.Medium, o[2].Definition.Risk);
    }
}

public sealed class WindowsTests
{
    [Theory]
    [InlineData(@"HKLM\SOFTWARE\Policies\Microsoft\Windows Defender|DisableAntiSpyware")]
    [InlineData(@"HKLM\SYSTEM\CurrentControlSet\Services\WinDefend|Start")]
    [InlineData(@"HKLM\SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\PublicProfile|EnableFirewall")]
    [InlineData(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Run|malware")]
    [InlineData(@"HKCU\Software\Microsoft\GameBar\..\Windows|AutoGameModeEnabled")]
    [InlineData(@"HKCU\Software\Microsoft\DirectX\UserGpuPreferences|")]
    [InlineData("")]
    public void El_registro_rechaza_destinos_fuera_de_la_lista(string a)
    {
        var h = new RegistryHandler(); Assert.False(h.IsAllowed(a)); Assert.Throws<InvalidOperationException>(() => h.Write(a, SettingValue.DWord(0)));
    }
    [Fact] public void Lee_configuracion_real_sin_modificarla()
    {
        Assert.NotEqual(Guid.Empty, Native.ActiveScheme()); Assert.Contains(Native.ActiveScheme(), Native.Schemes()); Assert.True(Native.Memory().TotalPhys > 0); Assert.NotNull(new VisualEffectHandler().Read("MenuAnimation").AsBool);
    }
    [Fact] public void Escribe_y_elimina_de_verdad_en_el_registro_con_un_nombre_inerte()
    {
        // No existe ningún programa de inicio con este nombre: el valor no tiene efecto y se elimina al terminar.
        var h = new RegistryHandler(); var a = @"HKCU\" + RegistryHandler.ApprovedRoot + "Run|UpoPrueba-ñ-" + Guid.NewGuid();
        try { var v = SettingValue.Binary([3, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8]); Assert.Equal(SettingValue.Missing, h.Read(a)); h.Write(a, v); Assert.Equal(v, h.Read(a)); }
        finally { h.Write(a, SettingValue.Missing); }
        Assert.Equal(SettingValue.Missing, h.Read(a));
    }
    [Fact] public void Las_API_de_efectos_y_energia_aceptan_reescribir_el_valor_actual()
    {
        var v = new VisualEffectHandler(); foreach (var (k, _) in Upo.Diagnostics.Modules.VisualModule.Effects) { var o = v.Read(k); v.Write(k, o); Assert.Equal(o, v.Read(k)); }
        var p = new PowerSchemeHandler(); var g = p.Read("active"); p.Write("active", g); Assert.Equal(g, p.Read("active"));
    }
    [Fact] public void Interpreta_manifiestos_de_Steam()
    {
        var d = Upo.Diagnostics.Modules.GamesModule.ParseVdf("\"libraryfolders\" { \"0\" { \"path\" \"D:\\\\Juegos\" } \"1\" { \"path\" \"E:\\\\S\" } }"); Assert.Equal([@"D:\Juegos", @"E:\S"], d["path"]);
    }
}

public sealed class AuditTests
{
    private sealed class Mod(string id, Action<ModuleResult, CancellationToken> a, int ms = 60000) : IScanModule
    {
        public string Id => id; public string Name => id; public Category Category => Category.Windows; public TimeSpan Timeout => TimeSpan.FromMilliseconds(ms);
        public void Scan(ModuleResult r, AuditData d, CancellationToken ct) => a(r, ct);
    }
    [Fact] public async Task Un_modulo_roto_o_lento_no_detiene_la_auditoria_y_queda_declarado()
    {
        var a = await new AuditEngine([new Mod("ok", (r, _) => r.Add("k", "l", 1, "s")), new Mod("roto", (_, _) => throw new InvalidOperationException("x")), new Mod("lento", (_, ct) => ct.WaitHandle.WaitOne(5000), 100), new Mod("parcial", (r, _) => { r.Add("j", "l", 1, "s"); r.Try("p", () => throw new UnauthorizedAccessException()); })]).RunAsync();
        Assert.Equal([ModuleStatus.Completed, ModuleStatus.Failed, ModuleStatus.Failed, ModuleStatus.Partial], a.Modules.Select(m => m.Status)); Assert.All(a.Modules.Skip(1), m => Assert.NotEmpty(m.Gaps));
    }
    [Fact] public async Task La_auditoria_se_puede_cancelar()
    {
        using var c = new CancellationTokenSource(100); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new AuditEngine([new Mod("x", (_, ct) => ct.WaitHandle.WaitOne(3000))]).RunAsync(null, c.Token));
    }
}

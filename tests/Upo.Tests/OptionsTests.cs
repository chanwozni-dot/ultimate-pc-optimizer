using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Upo.Core;
using Upo.Diagnostics;
using Upo.Optimization;
using Upo.Optimization.Providers;
using Upo.Windows;

namespace UpoTests;

public sealed class OptionsTests(Xunit.Abstractions.ITestOutputHelper log)
{
    private static IEnumerable<LeanSetting> Table => LeanSettings.All.Concat(OptionalSettings.All);

    /// <summary>El nivel más corto es el peor caso: los demás solo añaden.</summary>
    [Fact] public async Task El_analisis_rapido_ofrece_al_menos_100_opciones_reales()
    {
        var r = new Catalog(Catalog.CreateDefault().Rules).Evaluate(await AuditEngine.CreateDefault().RunAsync(null, default), WindowsHandlers.Create());
        var offered = r.Items.Where(o => o.State != FindingState.Incompatible).ToList(); log.WriteLine($"ofrecidas {offered.Count}, aplicables {r.Items.Count(o => o.IsActionable)}, incompatibles {r.Items.Count - offered.Count}");
        Assert.True(offered.Count >= 100, $"Solo hay {offered.Count}."); Assert.Equal(r.Items.Count, r.Items.Select(o => o.Id).Distinct().Count());
    }
    [Fact] public void Las_opciones_no_se_repiten_ni_tocan_la_seguridad()
    {
        var h = WindowsHandlers.Create(); var all = Table.ToList();
        Assert.Equal(all.Count, all.Select(l => l.Id).Distinct().Count()); Assert.Equal(all.Count, all.Select(l => l.Address.ToLowerInvariant()).Distinct().Count()); Assert.Equal(all.Count, all.Select(l => l.Name).Distinct().Count());
        Assert.All(all, l =>
        {
            Assert.True(h.IsAllowed("registry", l.Address), l.Address); Assert.StartsWith("https://", l.Doc); Assert.NotEmpty(l.Reason); Assert.NotEmpty(l.Loss); Assert.NotEmpty(l.Benefit);
            foreach (var bad in new[] { "Defender", "SmartScreen", "Firewall", "WindowsUpdate", "Safebrowsing", "DeviceGuard", "Lsa", "UAC", "EnableLUA", "SystemRestore" }) Assert.DoesNotContain(bad, l.Address, StringComparison.OrdinalIgnoreCase);
        });
    }
    private sealed class Reg(Dictionary<string, SettingValue> v) : ISettingHandler { public string Kind => "registry"; public bool IsAllowed(string a) => true; public SettingValue Read(string a) => v.GetValueOrDefault(a) ?? SettingValue.Missing; public void Write(string a, SettingValue x) => throw new InvalidOperationException(); }
    private static Dictionary<string, Upo.Core.Optimization> Eval(double ram, Dictionary<string, SettingValue> v) { var m = new ModuleResult("m", "m", Category.Memoria); m.Add("mem.total", "RAM", ram, "p"); return new LeanProvider().Evaluate(new(DateTimeOffset.Now, TimeSpan.Zero, false, [m], new()), new([new Reg(v)])).ToDictionary(o => o.Id); }
    [Fact] public void Lo_opcional_nunca_viene_marcado()
    {
        var v = new Dictionary<string, SettingValue> { [@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe|"] = SettingValue.Text("x"), [@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe|"] = SettingValue.Text("x") };
        foreach (var ram in new[] { 4.0, 8, 32 }) { var o = Eval(ram, v); Assert.All(OptionalSettings.All, l => Assert.False(SelectionModel.Recommended(o[l.Id]))); }
        Assert.True(Eval(8, v).Values.Count(o => o.IsActionable) > 80);
    }
    [Fact] public void Solo_se_recomienda_lo_aplicable_y_de_riesgo_bajo()
    {
        var o = Eval(8, [])["opt.win.start-docs"] with { SelectedByDefault = true }; Assert.True(o.IsActionable); Assert.Equal(RiskLevel.Medium, o.Definition.Risk); Assert.False(SelectionModel.Recommended(o));
        var low = o with { Definition = o.Definition with { Risk = RiskLevel.Low } }; Assert.True(SelectionModel.Recommended(low)); Assert.False(SelectionModel.Recommended(low with { State = FindingState.Incompatible }));
    }
    [Fact] public void Una_directiva_ajena_se_respeta_y_una_preferencia_se_puede_cambiar()
    {
        var policy = OptionalSettings.All.Single(l => l.Id == "opt.win.maps"); var pref = OptionalSettings.All.Single(l => l.Id == "opt.win.start-docs");
        var o = Eval(8, new() { [policy.Address] = SettingValue.DWord(1), [pref.Address] = SettingValue.DWord(1) });
        Assert.Equal(FindingState.DoNotModify, o[policy.Id].State); Assert.True(o[policy.Id].Definition.RequiresAdmin); Assert.True(o[pref.Id].IsActionable); Assert.False(o[pref.Id].Definition.RequiresAdmin); Assert.Equal(FindingState.AlreadyOptimal, Eval(8, new() { [pref.Address] = SettingValue.DWord(0) })[pref.Id].State);
    }

    // ---- NVIDIA: funciones nativas de la prueba en lugar del controlador ----
    [Fact] public void NVIDIA_lee_los_sensores_de_la_grafica_correcta()
    {
        FakeNvml.Stopped = 0; using (var n = Nvml.Open(0x2504, FakeNvml.Export))
        {
            Assert.NotNull(n); var r = n.Read(); Assert.Equal(1905, r.Mhz); Assert.Equal(2100, r.MaxMhz); Assert.Equal(7500, r.MemoryMhz); Assert.Equal(83, r.Temperature); Assert.Equal(90, r.PowerPercent!.Value, 3); Assert.Equal("temperatura", r.Limited); Assert.Equal(new NvidiaLink(3, 4, 8, 16), n.Link());
        }
        Assert.Equal(1, FakeNvml.Stopped); Assert.Null(Nvml.Open(0x9999, FakeNvml.Export)); Assert.Null(Nvml.Open(0x2504, _ => 0));
    }
    [Fact] public void NVIDIA_antigua_sin_algunas_funciones_deja_los_datos_vacios()
    {
        using var n = Nvml.Open(0x2504, x => x is "nvmlDeviceGetTemperature" or "nvmlDeviceGetEnforcedPowerLimit" or "nvmlDeviceGetMaxPcieLinkWidth" or "nvmlDeviceGetCurrentClocksThrottleReasons" ? 0 : FakeNvml.Export(x)); var r = n!.Read(); Assert.Null(r.Temperature); Assert.Null(r.PowerPercent); Assert.Null(r.Limited); Assert.Null(n.Link()); Assert.Equal(1905, r.Mhz);
    }
    [Theory, InlineData(0L, null), InlineData(1L, null), InlineData(4L, "su límite de energía"), InlineData(0x24L, "temperatura"), InlineData(0x88L, "la fuente o el conector de energía")] public void Explica_que_frena_a_NVIDIA(long bits, string? why) => Assert.Equal(why, Nvml.Explain((ulong)bits));
    [Fact] public void El_freno_sostenido_se_avisa()
    {
        static HardwareSample S(string? l) => new(40, 60, 4, 100, 98, 1900, 2100, 83, 90, null, 4, 8, 6, 16, l);
        Assert.Contains("temperatura", Assert.Single(Bottleneck.Judge(Enumerable.Repeat(S("temperatura"), 10).ToList()).Warnings)); Assert.Empty(Bottleneck.Judge([S("temperatura"), .. Enumerable.Repeat(S(null), 9)]).Warnings);
    }
}

/// <summary>Imita dos tarjetas: la 0 es otra y la 1 es la buscada (0x2504).</summary>
internal static unsafe class FakeNvml
{
    public static int Stopped;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] private static int Init() => 0;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] private static int Shutdown() { Stopped++; return 0; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] private static int Count(uint* n) { *n = 2; return 0; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] private static int Handle(uint i, nint* d) { *d = 100 + (nint)i; return 0; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] private static int PciInfo(nint d, byte* p) { *(uint*)(p + 28) = d == 101 ? 0x250410DEu : 0x1B8010DEu; Encoding.ASCII.GetBytes("00000000:01:00.0", new Span<byte>(p + 36, 32)); return 0; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] private static int Clock(nint d, int t, uint* v) { *v = d != 101 ? 0u : t == 0 ? 1905u : 7500u; return 0; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] private static int MaxClock(nint d, int t, uint* v) { *v = 2100; return 0; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] private static int Temp(nint d, int t, uint* v) { *v = 83; return 0; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] private static int Power(nint d, uint* v) { *v = 153_000; return 0; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] private static int Limit(nint d, uint* v) { *v = 170_000; return 0; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] private static int Reasons(nint d, ulong* v) { *v = 0x24; return 0; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] private static int G3(nint d, uint* v) { *v = 3; return 0; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] private static int G4(nint d, uint* v) { *v = 4; return 0; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] private static int W8(nint d, uint* v) { *v = 8; return 0; }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] private static int W16(nint d, uint* v) { *v = 16; return 0; }
    // La función nueva de motivos no existe a propósito: obliga a usar la anterior.
    public static nint Export(string n) => n switch
    {
        "nvmlInit_v2" => (nint)(delegate* unmanaged[Cdecl]<int>)&Init, "nvmlShutdown" => (nint)(delegate* unmanaged[Cdecl]<int>)&Shutdown, "nvmlDeviceGetCount_v2" => (nint)(delegate* unmanaged[Cdecl]<uint*, int>)&Count, "nvmlDeviceGetHandleByIndex_v2" => (nint)(delegate* unmanaged[Cdecl]<uint, nint*, int>)&Handle,
        "nvmlDeviceGetPciInfo_v3" => (nint)(delegate* unmanaged[Cdecl]<nint, byte*, int>)&PciInfo, "nvmlDeviceGetClockInfo" => (nint)(delegate* unmanaged[Cdecl]<nint, int, uint*, int>)&Clock, "nvmlDeviceGetMaxClockInfo" => (nint)(delegate* unmanaged[Cdecl]<nint, int, uint*, int>)&MaxClock,
        "nvmlDeviceGetTemperature" => (nint)(delegate* unmanaged[Cdecl]<nint, int, uint*, int>)&Temp, "nvmlDeviceGetPowerUsage" => (nint)(delegate* unmanaged[Cdecl]<nint, uint*, int>)&Power, "nvmlDeviceGetEnforcedPowerLimit" => (nint)(delegate* unmanaged[Cdecl]<nint, uint*, int>)&Limit, "nvmlDeviceGetCurrentClocksThrottleReasons" => (nint)(delegate* unmanaged[Cdecl]<nint, ulong*, int>)&Reasons,
        "nvmlDeviceGetCurrPcieLinkGeneration" => (nint)(delegate* unmanaged[Cdecl]<nint, uint*, int>)&G3, "nvmlDeviceGetMaxPcieLinkGeneration" => (nint)(delegate* unmanaged[Cdecl]<nint, uint*, int>)&G4, "nvmlDeviceGetCurrPcieLinkWidth" => (nint)(delegate* unmanaged[Cdecl]<nint, uint*, int>)&W8, "nvmlDeviceGetMaxPcieLinkWidth" => (nint)(delegate* unmanaged[Cdecl]<nint, uint*, int>)&W16, _ => 0
    };
}

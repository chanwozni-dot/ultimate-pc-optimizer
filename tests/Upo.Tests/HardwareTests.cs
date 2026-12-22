using Upo.Core;
using Upo.Diagnostics;
using Upo.Optimization;
using Upo.Optimization.Providers;
using Upo.Windows;

namespace UpoTests;

public sealed class HardwareTests
{
    private const string Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e", High = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", Saver = "a1841308-3541-4fab-bc81-f71556f20b4a", Best = "ded574b5-45a0-4f42-8737-46345c09c238";
    private const string Hags = @"HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers|HwSchMode";
    private sealed class Fake(string kind, SettingValue v) : ISettingHandler { public string Kind => kind; public bool IsAllowed(string a) => true; public SettingValue Read(string a) => v; public void Write(string a, SettingValue x) => throw new InvalidOperationException("Una evaluación no escribe."); }
    private static GpuInfo Gpu(bool integrated) => new("GPU", integrated ? 512L << 20 : 8L << 30, 8L << 30, 0x1002, integrated, "12_1", null, null);
    private static Dictionary<string, Upo.Core.Optimization> Eval(Action<ModuleResult, AuditData> f, SettingValue? mode = null, SettingValue? reg = null)
    {
        var m = new ModuleResult("m", "m", Category.Cpu); var d = new AuditData(); f(m, d);
        return new CpuGpuProvider().Evaluate(new(DateTimeOffset.Now, TimeSpan.Zero, false, [m], d), new([new Fake("registry", reg ?? SettingValue.Missing), new Fake("directx", SettingValue.Missing), new Fake("power-mode", mode ?? SettingValue.Guid(Guid.Empty))])).ToDictionary(o => o.Id);
    }
    private static Action<ModuleResult, AuditData> Pc(string scheme, bool integrated, int cores = 6, bool battery = false, bool ac = true) => (m, d) =>
    {
        d.Set<GpuInfo>([Gpu(integrated)]); m.Add("cpu.cores", "n", cores, "p"); m.Add("board.battery", "b", battery, "p"); m.Add("power.ac", "c", ac, "p"); m.Add("power.scheme.guid", "g", scheme, "p");
        foreach (var (t, v) in new[] { (PowerTunings.Preference, 33), (PowerTunings.Unparked, 10), (PowerTunings.Boost, 0), (PowerTunings.Cooling, 0), (PowerTunings.PciLink, 1) }) m.Add(PowerTunings.Fact(t), "x", v, "p");
    };

    [Fact] public void Sin_datos_no_propone_nada() => Assert.Empty(Eval((_, _) => { }));
    [Fact] public void Con_placa_dedicada_propone_cada_ajuste_con_su_valor()
    {
        var o = Eval(Pc(High, false)); foreach (var (id, alias, want) in new[] { ("cpu-boost", "PERFBOOSTMODE", 2), ("cooling", "SYSCOOLPOL", 1), ("cpu-unpark", "CPMINCORES", 100), ("pcie-link", "ASPM", 0), ("cpu-preference", "PERFEPP", 0) })
        { var x = o["hw." + id]; Assert.True(x.IsActionable, id); var c = Assert.Single(x.Changes); Assert.Equal("power-ac", c.Handler); Assert.Equal($"{High}|{alias}", c.Address); Assert.Equal(want, c.Desired.AsInt); }
        Assert.False(o["hw.cpu-boost"].SelectedByDefault); Assert.DoesNotContain("hw.power-mode", o.Keys);
    }
    [Fact] public void Con_graficos_integrados_no_fuerza_la_CPU()
    {
        var o = Eval(Pc(High, true)); foreach (var id in new[] { "cpu-unpark", "cpu-preference", "pcie-link" }) { Assert.Equal(FindingState.DoNotModify, o["hw." + id].State); Assert.Empty(o["hw." + id].Changes); }
        Assert.True(Eval(Pc(Balanced, true))["hw.power-mode"].IsActionable);
    }
    [Fact] public void Con_muchos_nucleos_no_toca_los_que_duermen() => Assert.Equal(FindingState.DoNotModify, Eval(Pc(High, false, 16))["hw.cpu-unpark"].State);
    [Fact] public void El_plan_de_ahorro_se_cambia_antes() => Assert.DoesNotContain(Eval(Pc(Saver, false)).Values, x => x.IsActionable);
    [Fact] public void El_modo_de_energia_respeta_la_bateria()
    {
        Assert.True(Eval(Pc(Balanced, false))["hw.power-mode"].SelectedByDefault); Assert.False(Eval(Pc(Balanced, false, battery: true))["hw.power-mode"].SelectedByDefault);
        Assert.Equal(FindingState.DoNotModify, Eval(Pc(Balanced, false, ac: false))["hw.power-mode"].State); Assert.Equal(FindingState.AlreadyOptimal, Eval(Pc(Balanced, false), SettingValue.Guid(Guid.Parse(Best)))["hw.power-mode"].State);
    }
    [Fact] public void La_frecuencia_solo_sube_si_la_pantalla_la_ofrece()
    {
        var o = Eval((_, d) => d.Set<DisplayInfo>([new(@"\\.\DISPLAY1", 1920, 1080, 60, 144), new(@"\\.\DISPLAY2", 1920, 1080, 59, 60), new(@"\\.\DISPLAY3", 800, 600, 1, 1)]));
        Assert.Equal(2, o.Count); var a = o["hw.refresh.display1"]; Assert.True(a.IsActionable); Assert.False(a.SelectedByDefault); Assert.Equal(144, Assert.Single(a.Changes).Desired.AsInt); Assert.Equal(FindingState.AlreadyOptimal, o["hw.refresh.display2"].State);
    }
    [Fact] public void La_programacion_por_hardware_exige_compatibilidad()
    {
        static Action<ModuleResult, AuditData> H(bool can, bool on) => (m, _) => { m.Add("gaming.hags.supported", "s", can, "p"); m.Add("gaming.hags.enabled", "e", on, "p"); };
        Assert.Equal(FindingState.Incompatible, Eval(H(false, false))["hw.gpu-scheduling"].State); Assert.Equal(FindingState.AlreadyOptimal, Eval(H(true, true))["hw.gpu-scheduling"].State);
        var o = Eval(H(true, false))["hw.gpu-scheduling"]; Assert.True(o.IsActionable); Assert.False(o.SelectedByDefault); Assert.Equal(Hags, Assert.Single(o.Changes).Address); Assert.Equal(FindingState.DoNotModify, Eval(H(true, false), reg: SettingValue.DWord(2))["hw.gpu-scheduling"].State);
    }
    [Fact] public void Los_manejadores_rechazan_lo_que_no_esta_en_la_lista()
    {
        var p = new PowerTuningHandler(); var g = Native.ActiveScheme(); Assert.True(p.IsAllowed($"{g}|ASPM")); foreach (var a in new[] { $"{g}|OTRO", "ASPM", "x|ASPM", $"{g}|", "" }) Assert.False(p.IsAllowed(a), a);
        Assert.Throws<InvalidOperationException>(() => p.Write($"{g}|ASPM", SettingValue.DWord(3))); Assert.Throws<InvalidOperationException>(() => p.Write($"{Guid.NewGuid()}|ASPM", SettingValue.DWord(0)));
        Assert.Throws<InvalidOperationException>(() => new PowerModeHandler().Write("active", SettingValue.Guid(Guid.NewGuid())));
        var d = new DisplayHzHandler(); Assert.True(d.IsAllowed(@"\\.\DISPLAY1")); Assert.False(d.IsAllowed(@"\\.\DISPLAY1\x")); Assert.False(d.IsAllowed("")); foreach (var s in Native.Displays().Take(1)) Assert.Throws<InvalidOperationException>(() => d.Write(s.Device, SettingValue.DWord(9999)));
        Assert.True(new DirectXTokenHandler().IsAllowed("DirectXUserGlobalSettings|AutoHDREnable")); Assert.False(new DirectXTokenHandler().IsAllowed(@"C:\a.exe|AutoHDREnable"));
    }

    // ---- Qué limita ----
    private static HardwareSample S(double? gpu, double core, double cpu = 40, double? temp = 60, double vram = 4, double free = 6, double? limit = 100) => new(cpu, core, 4, limit, gpu, null, null, temp, null, null, vram, 8, free, 16);
    private static BottleneckResult J(HardwareSample s) => Bottleneck.Judge(Enumerable.Repeat(s, 10).ToList());
    [Fact] public void Reconoce_cada_limite()
    {
        Assert.Equal(Limit.Gpu, J(S(98, 70)).Limit); Assert.Equal(Limit.Cpu, J(S(60, 97)).Limit); Assert.Equal(Limit.Headroom, J(S(60, 50)).Limit); Assert.Equal(Limit.NoLoad, J(S(3, 20)).Limit); Assert.Equal(Limit.Memory, J(S(98, 97, free: 0.5)).Limit); Assert.Equal(Limit.Vram, J(S(98, 70, vram: 7.9)).Limit); Assert.Equal(Limit.Unknown, J(S(null, 97)).Limit);
        Assert.Equal(Limit.Unknown, Bottleneck.Judge([S(98, 70)]).Limit); Assert.NotEmpty(J(S(60, 97)).ForQuality); Assert.Equal(2, J(S(98, 70, temp: 95, limit: 80)).Warnings.Count);
    }

    [Fact] public void Un_instante_con_poca_RAM_no_basta_para_culparla()
    {
        static HardwareSample R(double free, double total) => new(40, 70, 4, 100, 98, null, null, 60, null, null, 4, 8, free, total);
        Assert.Equal(Limit.Gpu, Bottleneck.Judge([R(0.3, 16), .. Enumerable.Repeat(R(6, 16), 9)]).Limit); Assert.Equal(Limit.Gpu, J(R(3, 64)).Limit); Assert.Equal(Limit.Memory, J(R(1, 64)).Limit);
    }
    [Fact] public void Si_el_juego_oculta_sus_hilos_no_afirma_que_sobra_margen()
    {
        Assert.Equal(Limit.Unknown, J(S(60, 50) with { GameThread = false }).Limit); Assert.Equal(Limit.Headroom, J(S(60, 50) with { GameThread = true }).Limit); Assert.Equal(Limit.Gpu, J(S(98, 50) with { GameThread = false }).Limit);
        Assert.Equal(Limit.Headroom, Bottleneck.Judge([S(60, 50) with { GameThread = false }, .. Enumerable.Repeat(S(60, 50) with { GameThread = true }, 9)]).Limit);
    }
    /// <summary>WARP dibuja con el procesador, así que siempre comparte la RAM: comprueba la consulta sin depender de la gráfica.</summary>
    [Fact] public void Direct3D_dice_si_la_grafica_comparte_la_RAM()
    {
        Assert.True(Upo.Windows.Dxgi.Unified(0)); foreach (var a in Upo.Windows.Dxgi.Enumerate()) Console.WriteLine($"{a.Name}: {a.Unified}");
    }

    // ---- Medición real ----
    [Fact] public void Los_sensores_leen_valores_posibles()
    {
        using var s = new LiveSensors(); Thread.Sleep(500); var x = s.Read(); Assert.InRange(x.Cpu, 0, 100); Assert.InRange(x.TopCore, 0, 100); Assert.True(x.RamTotalGb > 1 && x.RamFreeGb < x.RamTotalGb); if (x.GpuTemp is { } t) Assert.InRange(t, 1, 150); if (x.Gpu is { } g) Assert.InRange(g, 0, 100);
    }
    [Fact] public void Una_CPU_ocupada_se_refleja_en_el_nucleo_mas_cargado()
    {
        var c = new Native.CoreSampler(); var w = System.Diagnostics.Stopwatch.StartNew(); while (w.ElapsedMilliseconds < 700) { } var l = c.Next(); Assert.Equal(Environment.ProcessorCount, l.Count); Assert.True(l.Max() > 30);
    }
    [Fact] public void La_prueba_de_CPU_mide_y_se_puede_cancelar()
    {
        var one = HardwareBench.Cpu(1, TimeSpan.FromSeconds(1.2), default); Assert.Equal(12, one.Count); Assert.True(one.Average() > 1); using var c = new CancellationTokenSource(); c.Cancel(); Assert.Throws<OperationCanceledException>(() => HardwareBench.Cpu(1, TimeSpan.FromSeconds(1), c.Token));
    }
    /// <summary>Con el dispositivo por software de Direct3D para que funcione igual en máquinas sin gráfica.</summary>
    [Fact] public void La_prueba_de_grafica_calcula_y_copia() { var l = HardwareBench.Gpu(0, TimeSpan.FromSeconds(0.3), true, default); Assert.Equal(2, l.Count); Assert.All(l, s => { Assert.True(s.Values.Count >= 6); Assert.All(s.Values, v => Assert.True(v > 0 && double.IsFinite(v))); }); }

    /// <summary>Escribe de verdad cada ajuste nuevo, lo lee y lo deja como estaba, también los que esta máquina ya tiene bien.</summary>
    [DisposableMachineFact] public void Cada_parametro_se_escribe_se_lee_y_se_restaura()
    {
        var h = new PowerTuningHandler(); var g = Native.ActiveScheme(); var n = 0;
        foreach (var t in PowerTunings.All)
        {
            var a = $"{g}|{t.Alias}"; SettingValue old; try { old = h.Read(a); } catch (System.ComponentModel.Win32Exception) { Console.WriteLine($"{t.Alias}: no existe aquí"); continue; }
            var other = SettingValue.DWord(old.AsInt == 0 ? 1 : 0); h.Write(a, other); Assert.Equal(other.AsInt, h.Read(a).AsInt); h.Write(a, old); Assert.Equal(old.AsInt, h.Read(a).AsInt); n++; Console.WriteLine($"{t.Alias}: {old.AsInt} -> {other.AsInt} -> {old.AsInt}");
        }
        Assert.True(n > 0);
        foreach (var d in Native.Displays()) Console.WriteLine($"pantalla: {d}");
    }
}

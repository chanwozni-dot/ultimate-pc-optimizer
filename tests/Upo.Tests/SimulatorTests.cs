using Upo.Core;
using Upo.Optimization;
using Upo.Optimization.Providers;
using Upo.Windows;

namespace UpoTests;

public sealed class SimulatorTests
{
    private static SimPc Vega => Simulator.Presets[0].Pc;
    private sealed class Reg(Dictionary<string, SettingValue> v) : ISettingHandler
    {
        public string Kind => "registry"; public bool IsAllowed(string a) => true; public SettingValue Read(string a) => v.GetValueOrDefault(a) ?? SettingValue.Missing; public void Write(string a, SettingValue x) => v[a] = x;
    }
    private static List<Upo.Core.Optimization> Lean(double? ram, Dictionary<string, SettingValue> v)
    {
        var m = new ModuleResult("m", "m", Category.Memoria); if (ram is { } r) m.Add("mem.total", "RAM", r, "prueba"); return new LeanProvider().Evaluate(new(DateTimeOffset.Now, TimeSpan.Zero, false, [m], new()), new([new Reg(v)])).ToList();
    }
    private const string ChromePath = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe|", Saver = @"HKLM\SOFTWARE\Policies\Google\Chrome|HighEfficiencyModeEnabled";

    [Fact] public void Cada_equipo_recibe_entre_40_y_80_soluciones_sin_repetir()
    {
        foreach (var (_, p) in Simulator.Presets)
        {
            var s = Simulator.Solutions(p); Assert.InRange(s.Count, 40, 80); Assert.Equal(s.Count, s.Select(x => x.Id).Distinct().Count()); Assert.Equal(s.Count, s.Select(x => x.Title).Distinct().Count());
            Assert.All(s, x => { Assert.NotEmpty(x.Why); Assert.NotEmpty(x.How); Assert.True(x.Source is null || x.Source.StartsWith("https://")); Assert.Equal(x.Who == Who.Aplicacion, x.Catalog is not null); });
        }
    }
    [Fact] public void Lo_que_dice_aplicar_la_aplicacion_existe_en_el_catalogo()
    {
        var source = string.Join('\n', Directory.GetFiles(Root("src/Upo.Optimization"), "*.cs", SearchOption.AllDirectories).Where(f => !f.EndsWith("Simulator.cs") && !f.Contains("\\obj\\")).Select(File.ReadAllText));
        foreach (var s in Simulator.Solutions(Vega).Where(s => s.Catalog is not null))
            Assert.True(LeanSettings.All.Any(l => l.Id == s.Catalog) || s.Catalog!.StartsWith("restore.") && ConfigChecks.All.Any(c => c.Default is not null && "restore." + c.Id == s.Catalog) || source.Contains('"' + s.Catalog!.TrimEnd('.')), s.Catalog);
    }
    private static string Root(string sub) { var d = new DirectoryInfo(Path.GetDirectoryName(Here())!); while (!Directory.Exists(Path.Combine(d.FullName, sub))) d = d.Parent!; return Path.Combine(d.FullName, sub); }
    private static string Here([System.Runtime.CompilerServices.CallerFilePath] string p = "") => p;

    [Fact] public void Las_soluciones_dependen_del_equipo()
    {
        HashSet<string> Ids(SimPc p) => Simulator.Solutions(p).Select(s => s.Id).ToHashSet();
        Assert.Superset(new HashSet<string> { "hw.dual", "bios.xmp", "hw.ram", "bios.uma-keep" }, Ids(Vega));
        var good = Ids(Vega with { Ram = 16, Sticks = 2, RamSpeed = 3200 }); Assert.DoesNotContain("hw.dual", good); Assert.DoesNotContain("bios.xmp", good); Assert.DoesNotContain("hw.ram", good); Assert.Contains("bios.uma", good); Assert.DoesNotContain("bios.uma-keep", good);
        Assert.Contains("hw.ssd", Ids(Vega with { Ssd = false })); Assert.DoesNotContain("hw.ssd", Ids(Vega)); Assert.DoesNotContain("mode.res", Ids(Vega with { Integrated = false, GpuGb = 6 }));
    }
    [Fact] public void Los_FPS_parten_de_lo_publicado_y_reproducen_la_medicion_de_ajuste()
    {
        Assert.Equal(Simulator.FsrGain, Simulator.Scale(4 / 9.0), 6); Assert.Equal(1, Simulator.Scale(1), 6);
        var l = Simulator.Ladder(Vega); Assert.Equal(18, Assert.Single(l, s => s.Measured).Fps); Assert.Equal(l.OrderBy(s => s.Fps), l); Assert.Contains("falta RAM", Simulator.Verdict(Vega));
        Assert.Empty(Simulator.Ladder(Vega with { Fps1080Low = null })); Assert.Contains("no se estiman", Simulator.Verdict(Vega with { Fps1080Low = null }));
    }
    [Fact] public void Un_equipo_sin_datos_no_cumple_ni_incumple()
    {
        var p = Simulator.From(new(DateTimeOffset.Now, TimeSpan.Zero, false, [], new())); Assert.All(Simulator.Compare(p), r => Assert.Equal(Fit.Unknown, r.Fit)); Assert.Empty(Simulator.Ladder(p));
        Assert.Equal(Fit.Short, Simulator.Compare(Vega).Single(r => r.Part == "RAM").Fit); Assert.Equal(Fit.Ok, Simulator.Compare(Vega with { Ram = 16 }).Single(r => r.Part == "RAM").Fit);
    }
    [Fact] public void El_ahorro_solo_se_ofrece_si_el_programa_existe_y_nadie_lo_configuro()
    {
        Assert.Empty(Lean(null, [])); Assert.All(Lean(8, []).Where(o => LeanSettings.All.Concat(OptionalSettings.All).Single(l => l.Id == o.Id).App is not null), o => Assert.Equal(FindingState.Incompatible, o.State));
        Upo.Core.Optimization One(SettingValue? v) { var d = new Dictionary<string, SettingValue> { [ChromePath] = SettingValue.Text("x") }; if (v is not null) d[Saver] = v; return Lean(8, d).Single(o => o.Id == "lean.chrome.highefficiencymodeenabled"); }
        Assert.True(One(null).IsActionable); Assert.Equal(FindingState.AlreadyOptimal, One(SettingValue.DWord(1)).State); Assert.Equal(FindingState.DoNotModify, One(SettingValue.DWord(0)).State);
    }
    [Fact] public void Las_directivas_de_ahorro_estan_permitidas_y_no_tocan_la_seguridad()
    {
        var h = WindowsHandlers.Create(); Assert.Equal(LeanSettings.All.Count, LeanSettings.All.Select(l => l.Id).Distinct().Count());
        Assert.All(LeanSettings.All, l => { Assert.True(h.IsAllowed("registry", l.Address)); Assert.DoesNotContain("Defender", l.Address); Assert.DoesNotContain("SmartScreen", l.Address); Assert.DoesNotContain("Firewall", l.Address); Assert.NotEmpty(l.Loss); });
        Assert.False(h.IsAllowed("registry", @"HKLM\SOFTWARE\Policies\Microsoft\Edge|SmartScreenEnabled"));
    }
}

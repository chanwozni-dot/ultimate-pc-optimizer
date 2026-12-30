using Upo.Core;
using Upo.Diagnostics;
using Upo.Optimization;
using Upo.Optimization.Providers;
using Upo.Windows;
using Optimization = Upo.Core.Optimization;

namespace UpoTests;

public sealed class SavingsTests
{
    private static readonly Guid Saver = new("a1841308-3541-4fab-bc81-f71556f20b4a"), Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");

    private static Optimization O(string id, FindingState state = FindingState.Opportunity, RiskLevel risk = RiskLevel.Low)
        => new(EngineTests.Def(id) with { Risk = risk }, state, "", "", "", [new("registry", "x" + id, SettingValue.Missing, SettingValue.DWord(1))]);

    [Fact] public void El_boton_de_ahorro_toma_todo_lo_que_ahorra_y_nada_de_riesgo_alto()
    {
        Optimization[] items = [O("lean.edge.startupboostenabled"), O("opt.win.maps"), O("sav.win.copilot"), O("windows.visual.DropShadow"), O("savings.power.saver", risk: RiskLevel.Medium),
            O("startup.hkcu\\run|x"), O("windows.power.balanced"), O("opt.win.hecho", FindingState.AlreadyOptimal), O("sav.win.alto", risk: RiskLevel.High), O("gaming.mode.enable"), O("task.logon.\\x")];
        Assert.Equal(["lean.edge.startupboostenabled", "opt.win.maps", "sav.win.copilot", "windows.visual.DropShadow", "savings.power.saver"], SavingsPlan.Select(items).Select(o => o.Id));
    }

    [Fact] public void El_plan_economizador_se_ofrece_solo_si_esta_disponible_y_no_activo()
    {
        static AuditReport Power(Guid active, bool available)
        {
            var m = new ModuleResult("power", "Energía", Category.Windows);
            m.Add("power.scheme.guid", "Identificador", active.ToString(), "PowerGetActiveScheme"); m.Add("power.scheme", "Plan activo", "Nombre", "PowerGetActiveScheme"); m.Add("power.saver.available", "Economizador disponible", available, "PowerEnumerate");
            return new(DateTimeOffset.Now, TimeSpan.Zero, false, [m], new());
        }
        var h = new SettingHandlers([]);
        var o = Assert.Single(new SavingsProvider().Evaluate(Power(Balanced, true), h));
        Assert.True(o.IsActionable); Assert.True(o.Definition.RequiresAdmin); Assert.Equal("power-scheme", Assert.Single(o.Changes).Handler); Assert.Equal(Saver, Guid.Parse(o.Changes[0].Desired.Data!));
        var already = Assert.Single(new SavingsProvider().Evaluate(Power(Saver, true), h)); Assert.Equal(FindingState.AlreadyOptimal, already.State); Assert.False(already.IsActionable);
        var missing = Assert.Single(new SavingsProvider().Evaluate(Power(Balanced, false), h)); Assert.Equal(FindingState.Incompatible, missing.State);
        Assert.Empty(new SavingsProvider().Evaluate(new(DateTimeOffset.Now, TimeSpan.Zero, false, [new ModuleResult("m", "m", Category.Windows)], new()), h));
    }

    [Fact] public void Los_ajustes_nuevos_de_ahorro_son_opcionales_unicos_y_permitidos()
    {
        var h = WindowsHandlers.Create();
        Assert.True(SavingsSettings.All.Count >= 40, $"Solo hay {SavingsSettings.All.Count}.");
        Assert.Equal(SavingsSettings.All.Count, SavingsSettings.All.Select(l => l.Id).Distinct().Count());
        Assert.All(SavingsSettings.All, l =>
        {
            Assert.True(l.Optional, l.Id); Assert.StartsWith("sav.", l.Id); Assert.True(h.IsAllowed("registry", l.Address), l.Address); Assert.StartsWith("https://", l.Doc);
            Assert.NotEmpty(l.Reason); Assert.NotEmpty(l.Benefit); Assert.NotEmpty(l.Loss);
            foreach (var bad in new[] { "Defender", "SmartScreen", "Firewall", "WindowsUpdate", "Safebrowsing", "DeviceGuard", "Lsa", "UAC", "EnableLUA", "SystemRestore" }) Assert.DoesNotContain(bad, l.Address, StringComparison.OrdinalIgnoreCase);
        });
        Assert.Contains(SavingsSettings.All, l => l.Address == @"HKLM\SOFTWARE\Policies\Microsoft\Windows\CloudContent|DisableWindowsConsumerFeatures");
    }
}

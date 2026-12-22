using Upo.Core;

namespace Upo.Optimization.Providers;

/// <summary>Ahorro de RAM y CPU con directivas documentadas. Si alguien ya configuró una, se respeta.</summary>
public sealed class LeanProvider : IOptimizationProvider
{
    public string Name => "Menos RAM y CPU en segundo plano";
    private const string Paths = @"\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\";
    public IEnumerable<Core.Optimization> Evaluate(AuditReport a, SettingHandlers handlers)
    {
        if ((a.Number("mem.installed") ?? a.Number("mem.total")) is not { } ram) yield break;
        var registry = handlers.Get("registry", LeanSettings.All[0].Address); var p = HardwareProfile.From(a); var low = ram < 17;
        bool Installed(string exe) => registry.Read("HKLM" + Paths + exe + "|").Kind != ValueKind.Missing || registry.Read("HKCU" + Paths + exe + "|").Kind != ValueKind.Missing;
        var apps = LeanSettings.All.Select(l => l.App).OfType<string>().Distinct().ToDictionary(x => x, Installed);
        foreach (var l in LeanSettings.All)
        {
            var def = new OptimizationDefinition
            {
                Id = l.Id, Name = l.Name, Category = l.Category, Description = "Aplica una directiva oficial que se puede quitar en cualquier momento.", Reason = l.Reason, Benefit = l.Benefit + " La cantidad depende de tu uso y no se ha medido.", BenefitLevel = BenefitLevel.Moderate,
                Risks = l.Loss + (l.App is null ? "" : " El navegador mostrará que está «administrado por tu organización» y no dejará cambiar esta opción hasta que la restaures."), Risk = l.Costly ? RiskLevel.Medium : RiskLevel.Low,
                Compatibility = l.App is null ? l.MinBuild >= 22000 ? "Windows 11" : "Windows 10 y 11" : "Equipos con este navegador", RequiresAdmin = true, Requirements = "Administrador", Restart = l.App is null ? RestartNeed.Reboot : RestartNeed.AppRestart,
                ApplyMethod = "Registro: " + l.Address, Documentation = l.Doc, Hardware = "Más útil con 16 GB de RAM o menos"
            };
            if (l.App is not null && !apps[l.App]) { yield return new(def, FindingState.Incompatible, "No instalado", "Sin cambios", "El navegador no está instalado.", []); continue; }
            if (Environment.OSVersion.Version.Build < l.MinBuild) { yield return new(def, FindingState.Incompatible, "No disponible", "Sin cambios", "Requiere Windows 11.", []); continue; }
            var v = handlers.Get("registry", l.Address).Read(l.Address);
            if (v.AsInt == l.Value) yield return new(def, FindingState.AlreadyOptimal, "Aplicada", "Aplicada", "Ya está aplicada.", []);
            else if (v.Kind != ValueKind.Missing) yield return new(def, FindingState.DoNotModify, $"Configurada ({v.Data})", "Sin cambios", "Alguien ya configuró esta directiva con otro valor. Se respeta.", []);
            else yield return new(def, low ? FindingState.Opportunity : FindingState.Improvable, "Sin configurar", "Aplicada", low ? "Con 16 GB o menos conviene liberar esta memoria." : "Tienes RAM de sobra: ganarás poco.", [new("registry", l.Address, v, SettingValue.DWord(l.Value))], p.IsConstrained && low && !l.Costly);
        }
    }
}

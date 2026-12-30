using Upo.Core;

namespace Upo.Optimization.Providers;

/// <summary>Plan de energía Economizador: baja el consumo de CPU y gráfica a cambio de rendimiento. Se revierte como cualquier ajuste.</summary>
public sealed class SavingsProvider : IOptimizationProvider
{
    public string Name => "Ahorro de energía";
    private static readonly Guid Saver = new("a1841308-3541-4fab-bc81-f71556f20b4a");
    public IEnumerable<Core.Optimization> Evaluate(AuditReport a, SettingHandlers handlers)
    {
        if (a.Fact("power.scheme.guid")?.Value is not string s || !Guid.TryParse(s, out var active)) yield break;
        var def = new OptimizationDefinition
        {
            Id = "savings.power.saver", Name = "Cambiar al plan de energía Economizador", Category = Category.Windows,
            Description = "Selecciona el plan Economizador de Windows, que limita la frecuencia de la CPU y la energía de la gráfica.",
            Reason = "El plan activo deja a la CPU y a la gráfica subir más de lo necesario cuando el equipo solo trabaja o está quieto.",
            Benefit = "Menos consumo, calor y ruido, y más autonomía en portátiles. La cantidad depende de tu uso y no se ha medido.", BenefitLevel = BenefitLevel.Significant,
            Risks = "La CPU y la gráfica trabajan a menos frecuencia: los juegos y los programas pesados van más lentos. Se puede deshacer en cualquier momento.",
            Risk = RiskLevel.Medium, Compatibility = "Equipos con el plan Economizador instalado", RequiresAdmin = true, Requirements = "Administrador",
            ApplyMethod = "PowerSetActiveScheme con el plan Economizador.", Documentation = "https://learn.microsoft.com/windows/win32/power/power-policy-settings"
        };
        var name = a.Text("power.scheme");
        if (active == Saver) yield return new(def, FindingState.AlreadyOptimal, name, name, "El plan Economizador ya está activo.", []);
        else if (a.Flag("power.saver.available") != true) yield return new(def, FindingState.Incompatible, name, "Sin cambios", "El plan Economizador no está disponible en este equipo.", []);
        else yield return new(def, FindingState.Opportunity, name, "Economizador", "El plan actual consume más de lo necesario cuando el equipo no está a pleno rendimiento.", [new("power-scheme", "active", SettingValue.Guid(active), SettingValue.Guid(Saver))], false);
    }
}

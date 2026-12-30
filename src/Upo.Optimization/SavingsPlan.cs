using Upo.Core;

namespace Upo.Optimization;

/// <summary>Qué ajustes entran en el botón Ahorro total. La vigilancia de procesos de fondo va aparte, en Upo.Windows.Savings.</summary>
public static class SavingsPlan
{
    private static readonly string[] Prefixes = ["lean.", "opt.", "sav.", "savings.", "windows.visual."];
    /// <summary>Todo lo que ahorra CPU, RAM, GPU o red, sea aplicable ahora y de riesgo no alto.</summary>
    public static bool IsSavings(Core.Optimization o) => o.IsActionable && o.Definition.Risk != RiskLevel.High
        && Prefixes.Any(p => o.Id.StartsWith(p, StringComparison.Ordinal));
    public static IReadOnlyList<Core.Optimization> Select(IEnumerable<Core.Optimization> items) => items.Where(IsSavings).ToList();
}

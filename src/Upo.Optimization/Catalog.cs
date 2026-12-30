using System.ComponentModel;
using Upo.Core;
using Upo.Optimization.Providers;
using Upo.Optimization.Rules;

namespace Upo.Optimization;

/// <summary>Catálogo extensible: añadir una regla a la lista basta para que se evalúe, se cuente y se muestre.</summary>
public sealed class Catalog(IReadOnlyList<Rule> rules)
{
    public IReadOnlyList<Rule> Rules { get; } = rules;
    public static Catalog CreateDefault() => new([.. SystemRules.All(), .. SoftwareRules.All(),
        Wrap("opt.visual", new VisualEffectsProvider(), Category.Windows, "SystemParametersInfo, perfil de hardware", "El efecto está activo y el perfil es Bajo o Ultra bajo"),
        Wrap("opt.power", new PowerProvider(), Category.Windows, "PowerGetActiveScheme", "El plan activo es Economizador y existe Equilibrado"),
        Wrap("opt.gaming", new GamingProvider(), Category.Videojuegos, "Registro GameBar y DirectX", "El Modo de juego está desactivado o la presentación moderna no está activa"),
        Wrap("opt.game-gpu", new GamePreferenceProvider(), Category.Gpu, "DXGI, manifiestos, preferencias DirectX", "Hay GPU integrada y dedicada, y el juego no tiene preferencia"),
        Wrap("opt.lean", new LeanProvider(), Category.Memoria, "Directivas de Edge, Chrome y Windows", "El programa está instalado y nadie ha configurado la directiva"),
        Wrap("opt.savings", new SavingsProvider(), Category.Windows, "PowerEnumerate y PowerGetActiveScheme", "El plan Economizador está disponible y el plan activo no lo es"),
        Wrap("opt.cpu-gpu", new CpuGpuProvider(), Category.Cpu, "Plan de energía, pantallas, D3DKMT", "Un parámetro del plan, la frecuencia de la pantalla o la programación de la gráfica resta rendimiento"),
        Wrap("opt.startup", new StartupProvider(), Category.Aplicaciones, "Registro Run, carpetas de inicio, procesos", "Un programa que no es seguridad, controlador ni actualizador se inicia con Windows")]);

    public static Rule Wrap(string id, IOptimizationProvider p, Category c, string sources, string condition) => new(new(id, p.Name, c, sources, condition) { Risk = RiskLevel.Low, Benefit = "Según la ficha", Apply = "Según la ficha", Verify = "Relectura del valor", Revert = "Restaura el valor original" },
        x => { foreach (var o in p.Evaluate(x.Report, x.Handlers)) x.Offer(o); });

    public CatalogResult Evaluate(AuditReport report, SettingHandlers handlers, IObservationQuery? observations = null) => RuleEngine.Run(Rules, report, handlers, observations);
}

public sealed class SelectableOptimization(Core.Optimization value, SelectionModel owner) : INotifyPropertyChanged
{
    private bool _selected;
    public event PropertyChangedEventHandler? PropertyChanged;
    public Core.Optimization Value { get; } = value;
    public bool IsSelected
    {
        get => _selected;
        set { if (_selected == value || !Value.IsActionable) return; _selected = value; owner.OnToggled(value); PropertyChanged?.Invoke(this, new(nameof(IsSelected))); }
    }
}

public sealed record OptimizationFilter(string Text = "", Category? Category = null, RiskLevel? Risk = null, BenefitLevel? Benefit = null, bool? NeedsRestart = null, bool? Selected = null, FindingState? State = null, string? Hardware = null, bool OnlyActionable = true);

/// <summary>Selección individual con contador O(1), independiente de la interfaz.</summary>
public sealed class SelectionModel
{
    private bool _bulk;
    public IReadOnlyList<SelectableOptimization> Items { get; }
    public int Total { get; }
    public int SelectedCount { get; private set; }
    public int DiscardedCount => Total - SelectedCount;
    public event Action? Changed;

    /// <summary>Lo que viene marcado: aplicable, recomendado en su ficha y de riesgo bajo.</summary>
    public static bool Recommended(Core.Optimization o) => o.IsActionable && o.SelectedByDefault && o.Definition.Risk == RiskLevel.Low;

    /// <summary>Al reevaluar se conserva lo que el usuario ya había marcado o desmarcado.</summary>
    public SelectionModel(IEnumerable<Core.Optimization> items, SelectionModel? previous = null)
    {
        Items = items.Select(o => new SelectableOptimization(o, this)).ToList();
        Total = Items.Count(i => i.Value.IsActionable);
        var before = previous?.Items.Where(i => i.Value.IsActionable).ToDictionary(i => i.Value.Id, i => i.IsSelected) ?? [];
        SetMany(Items.Where(i => before.TryGetValue(i.Value.Id, out var was) ? was : Recommended(i.Value)), true);
    }
    internal void OnToggled(bool on) { SelectedCount += on ? 1 : -1; if (!_bulk) Changed?.Invoke(); }
    public void SetMany(IEnumerable<SelectableOptimization> items, bool on)
    {
        _bulk = true;
        try { foreach (var i in items.ToList()) i.IsSelected = on; } finally { _bulk = false; }
        Changed?.Invoke();
    }
    public List<SelectableOptimization> Filter(OptimizationFilter f) => Items.Where(i =>
    {
        var d = i.Value.Definition;
        return (!f.OnlyActionable || i.Value.IsActionable) && (f.Category is null || d.Category == f.Category) && (f.Risk is null || d.Risk == f.Risk) && (f.Benefit is null || d.BenefitLevel == f.Benefit)
            && (f.NeedsRestart is null || (d.Restart is RestartNeed.Reboot or RestartNeed.SignOut) == f.NeedsRestart) && (f.Selected is null || i.Value.IsActionable && i.IsSelected == f.Selected)
            && (f.State is null || i.Value.State == f.State) && (f.Hardware is null || d.Hardware == f.Hardware)
            && (f.Text.Length == 0 || d.Name.Contains(f.Text, StringComparison.CurrentCultureIgnoreCase) || d.Description.Contains(f.Text, StringComparison.CurrentCultureIgnoreCase));
    }).ToList();
}

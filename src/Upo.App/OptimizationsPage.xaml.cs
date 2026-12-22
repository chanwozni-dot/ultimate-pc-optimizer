using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Upo.Core;
using Upo.Data;
using Upo.Optimization;
using Upo.Windows;

namespace Upo.App;

/// <summary>Fila enlazable; se crea solo al filtrar y la lista virtualiza sus contenedores.</summary>
public sealed partial class OptRow : INotifyPropertyChanged
{
    public OptRow(SelectableOptimization item) { Item = item; item.PropertyChanged += (_, _) => PropertyChanged?.Invoke(this, new(nameof(Checked))); }
    public event PropertyChangedEventHandler? PropertyChanged;
    public SelectableOptimization Item { get; }
    public bool Checked { get => Item.IsSelected; set => Item.IsSelected = value; }
    public bool Enabled => Item.Value.IsActionable;
    public string Name => Item.Value.Definition.Name;
    public string Meta => $"{Texts.Of(Item.Value.State)} · {Texts.Of(Item.Value.Definition.Risk)} · {Item.Value.Current} → {Item.Value.Proposed}{(Item.Value.Definition.RequiresAdmin ? " · Administrador" : "")}";
}

public sealed partial class OptimizationsPage : Page
{
    private static AppState S => App.State;
    private SelectionModel? _model;
    private Dictionary<string, OptRow> _rows = [];
    private bool _init;
    private sealed record Choice(string Text, object? Value) { public override string ToString() => Text; }

    public OptimizationsPage()
    {
        InitializeComponent();
        Fill(View, [new("Aplicables", "on"), new("Solo seleccionadas", "sel"), new("Solo descartadas", "des"), new("Todo lo evaluado", "all"), .. Enum.GetValues<FindingState>().Select(v => new Choice(Texts.Of(v), v))]);
        Fill(Cat, [new("Todas las categorías", null), .. Enum.GetValues<Category>().Select(v => new Choice(Texts.Of(v), v))]);
        Fill(Risk, [new("Cualquier riesgo", null), .. Enum.GetValues<RiskLevel>().Select(v => new Choice(Texts.Of(v), v))]);
        Fill(Benefit, [new("Cualquier beneficio", null), .. Enum.GetValues<BenefitLevel>().Select(v => new Choice(Texts.Of(v), v))]);
        Fill(Restart, [new("Con o sin reinicio", null), new("Requiere reiniciar o cerrar sesión", true), new("Sin reiniciar ni cerrar sesión", false)]);
        Loaded += (_, _) => { S.Changed += Bind; Bind(); }; Unloaded += (_, _) => { S.Changed -= Bind; if (_model is not null) _model.Changed -= Count; };
    }
    private static void Fill(ComboBox c, List<Choice> l) { c.ItemsSource = l; c.SelectedIndex = 0; }
    private static object? Val(ComboBox c) => (c.SelectedItem as Choice)?.Value;

    private void Bind()
    {
        if (_model != S.Selection || !_init)
        {
            if (_model is not null) _model.Changed -= Count;
            _model = S.Selection; _init = false;
            _rows = _model?.Items.ToDictionary(i => i.Value.Id, i => new OptRow(i)) ?? [];
            Fill(Hw, [new("Cualquier hardware", null), .. (_model?.Items.Select(i => i.Value.Definition.Hardware).Distinct().Order() ?? Enumerable.Empty<string>()).Select(h => new Choice(h, h))]);
            if (_model is not null) _model.Changed += Count;
            _init = true; Refresh();
        }
        Count();
    }
    private void Count()
    {
        Counter.Text = _model is null ? "Analiza el equipo desde el Panel para obtener resultados." : $"Detectadas: {_model.Total:N0}   Seleccionadas: {_model.SelectedCount:N0}   Descartadas: {_model.DiscardedCount:N0}";
        ApplyButton.IsEnabled = _model?.SelectedCount > 0 && !S.Scanning && !S.Applying && S.Engine is not null; if (S.DbError is not null) Status.Text = S.DbError;
    }
    private List<SelectableOptimization> Current()
    {
        var v = Val(View);
        return _model?.Filter(new(Search.Text.Trim(), Val(Cat) as Category?, Val(Risk) as RiskLevel?, Val(Benefit) as BenefitLevel?, Val(Restart) as bool?, v switch { "sel" => true, "des" => false, _ => null }, v as FindingState?, Val(Hw) as string, v is "on" or "sel" or "des")) ?? [];
    }
    private void Refresh()
    {
        if (!_init) return;
        var l = Current(); Items.ItemsSource = l.Select(i => _rows[i.Value.Id]).ToList();
        Empty.Text = l.Count > 0 ? "" : _model is null ? "Sin análisis." : _model.Total == 0 && Val(View) is "on" ? "No hay cambios que recomendar. Elige «Todo lo evaluado» para ver qué se comprobó." : "Ningún resultado con estos filtros.";
    }
    private void OnSearch(AutoSuggestBox s, AutoSuggestBoxTextChangedEventArgs e) => Refresh();
    private void OnFilter(object s, SelectionChangedEventArgs e) => Refresh();
    private void OnAll(object s, RoutedEventArgs e) => _model?.SetMany(_model.Items, true);
    private void OnNone(object s, RoutedEventArgs e) => _model?.SetMany(_model.Items, false);
    private void OnShownOn(object s, RoutedEventArgs e) => _model?.SetMany(Current(), true);
    private void OnShownOff(object s, RoutedEventArgs e) => _model?.SetMany(Current(), false);

    private void OnItem(object s, SelectionChangedEventArgs e)
    {
        if (Items.SelectedItem is not OptRow r) return;
        var (o, d) = (r.Item.Value, r.Item.Value.Definition); static string L(IReadOnlyList<string> l) => l.Count == 0 ? "Ninguna" : string.Join(", ", l);
        DName.Text = d.Name;
        Detail.ItemsSource = new List<Row> { new("Valoración", $"{Texts.Of(o.State)}. {o.Assessment}"), new("Configuración actual", o.Current), new("Configuración propuesta", o.Proposed), new("Descripción", d.Description), new("Motivo", d.Reason), new("Beneficio esperado", $"{Texts.Of(d.BenefitLevel)}. {d.Benefit}"), new("Riesgos", $"{Texts.Of(d.Risk)}. {d.Risks}"),
            new("Compatibilidad", d.Compatibility), new("Requisitos", d.Requirements), new("Dependencias", L(d.Dependencies)), new("Conflictos", L(d.Conflicts)), new("Permisos", d.RequiresAdmin ? "Administrador" : "Usuario normal"), new("Reinicio", Texts.Of(d.Restart)), new("Cómo se aplica", d.ApplyMethod), new("Cómo se verifica", d.VerifyMethod), new("Cómo se revierte", d.RevertMethod),
            new("Respaldo técnico", d.Evidence == Evidence.Official ? "Documentado por Microsoft" : "Función oficial, pero el valor exacto procede de la comunidad"), new("Documentación", d.Documentation), new("Identificador", d.Id) };
    }

    /// <summary>Lista virtualizada con texto que se ajusta al ancho.</summary>
    private static ListView Lines(IEnumerable<string> lines, double height) => new()
    {
        MaxHeight = height, SelectionMode = ListViewSelectionMode.None, ItemsSource = lines.ToList(),
        ItemTemplate = (DataTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load("<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><TextBlock Text='{Binding}' TextWrapping='Wrap' Margin='0,6'/></DataTemplate>")
    };

    private async void OnApply(object s, RoutedEventArgs e)
    {
        if (_model is null || S.Applying || S.Engine is null) return;
        S.Applying = true; Count();
        try
        {
            Status.Text = "Comprobando el estado actual…";
            var chosen = _model.Items.Where(i => i.IsSelected).Select(i => i.Value).ToList();
            var plan = await Task.Run(() => S.Engine.Prepare(chosen));
            var lines = plan.Items.OrderBy(i => i.Ready).Select(i => i.Ready ? $"✓ {i.Optimization.Definition.Name}: {i.Optimization.Current} → {i.Optimization.Proposed}" : $"✕ {i.Optimization.Definition.Name}. {i.BlockReason}").ToList();
            var body = new StackPanel { Spacing = 12, Children = { new TextBlock { TextWrapping = TextWrapping.Wrap, Text = $"Se aplicarán {plan.ReadyCount} cambios. {plan.Items.Count - plan.ReadyCount} están bloqueados. Antes de cada cambio se guarda el valor original." }, Lines(lines, 320) } };
            CheckBox? high = plan.NeedsHighRiskConfirmation ? new() { Content = "Entiendo y acepto los cambios de riesgo alto" } : null; if (high is not null) body.Children.Add(high);
            var point = new CheckBox { Content = S.Elevated ? "Crear antes un punto de restauración de Windows" : "Punto de restauración: requiere abrir la aplicación como administrador", IsEnabled = S.Elevated, IsChecked = S.Elevated }; if (plan.ReadyCount > 0) body.Children.Add(point);
            var dlg = new ContentDialog { XamlRoot = XamlRoot, Title = "Resumen definitivo", Content = body, PrimaryButtonText = $"Aplicar {plan.ReadyCount} cambios", CloseButtonText = "Cancelar", IsPrimaryButtonEnabled = plan.ReadyCount > 0, DefaultButton = ContentDialogButton.Close };
            if (await dlg.ShowAsync() != ContentDialogResult.Primary) { Status.Text = "No se aplicó ningún cambio."; return; }
            if (point.IsChecked == true)
            {
                Status.Text = "Creando un punto de restauración…"; var rp = await Task.Run(() => RestorePoints.Create("Ultimate PC Optimizer")); Status.Text = rp.Message;
                if (rp.State is RestorePointState.Unavailable or RestorePointState.Failed && await new ContentDialog { XamlRoot = XamlRoot, Title = "No se creó el punto de restauración", Content = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = rp.Message + " Los valores originales se guardan igualmente y podrás deshacer cada cambio desde el Historial." }, PrimaryButtonText = "Continuar sin él", CloseButtonText = "Cancelar", DefaultButton = ContentDialogButton.Close }.ShowAsync() != ContentDialogResult.Primary) { Status.Text = "No se aplicó ningún cambio."; return; }
            }
            var n = 0;
            var res = await S.Engine.ExecuteAsync(plan, high?.IsChecked == true, new Progress<ItemResult>(i => Status.Text = $"{++n} de {plan.Items.Count}: {i.Name}"));
            var ok = res.Items.Count(i => i.Status == OperationStatus.Applied);
            await new ContentDialog { XamlRoot = XamlRoot, Title = $"{ok} cambios aplicados y verificados", CloseButtonText = "Cerrar", Content = Lines(res.Items.OrderBy(i => i.Status == OperationStatus.Applied).Select(i => $"{Texts.Of(i.Status)}: {i.Name}. {i.Message}"), 380) }.ShowAsync();
            Status.Text = "Puedes deshacerlos en Historial y restauración. Actualizando el análisis…";
            S.Applying = false; await S.ScanAsync(AuditLevel.Quick, refresh: true); Status.Text = "Puedes deshacer los cambios en Historial y restauración.";
        }
        catch (Exception ex) { ErrorLog.Write("aplicar", ex); Status.Text = "No se pudo completar: " + ModuleResult.Describe(ex); }
        finally { S.Applying = false; Count(); }
    }
}

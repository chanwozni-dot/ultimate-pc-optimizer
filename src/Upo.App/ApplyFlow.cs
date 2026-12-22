using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Upo.Core;
using Upo.Data;
using Upo.Optimization;
using Upo.Windows;

namespace Upo.App;

/// <summary>Único camino para aplicar cambios desde cualquier pantalla: comprobar, resumir, pedir permiso, aplicar y verificar.</summary>
public static class ApplyFlow
{
    private static AppState S => App.State;
    /// <summary>Lista virtualizada con texto que se ajusta al ancho.</summary>
    private static ListView Lines(IEnumerable<string> lines, double height) => new()
    {
        MaxHeight = height, SelectionMode = ListViewSelectionMode.None, ItemsSource = lines.ToList(),
        ItemTemplate = (DataTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load("<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><TextBlock Text='{Binding}' TextWrapping='Wrap' Margin='0,6'/></DataTemplate>")
    };

    /// <summary>true si se aplicó algo o se intentó; false si se canceló.</summary>
    public static async Task<bool> RunAsync(XamlRoot root, IReadOnlyList<Core.Optimization> chosen, Action<string> status)
    {
        status("Comprobando el estado actual…");
        var plan = await Task.Run(() => S.Engine!.Prepare(chosen.OrderBy(o => o.Changes.Any(c => c.Handler == "display-hz")))); // La pantalla, al final: así la confirmación aparece enseguida.
        var lines = plan.Items.OrderBy(i => i.Ready).Select(i => i.Ready ? $"✓ {i.Optimization.Definition.Name}: {i.Optimization.Current} → {i.Optimization.Proposed}" : $"✕ {i.Optimization.Definition.Name}. {i.BlockReason}").ToList();
        var body = new StackPanel { Spacing = 12, Children = { new TextBlock { TextWrapping = TextWrapping.Wrap, Text = $"Se aplicarán {plan.ReadyCount} cambios. {plan.Items.Count - plan.ReadyCount} están bloqueados. Antes de cada cambio se guarda el valor original." }, Lines(lines, 320) } };
        CheckBox? high = plan.NeedsHighRiskConfirmation ? new() { Content = "Entiendo y acepto los cambios de riesgo alto" } : null; if (high is not null) body.Children.Add(high);
        var point = new CheckBox { Content = S.Elevated ? "Crear antes un punto de restauración de Windows" : "Punto de restauración: requiere abrir la aplicación como administrador", IsEnabled = S.Elevated, IsChecked = S.Elevated }; if (plan.ReadyCount > 0) body.Children.Add(point);
        var dlg = new ContentDialog { XamlRoot = root, Title = "Resumen definitivo", Content = body, PrimaryButtonText = $"Aplicar {plan.ReadyCount} cambios", CloseButtonText = "Cancelar", IsPrimaryButtonEnabled = plan.ReadyCount > 0, DefaultButton = ContentDialogButton.Close };
        if (await dlg.ShowAsync() != ContentDialogResult.Primary) { status("No se aplicó ningún cambio."); return false; }
        if (point.IsChecked == true)
        {
            status("Creando un punto de restauración…"); var rp = await Task.Run(() => RestorePoints.Create("Ultimate PC Optimizer")); status(rp.Message);
            if (rp.State is RestorePointState.Unavailable or RestorePointState.Failed && await new ContentDialog { XamlRoot = root, Title = "No se creó el punto de restauración", Content = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = rp.Message + " Los valores originales se guardan igualmente y podrás deshacer cada cambio desde el Historial." }, PrimaryButtonText = "Continuar sin él", CloseButtonText = "Cancelar", DefaultButton = ContentDialogButton.Close }.ShowAsync() != ContentDialogResult.Primary) { status("No se aplicó ningún cambio."); return false; }
        }
        var n = 0;
        var res = await S.Engine!.ExecuteAsync(plan, high?.IsChecked == true, new Progress<ItemResult>(i => status($"{++n} de {plan.Items.Count}: {i.Name}")));
        var undone = await ConfirmDisplay(root, res); res = res with { Items = res.Items.Select(i => undone.Contains(i.Id) ? i with { Status = OperationStatus.Reverted, Message = "Se restauró la frecuencia anterior porque no se confirmó o no se pudo guardar." } : i).ToList() };
        var ok = res.Items.Count(i => i.Status == OperationStatus.Applied);
        await new ContentDialog { XamlRoot = root, Title = $"{ok} cambios aplicados y verificados", CloseButtonText = "Cerrar", Content = Lines(res.Items.OrderBy(i => i.Status == OperationStatus.Applied).Select(i => $"{Texts.Of(i.Status)}: {i.Name}. {i.Message}"), 380) }.ShowAsync();
        return true;
    }

    /// <summary>Tras cambiar la frecuencia de una pantalla, vuelve atrás salvo que se confirme: si la imagen se pierde, nadie podría pulsar nada.</summary>
    private static async Task<HashSet<string>> ConfirmDisplay(XamlRoot root, ExecutionResult res)
    {
        if (res.SessionId is null) return []; var changed = S.Db!.Entries(res.SessionId).Where(e => e.Handler == "display-hz" && e.Status == OperationStatus.Applied).ToList(); if (changed.Count == 0) return [];
        var left = 15; var text = new TextBlock { TextWrapping = TextWrapping.Wrap }; void Show() => text.Text = $"Si no respondes en {left} segundos, volverá la frecuencia anterior."; Show();
        var dlg = new ContentDialog { XamlRoot = root, Title = "¿Se ve bien la pantalla?", Content = text, PrimaryButtonText = "Conservar", CloseButtonText = "Volver atrás", DefaultButton = ContentDialogButton.Close };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) }; timer.Tick += (_, _) => { left--; Show(); if (left <= 0) dlg.Hide(); }; timer.Start();
        // Cualquier fallo, incluso no poder mostrar la pregunta, equivale a no confirmar.
        try { if (await dlg.ShowAsync() == ContentDialogResult.Primary) { await Task.Run(() => { foreach (var e in changed) Native.KeepRefresh(e.Address); }); return []; } }
        catch (Exception ex) { ErrorLog.Write("frecuencia", ex); }
        finally { timer.Stop(); }
        var back = await S.Engine!.RevertAsync(changed); var bad = back.Where(b => b.Status != OperationStatus.Reverted).ToList();
        if (bad.Count > 0) await new ContentDialog { XamlRoot = root, Title = "No se pudo restaurar la frecuencia", Content = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = string.Join(" ", bad.Select(b => b.Message)) }, CloseButtonText = "Cerrar" }.ShowAsync();
        return bad.Count > 0 ? [] : changed.Select(e => e.OptimizationId).ToHashSet();
    }
}

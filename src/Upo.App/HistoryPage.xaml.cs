using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Upo.Core;
using Upo.Data;
using Upo.Optimization;

namespace Upo.App;

public sealed class EntryRow
{
    internal readonly JournalEntry Entry;
    internal EntryRow(JournalEntry e)
    {
        Entry = e;
        Name = e.Name;
        Detail = $"{Texts.Of(e.Status)} · {e.At.LocalDateTime:g}{(e.Message is null ? "" : " · " + e.Message)}\n{e.Address}";
    }
    public string Name { get; }
    public string Detail { get; }
}

public sealed partial class HistoryPage : Page
{
    private static AppState S => App.State;
    public HistoryPage() { InitializeComponent(); Loaded += (_, _) => { S.Changed += Buttons; Load(null); }; Unloaded += (_, _) => S.Changed -= Buttons; }
    private void Load(string? keep)
    {
        if (S.Db is null) { Info.Text = S.DbError; Buttons(); return; }
        var l = S.Db.Sessions().Select(s => new ModuleRow(s.Id, s.At.LocalDateTime.ToString("g"), $"{s.Applied} activos, {s.Reverted} revertidos, {s.Failed} fallidos")).ToList();
        Info.Text = l.Count == 0 ? "Aún no has aplicado cambios. Cuando lo hagas, podrás deshacerlos aquí." : "Cada cambio guarda su valor original. Si modificaste algo después, no se sobrescribe.";
        Sessions.ItemsSource = l; Sessions.SelectedItem = l.FirstOrDefault(x => x.Id == keep) ?? l.FirstOrDefault(); Buttons();
    }
    private List<EntryRow> Rows => Entries.ItemsSource as List<EntryRow> ?? [];
    private void OnSession(object s, SelectionChangedEventArgs e) { Entries.ItemsSource = Sessions.SelectedItem is ModuleRow r ? S.Db!.Entries(r.Id).Select(x => new EntryRow(x)).ToList() : null; Buttons(); }
    private void OnEntries(object s, SelectionChangedEventArgs e) => Buttons();
    private void Buttons() { var idle = !S.Applying && !S.Scanning; Some.IsEnabled = idle && Entries.SelectedItems.OfType<EntryRow>().Any(r => ExecutionEngine.CanRevert(r.Entry)); All.IsEnabled = idle && Rows.Any(r => ExecutionEngine.CanRevert(r.Entry)); }
    private async void OnSome(object s, RoutedEventArgs e) => await Revert(Entries.SelectedItems.OfType<EntryRow>().ToList());
    private async void OnAll(object s, RoutedEventArgs e) => await Revert(Rows);
    private async Task Revert(List<EntryRow> rows)
    {
        if (S.Applying || S.Engine is null) return;
        S.Applying = true; Buttons();
        try
        {
            var r = await S.Engine!.RevertAsync(rows.Where(x => ExecutionEngine.CanRevert(x.Entry)).Select(x => x.Entry));
            Notice.Text = $"{r.Count(x => x.Status == OperationStatus.Reverted)} de {r.Count} cambios restaurados y verificados. {string.Join(" ", r.Where(x => x.Status != OperationStatus.Reverted).Select(x => x.Message).Distinct())} Vuelve a analizar para actualizar las recomendaciones.";
        }
        catch (Exception ex) { ErrorLog.Write("revertir", ex); Notice.Text = "No se pudo completar: " + ModuleResult.Describe(ex); }
        finally { S.Applying = false; Load((Sessions.SelectedItem as ModuleRow)?.Id); }
    }
}

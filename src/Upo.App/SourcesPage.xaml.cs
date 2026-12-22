using Microsoft.UI.Xaml.Controls;
using Upo.Core;
using Upo.Data;

namespace Upo.App;

/// <summary>Muestra de dónde sale cada dato. Las listas virtualizan y cada consulta trae como máximo 500 filas.</summary>
public sealed partial class SourcesPage : Page
{
    private const int Limit = 500;
    private static AppState S => App.State;
    private IReadOnlyList<SourceInfo>? _shown;
    private int _request;
    private sealed record Choice(string Text, SourceState? Value) { public override string ToString() => Text; }
    public SourcesPage()
    {
        InitializeComponent();
        StateBox.ItemsSource = new List<Choice> { new("Todos los estados", null) }.Concat(Enum.GetValues<SourceState>().Where(s => s != SourceState.Discovered).Select(s => new Choice(Texts.Of(s), s))).ToList(); StateBox.SelectedIndex = 0;
        Loaded += (_, _) => { S.Changed += Render; Fill(); }; Unloaded += (_, _) => S.Changed -= Render;
    }
    private void Render() { if (_shown != S.Sources) Fill(); }
    private void Fill()
    {
        _shown = S.Sources; FindData.IsEnabled = _shown is not null;
        if (_shown is null) { Info.Text = S.Background is null ? "Haz una auditoría profunda desde el Panel para descubrir las fuentes de este equipo." : "La auditoría profunda está en curso. Las fuentes aparecerán al terminar."; SourceList.ItemsSource = null; return; }
        var st = (StateBox.SelectedItem as Choice)?.Value; var t = Find.Text.Trim();
        var l = _shown.Where(s => (st is null || s.State == st) && (t.Length == 0 || s.Name.Contains(t, StringComparison.CurrentCultureIgnoreCase) || s.Area.Contains(t, StringComparison.CurrentCultureIgnoreCase))).OrderByDescending(s => s.Unique).ToList();
        Info.Text = $"{l.Count:N0} de {_shown.Count:N0} fuentes. Los datos personales reconocidos se omiten.";
        SourceList.ItemsSource = l.Select(s => new ModuleRow(s.Id, s.Name, $"{Texts.Of(s.State)}{(s.WasRead ? $", {s.Unique:N0} datos únicos" : "")} · {s.Area}")).ToList();
    }
    private void OnFind(AutoSuggestBox s, AutoSuggestBoxTextChangedEventArgs e) => Fill();
    private void OnState(object s, SelectionChangedEventArgs e) { if (IsLoaded) Fill(); }
    private async void OnSource(object s, SelectionChangedEventArgs e)
    {
        if (SourceList.SelectedItem is not ModuleRow r || _shown?.FirstOrDefault(x => x.Id == r.Id) is not { } i) return;
        await Load($"{Texts.Of(i.Kind)} · {Texts.Of(i.State)}{(i.Note is null ? "" : ". " + i.Note)}\nPropiedades: {i.PropertiesRead:N0} con valor de {i.Properties:N0}. Instancias: {i.Instances:N0}. Datos: {i.Collected:N0} leídos, {i.Unique:N0} únicos, {i.Duplicated:N0} repetidos, {i.Missing:N0} vacíos, {i.Redacted:N0} omitidos por privacidad. Cobertura: {i.Coverage:0} %. Tiempo: {i.Duration.TotalSeconds:0.0} s.", q => q.OfSource(i.Id, Limit));
    }
    private async void OnFindData(AutoSuggestBox s, AutoSuggestBoxQuerySubmittedEventArgs e) { if (e.QueryText.Trim() is { Length: > 1 } t) await Load($"Resultados para «{t}»", q => q.Search(t, Limit)); }
    private async Task Load(string title, Func<IObservationQuery, IReadOnlyList<Observation>> query)
    {
        if (S.Store is not { } store) return; var n = ++_request; DataInfo.Text = title;
        try
        {
            var l = await Task.Run(() => query(store)); if (n != _request) return;
            DataInfo.Text = title + (l.Count == Limit ? $"\nSe muestran los primeros {Limit}." : l.Count == 0 ? "\nSin datos guardados." : "");
            DataList.ItemsSource = l.Select(o => new Row($"{o.Instance}{(o.Instance.Length > 0 ? " · " : "")}{o.Source}", $"{o.Property}: {o.Value}")).ToList();
        }
        catch (Exception ex) { ErrorLog.Write("consultar datos", ex); DataInfo.Text = "No se pudieron leer los datos: " + ex.Message; }
    }
}

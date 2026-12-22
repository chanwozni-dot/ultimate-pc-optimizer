using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Upo.Core;
using Upo.Data;
using Upo.Diagnostics.Discovery;
using Upo.Online;
using Upo.Optimization;

namespace Upo.App;

/// <summary>La clave se guarda en el Administrador de credenciales de Windows, cifrada para este usuario.</summary>
internal static class Secrets
{
    private const string Resource = "UltimatePcOptimizer", User = "anthropic";
    public static string? Key { get { try { var c = new global::Windows.Security.Credentials.PasswordVault().Retrieve(Resource, User); c.RetrievePassword(); return c.Password; } catch (Exception e) when (e.HResult == unchecked((int)0x80070490)) { return null; } } }
    public static void Save(string key) => new global::Windows.Security.Credentials.PasswordVault().Add(new(Resource, User, key));
    public static void Forget() { var v = new global::Windows.Security.Credentials.PasswordVault(); if (Key is not null) v.Remove(v.Retrieve(Resource, User)); }
}

public sealed partial class AssistantPage : Page
{
    private static AppState S => App.State;
    private AuditSummary? _shown;
    private bool _busy;
    private CancellationTokenSource? _cts;
    public AssistantPage()
    {
        InitializeComponent(); ModelBox.ItemsSource = ClaudeAdvisor.Models.Select(m => m.Name).ToList();
        ModelBox.SelectedIndex = Math.Max(0, Array.FindIndex(ClaudeAdvisor.Models, m => m.Id == S.Db?.GetPreference("modelo")));
        Loaded += (_, _) => { S.Changed += Render; Render(); }; Unloaded += (_, _) => { S.Changed -= Render; _cts?.Cancel(); };
    }
    private static bool HasKey { get { try { return Secrets.Key is not null; } catch (Exception e) { ErrorLog.Write("credenciales", e); return false; } } }
    private void Render()
    {
        var key = HasKey; KeyBox.Visibility = SaveKey.Visibility = key ? Visibility.Collapsed : Visibility.Visible; ForgetKey.Visibility = key ? Visibility.Visible : Visibility.Collapsed;
        ReviewButton.IsEnabled = key && S.Summary is not null && !_busy && !S.Scanning;
        if (S.Summary is null) { Info.Text = "Analiza el equipo desde el Panel para obtener un resumen."; return; }
        Info.Text = "El resumen se calcula en tu equipo y funciona sin internet."; if (_shown == S.Summary) return; _shown = S.Summary;
        ListTitle.Text = "Por dónde empezar"; SummaryText.Visibility = Visibility.Collapsed; var l = Diagnosis.Local(S.Summary);
        Priorities.ItemsSource = l.Count == 0 ? [new Row("No se encontraron problemas ni mejoras pendientes", "")] : l.Select((p, i) => new Row($"{i + 1}. {p.Title}", $"{p.Why} {p.Action}")).ToList();
    }
    private void OnSaveKey(object s, RoutedEventArgs e)
    {
        var k = KeyBox.Password.Trim(); if (k.Length < 20) { Notice.Text = "Esa clave no parece completa."; return; }
        try { Secrets.Save(k); KeyBox.Password = ""; Notice.Text = "Clave guardada en el Administrador de credenciales de Windows."; } catch (Exception ex) { ErrorLog.Write("credenciales", ex); Notice.Text = "Windows no permitió guardar la clave."; }
        Render();
    }
    private void OnForgetKey(object s, RoutedEventArgs e) { try { Secrets.Forget(); Notice.Text = "Clave eliminada de este equipo."; } catch (Exception ex) { ErrorLog.Write("credenciales", ex); Notice.Text = "Windows no permitió eliminar la clave."; } Render(); }
    private async void OnReview(object s, RoutedEventArgs e)
    {
        if (_busy || S.Applying || S.Summary is not { } sum) return;
        _busy = true; Render();
        try
        {
            var model = ClaudeAdvisor.Models[ModelBox.SelectedIndex]; S.Db?.SetPreference("modelo", model.Id); var data = Diagnosis.ToJson(sum, Privacy.Scrub); var q = Privacy.Scrub(Question.Text);
            var dlg = new ContentDialog { XamlRoot = XamlRoot, Title = "Esto es lo que se enviará a Anthropic", PrimaryButtonText = "Enviar", CloseButtonText = "No enviar", DefaultButton = ContentDialogButton.Close, Content = new StackPanel { Spacing = 8, Children = { new TextBlock { TextWrapping = TextWrapping.Wrap, Text = $"Modelo: {model.Name}. Pregunta: {(q.Length == 0 ? "interpretar y priorizar el diagnóstico" : q)}" }, new TextBox { Text = data, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 340, FontFamily = new("Consolas"), FontSize = 12 } } } };
            if (await dlg.ShowAsync() != ContentDialogResult.Primary) { Notice.Text = "No se envió nada."; return; }
            Ring.IsActive = true; Notice.Text = "Consultando…"; using var cts = _cts = new(); using var http = Http.Create(TimeSpan.FromMinutes(5));
            var a = await new ClaudeAdvisor(http).AskAsync(Secrets.Key!, model.Id, data, q, Diagnosis.Ids(sum), cts.Token);
            ListTitle.Text = "Respuesta de Claude"; SummaryText.Text = a.Summary; SummaryText.Visibility = Visibility.Visible;
            Priorities.ItemsSource = a.Priorities.Select((p, i) => new Row($"{i + 1}. {Diagnosis.TitleOf(sum, p.Id)}", p.Reason + (p.Caution is null ? "" : " Precaución: " + p.Caution))).Concat(a.Contradictions.Select(c => new Row("Configuración contradictoria", c))).ToList();
            Notice.Text = "Puede equivocarse. Compruébalo antes de decidir." + (a.Rejected > 0 ? $" Se descartaron {a.Rejected} sugerencias ajenas al catálogo." : "");
        }
        catch (OperationCanceledException) { Notice.Text = "La consulta se canceló o tardó demasiado."; }
        catch (Exception ex) { ErrorLog.Write("asistente", ex); Notice.Text = "No se pudo completar: " + ex.Message; }
        finally { _busy = false; _cts = null; Ring.IsActive = false; Render(); }
    }
}

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Upo.Data;
using Upo.Windows;

namespace Upo.App;

public sealed partial class FrameBoostPage : Page
{
    private static AppState S => App.State;
    private IReadOnlyList<FrameTarget> _targets = [];
    private bool _loaded, _rendering;

    public FrameBoostPage()
    {
        InitializeComponent();
        Loaded += (_, _) => { _loaded = true; S.Changed += Render; Render(); _ = LoadTargetsAsync(); };
        Unloaded += (_, _) => { _loaded = false; S.Changed -= Render; };
    }

    private FrameTarget? Selected => TargetsBox.SelectedIndex >= 0 && TargetsBox.SelectedIndex < _targets.Count ? _targets[TargetsBox.SelectedIndex] : null;

    private async Task LoadTargetsAsync()
    {
        IReadOnlyList<FrameTarget> list;
        try { list = await Task.Run(() => FrameTargets.List()); } catch (Exception ex) { ErrorLog.Write("duplicar fps", ex); list = []; }
        if (!_loaded) return;
        var previous = Selected?.Hwnd;
        _targets = list.OrderByDescending(t => t.IsFortnite).ThenByDescending(t => t.Width * t.Height).ToList();
        TargetsBox.ItemsSource = _targets.Select(t => t.Display).ToList();
        var index = previous is { } h ? _targets.ToList().FindIndex(t => t.Hwnd == h) : -1;
        if (index < 0 && _targets.Count > 0) index = 0;
        TargetsBox.SelectedIndex = index;
        Render();
    }

    /// <summary>En Fortnite, FullscreenMode = 1 es «Ventana sin bordes»; 0 es pantalla completa exclusiva y no admite superposición.</summary>
    private static bool FortniteNeedsBorderless(FrameTarget t)
    {
        if (!t.IsFortnite) return false;
        try
        {
            var path = FortnitePotato.DefaultConfigPath;
            if (!File.Exists(path)) return false;
            foreach (var line in File.ReadLines(path))
                if (line.StartsWith("FullscreenMode=", StringComparison.OrdinalIgnoreCase))
                    return line.Trim()["FullscreenMode=".Length..] != "1";
        }
        catch (Exception) { }
        return false;
    }

    private void Render()
    {
        if (_rendering) return;
        _rendering = true;
        try
        {
            var boost = S.Boost; var st = boost.Status; var running = boost.Running; var sel = Selected;
            var muted = (Brush)Application.Current.Resources["Muted"];
            var bad = (Brush)Application.Current.Resources["Bad"];

            Toggle.Content = running ? "DETENER" : "DUPLICAR FPS";
            Toggle.IsEnabled = running || sel is not null;
            TargetsBox.IsEnabled = Refresh.IsEnabled = !running;
            Info.Text = running
                ? "Activo. Vuelve al juego: la superposición sigue a la ventana del juego y se oculta sola cuando cambias de ventana."
                : "Un botón: si tu juego da 30 FPS, verás 60. Calcula fotogramas intermedios entre los reales y los muestra en una ventana superpuesta sobre el juego.";

            if (running)
            {
                TargetNote.Text = $"Capturando: {boost.WindowName}.";
                FullscreenNote.Visibility = Visibility.Collapsed;
            }
            else if (sel is not null)
            {
                TargetNote.Text = $"{sel.Width} × {sel.Height}. Con el juego en «Ventana sin bordes» o en ventana, la superposición se coloca justo encima.";
                FullscreenNote.Visibility = FortniteNeedsBorderless(sel) ? Visibility.Visible : Visibility.Collapsed;
                FullscreenNote.Text = "Fortnite está en pantalla completa exclusiva en su configuración. Cámbialo a «Ventana sin bordes» en Ajustes → Configuración de vídeo (o aplica el Modo Potato extremo, que ya lo deja así): en exclusiva la superposición no se puede ver.";
            }
            else
            {
                TargetNote.Text = "No hay ventanas abiertas que se puedan elegir. Abre el juego y pulsa «Actualizar lista».";
                FullscreenNote.Visibility = Visibility.Collapsed;
            }

            Message.Foreground = muted;
            if (running)
            {
                if (st?.State == FrameGenStatus.Running)
                {
                    Speed.Text = $"{st.SrcFps:0} FPS reales → {st.OutFps:0} FPS en pantalla";
                    Detail.Text = $"{st.Width} × {st.Height} · {st.Interpolated} fotogramas interpuestos desde que empezó.";
                    Message.Text = st.Message ?? (st.OutFps >= 1 ? "Funcionando." : "Esperando fotogramas del juego…");
                }
                else
                {
                    Speed.Text = "Iniciando…";
                    Detail.Text = "";
                    Message.Text = "Preparando la captura de la ventana.";
                }
            }
            else if (st?.State == FrameGenStatus.Error)
            {
                Speed.Text = "No se pudo duplicar";
                Detail.Text = "";
                Message.Text = st.Message ?? "Error desconocido.";
                Message.Foreground = bad;
            }
            else if (st is { State: FrameGenStatus.Stopped, Frames: > 0 })
            {
                Speed.Text = "Detenido";
                Detail.Text = $"Última sesión: {st.SrcFps:0} FPS reales, {st.OutFps:0} FPS en pantalla y {st.Interpolated} fotogramas interpuestos.";
                Message.Text = st.Message ?? "";
            }
            else
            {
                Speed.Text = "Listo";
                Detail.Text = "";
                Message.Text = "";
            }
        }
        finally { _rendering = false; }
    }

    private void OnTargetChanged(object s, SelectionChangedEventArgs e) => Render();

    private async void OnRefresh(object s, RoutedEventArgs e)
    {
        if (S.Boost.Running) return;
        await LoadTargetsAsync();
    }

    private async void OnToggle(object s, RoutedEventArgs e)
    {
        if (S.Boost.Running) { S.StopFrameBoost(); Render(); return; }
        var sel = Selected;
        if (sel is null) return;
        // Si la ventana elegida se cerró mientras tanto, se refresca la lista en vez de lanzar el proceso contra una ventana muerta.
        if (!FrameTargets.Exists(sel.Hwnd)) { await LoadTargetsAsync(); sel = Selected; if (sel is null) return; }
        S.StartFrameBoost(sel.Hwnd, sel.Display);
        Render();
    }
}

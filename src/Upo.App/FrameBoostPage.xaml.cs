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
    private bool _loaded, _rendering, _loading;
    private DispatcherTimer? _refresh;

    public FrameBoostPage()
    {
        InitializeComponent();
        MultiplierBox.SelectedIndex = 0;
        Loaded += (_, _) =>
        {
            _loaded = true; S.Changed += Render; Render(); _ = LoadTargetsAsync();
            _refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _refresh.Tick += (_, _) => { if (_loaded && !S.Boost.Running && !_loading) _ = LoadTargetsAsync(); };
            _refresh.Start();
        };
        Unloaded += (_, _) =>
        {
            _loaded = false; S.Changed -= Render;
            _refresh?.Stop(); _refresh = null;
        };
    }

    private FrameTarget? Selected => TargetsBox.SelectedIndex >= 0 && TargetsBox.SelectedIndex < _targets.Count ? _targets[TargetsBox.SelectedIndex] : null;

    /// <summary>2, 3 o 4 según el desplegable (índice 0, 1 o 2).</summary>
    private int Multiplier => Math.Clamp(MultiplierBox.SelectedIndex + 2, 2, 4);

    private async Task LoadTargetsAsync()
    {
        if (_loading) return;
        _loading = true;
        try
        {
            var previous = Selected?.Hwnd;
            IReadOnlyList<FrameTarget> list;
            try { list = await Task.Run(() => FrameTargets.List()); } catch (Exception ex) { ErrorLog.Write("duplicar fps", ex); list = []; }
            if (!_loaded) return;
            _targets = list;
            var keep = previous is { } h ? _targets.ToList().FindIndex(t => t.Hwnd == h) : -1;
            TargetsBox.ItemsSource = _targets.Select(t => t.Display).ToList();
            TargetsBox.SelectedIndex = keep >= 0 ? keep : (_targets.Count > 0 ? 0 : -1);
            Render();
        }
        finally { _loading = false; }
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
            var mult = running ? Math.Clamp(boost.Multiplier, 2, 4) : Multiplier;
            var muted = (Brush)Application.Current.Resources["Muted"];
            var bad = (Brush)Application.Current.Resources["Bad"];

            Toggle.Content = running ? "DETENER" : $"DUPLICAR FPS ×{mult}";
            Toggle.IsEnabled = running || sel is not null;
            TargetsBox.IsEnabled = Refresh.IsEnabled = !running;
            MultiplierBox.IsEnabled = !running;
            Info.Text = running
                ? $"Activo con ×{mult}. Vuelve al juego: la superposición sigue a su ventana y se oculta sola cuando cambias de ventana."
                : $"Multiplicador universal ×{mult}: si tu juego da 30 FPS verás {30 * mult} FPS (hasta el límite de tu monitor). Un botón y listo.";
            MultiplierNote.Text = mult switch
            {
                2 => "×2: duplica los FPS del juego. 30 → 60, 25 → 50, 20 → 40. Es el modo recomendado y el que mejor se ve.",
                3 => $"×3: triplica los FPS del juego. 20 → 60, 30 → {90}. En un monitor de 60 Hz se limita a lo que cabe en pantalla.",
                _ => $"×4: cuadruplica los FPS del juego. 15 → 60, 20 → {80}. En un monitor de 60 Hz se limita a lo que cabe en pantalla.",
            };

            if (running)
            {
                TargetNote.Text = $"Capturando: {boost.WindowName}.";
                FullscreenNote.Visibility = Visibility.Collapsed;
            }
            else if (sel is not null)
            {
                TargetNote.Text = $"{sel.Width} × {sel.Height}. Funciona con cualquier juego en «Ventana sin bordes» o en ventana; en pantalla completa exclusiva no se puede superponer.";
                FullscreenNote.Visibility = FortniteNeedsBorderless(sel) ? Visibility.Visible : Visibility.Collapsed;
                FullscreenNote.Text = "Fortnite está en pantalla completa exclusiva (FullscreenMode=0). Cámbialo a «Ventana sin bordes» en Ajustes → Configuración de vídeo; en exclusiva Windows no deja superponer la imagen.";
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
                    var used = st.Multiplier >= 2 ? st.Multiplier : mult;
                    Speed.Text = $"{st.SrcFps:0} FPS reales → {st.OutFps:0} FPS en pantalla (×{used})";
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
                var used = st.Multiplier >= 2 ? st.Multiplier : mult;
                Speed.Text = "Detenido";
                Detail.Text = $"Última sesión (×{used}): {st.SrcFps:0} FPS reales → {st.OutFps:0} FPS en pantalla; {st.Interpolated} interpuestos.";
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
    private void OnMultiplierChanged(object s, SelectionChangedEventArgs e) => Render();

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
        S.StartFrameBoost(sel.Hwnd, sel.Pid, sel.Display, Multiplier);
        Render();
    }
}

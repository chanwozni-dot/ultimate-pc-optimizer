using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Upo.Data;
using Upo.Online;

namespace Upo.App;

public sealed partial class SettingsPage : Page
{
    public SettingsPage()
    {
        InitializeComponent();
        Admin.Text = App.State.Elevated ? "La aplicación se ejecuta como administrador." : "La aplicación se ejecuta con permisos normales. Algunas comprobaciones y los cambios que afectan a todos los usuarios necesitan administrador. Usa la misma cuenta de Windows: con otra, los ajustes personales se aplicarían a esa cuenta.";
        Elevate.Visibility = App.State.Elevated ? Visibility.Collapsed : Visibility.Visible;
        Paths.Text = $"Base de datos: {Database.DefaultPath}\nDatos de la auditoría profunda: {ObservationStore.DefaultPath}\nRegistro de errores: {ErrorLog.Path}";
        Version.Text = "Versión " + typeof(App).Assembly.GetName().Version?.ToString(3);
    }
    private Release? _release;
    private static Version Current => typeof(App).Assembly.GetName().Version!;
    private async void OnCheck(object s, RoutedEventArgs e)
    {
        CheckButton.IsEnabled = false; InstallButton.Visibility = Visibility.Collapsed; UpdateText.Text = "Consultando GitHub…";
        try
        {
            using var http = Http.Create(TimeSpan.FromSeconds(20)); _release = await new Updater(http).LatestAsync();
            var newer = _release is not null && Updater.IsNewer(_release, Current); var ok = newer && _release!.InstallerUrl is not null && _release.Sha256 is not null;
            UpdateText.Text = _release is null ? "Todavía no hay versiones publicadas." : !newer ? "Tienes la última versión." : $"Hay una versión nueva: {_release.Version}." + (ok ? $" Descarga de {_release.Size / 1048576.0:0} MB.\n{_release.Notes}" : $" Descárgala desde {_release.Page}.");
            InstallButton.Visibility = ok ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex) { ErrorLog.Write("actualizaciones", ex); UpdateText.Text = "No se pudo consultar: " + ex.Message; }
        finally { CheckButton.IsEnabled = true; }
    }
    private async void OnInstall(object s, RoutedEventArgs e)
    {
        if (_release is null || App.State.Applying) return;
        CheckButton.IsEnabled = InstallButton.IsEnabled = false; UpdateBar.Visibility = Visibility.Visible; UpdateText.Text = "Descargando y comprobando la huella…";
        try
        {
            using var http = Http.Create(TimeSpan.FromMinutes(30)); var path = await new Updater(http).DownloadAsync(_release, new Progress<double>(v => UpdateBar.Value = v));
            if (App.State.Applying) { UpdateText.Text = "Espera a que terminen los cambios en curso y vuelve a pulsar."; return; }
            await Task.Run(() => Updater.Launch(path, _release.Sha256!)); await App.State.StopSavingsAsync("Ahorro terminado para actualizar."); App.State.CancelScan(); await App.State.StopTurboAsync("Modo terminado para actualizar."); Application.Current.Exit();
        }
        catch (Exception ex) { ErrorLog.Write("actualizar", ex); UpdateText.Text = "No se pudo actualizar: " + ex.Message; }
        finally { CheckButton.IsEnabled = InstallButton.IsEnabled = true; UpdateBar.Visibility = Visibility.Collapsed; }
    }
    private void OnElevate(object s, RoutedEventArgs e)
    {
        if (App.State.Applying) { Admin.Text = "Espera a que terminen los cambios en curso."; return; }
        try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" }); App.State.CancelScan(); Application.Current.Exit(); }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { Admin.Text = "Cancelaste la elevación. La aplicación sigue con permisos normales."; }
    }
}

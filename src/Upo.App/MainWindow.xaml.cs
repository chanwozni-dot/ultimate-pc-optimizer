using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Upo.App;

public sealed partial class MainWindow : Window
{
    private bool _elevationNoticeShown;
    public MainWindow()
    {
        InitializeComponent();
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "app.ico"));
        AppWindow.TitleBar.PreferredTheme = Microsoft.UI.Windowing.TitleBarTheme.Dark;
        var area = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(AppWindow.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Primary).WorkArea;
        AppWindow.Resize(new(Math.Min(1280, area.Width), Math.Min(840, area.Height)));
        Nav.SelectedItem = Nav.MenuItems[0];
        if (App.DeclinedElevation) Nav.Loaded += OnNavLoadedForNotice;
    }
    /// <summary>Si se rechazó el aviso de administrador, se explica qué se pierde.</summary>
    private async void OnNavLoadedForNotice(object s, RoutedEventArgs e)
    {
        if (_elevationNoticeShown) return; _elevationNoticeShown = true; Nav.Loaded -= OnNavLoadedForNotice;
        var dialog = new ContentDialog
        {
            XamlRoot = Nav.XamlRoot, Title = "Abriste el programa sin permisos de administrador",
            Content = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = "Necesitas entrar al programa como administrador para poder aplicar todas las funciones. Puedes seguir analizando el equipo, pero los cambios que piden administrador quedarán bloqueados. Cierra el programa y ábrelo de nuevo cuando quieras darlos." },
            CloseButtonText = "Entendido", DefaultButton = ContentDialogButton.Close
        };
        try { await dialog.ShowAsync(); } catch (Exception ex) { Data.ErrorLog.Write("interfaz", ex); }
    }
    public void Go(string tag) => Nav.SelectedItem = Nav.MenuItems.Concat(Nav.FooterMenuItems).OfType<NavigationViewItem>().First(i => (string)i.Tag == tag);
    private void OnNav(NavigationView s, NavigationViewSelectionChangedEventArgs e)
    {
        if (e.SelectedItem is not NavigationViewItem { Tag: string tag }) return;
        Host.Navigate(tag switch { "Audit" => typeof(AuditPage), "Sources" => typeof(SourcesPage), "Optimizations" => typeof(OptimizationsPage), "History" => typeof(HistoryPage), "Settings" => typeof(SettingsPage), "Games" => typeof(GamesPage), "Turbo" => typeof(TurboPage), "Savings" => typeof(SavingsPage), "Potato" => typeof(PotatoPage), "FrameBoost" => typeof(FrameBoostPage), "Hardware" => typeof(HardwarePage), "Simulator" => typeof(SimulatorPage), "Measure" => typeof(MeasurePage), "Assistant" => typeof(AssistantPage), _ => typeof(DashboardPage) });
        Host.BackStack.Clear();
    }
}

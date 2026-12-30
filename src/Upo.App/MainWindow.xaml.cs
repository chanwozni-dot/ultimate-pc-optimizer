using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Upo.App;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "app.ico"));
        AppWindow.TitleBar.PreferredTheme = Microsoft.UI.Windowing.TitleBarTheme.Dark;
        var area = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(AppWindow.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Primary).WorkArea;
        AppWindow.Resize(new(Math.Min(1280, area.Width), Math.Min(840, area.Height)));
        Nav.SelectedItem = Nav.MenuItems[0];
    }
    public void Go(string tag) => Nav.SelectedItem = Nav.MenuItems.Concat(Nav.FooterMenuItems).OfType<NavigationViewItem>().First(i => (string)i.Tag == tag);
    private void OnNav(NavigationView s, NavigationViewSelectionChangedEventArgs e)
    {
        if (e.SelectedItem is not NavigationViewItem { Tag: string tag }) return;
        Host.Navigate(tag switch { "Audit" => typeof(AuditPage), "Sources" => typeof(SourcesPage), "Optimizations" => typeof(OptimizationsPage), "History" => typeof(HistoryPage), "Settings" => typeof(SettingsPage), "Games" => typeof(GamesPage), "Turbo" => typeof(TurboPage), "Savings" => typeof(SavingsPage), "Hardware" => typeof(HardwarePage), "Simulator" => typeof(SimulatorPage), "Measure" => typeof(MeasurePage), "Assistant" => typeof(AssistantPage), _ => typeof(DashboardPage) });
        Host.BackStack.Clear();
    }
}

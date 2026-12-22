using Microsoft.UI.Xaml;
using Upo.Data;

namespace Upo.App;

public partial class App : Application
{
    public static MainWindow Window { get; private set; } = null!;
    public static AppState State { get; private set; } = null!;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => ErrorLog.Write("interfaz", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception x) ErrorLog.Write("proceso", x); };
        TaskScheduler.UnobservedTaskException += (_, e) => ErrorLog.Write("tarea", e.Exception);
    }
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Database? db = null; string? error = null;
        // Un historial ilegible no se recrea en silencio: contiene los valores necesarios para revertir.
        try { db = new Database(Database.DefaultPath); } catch (Exception ex) { ErrorLog.Write("historial", ex); error = $"No se pudo abrir el historial ({Database.DefaultPath}): {ex.Message} Puedes analizar, pero no aplicar cambios."; }
        State = new AppState(db, error);
        Window = new MainWindow();
        Window.Activate();
    }
}

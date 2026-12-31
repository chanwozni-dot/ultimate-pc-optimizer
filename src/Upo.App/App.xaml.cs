using System.ComponentModel;
using System.Diagnostics;
using Microsoft.UI.Xaml;
using Upo.Data;
using Upo.Windows;

namespace Upo.App;

public partial class App : Application
{
    public static MainWindow Window { get; private set; } = null!;
    public static AppState State { get; private set; } = null!;
    /// <summary>true cuando el usuario dijo que no al aviso de administrador al abrir la aplicación.</summary>
    public static bool DeclinedElevation { get; private set; }

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => ErrorLog.Write("interfaz", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception x) ErrorLog.Write("proceso", x); };
        TaskScheduler.UnobservedTaskException += (_, e) => ErrorLog.Write("tarea", e.Exception);
    }
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // Siempre se piden permisos de administrador al abrir. Si se rechazan, la aplicación sigue en modo limitado y lo avisa.
        if (!Native.IsElevated() && RelaunchAsAdmin()) return;
        Database? db = null; string? error = null;
        // Un historial ilegible no se recrea en silencio: contiene los valores necesarios para revertir.
        try { db = new Database(Database.DefaultPath); } catch (Exception ex) { ErrorLog.Write("historial", ex); error = $"No se pudo abrir el historial ({Database.DefaultPath}): {ex.Message} Puedes analizar, pero no aplicar cambios."; }
        State = new AppState(db, error);
        Window = new MainWindow();
        Window.Closed += (_, _) => { if (State.Turbo.Active) State.Turbo.Stop(); State.StopFrameBoost(); };
        Window.Activate();
        // Si la aplicación o el equipo se cerraron con el modo activo, se restaura ahora.
        if (State.Turbo.Pending) _ = State.StopTurboAsync("La última vez el modo quedó activo.");
    }

    /// <summary>Arranca otra instancia como administrador. Devuelve true si el aviso se aceptó y esta instancia debe cerrarse.</summary>
    private static bool RelaunchAsAdmin()
    {
        var exe = Environment.ProcessPath;
        if (exe is null) return false;
        try
        {
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas" });
            Application.Current.Exit();
            return true;
        }
        catch (Win32Exception ex)
        {
            // 1223: el usuario rechazó el aviso de control de cuentas de usuario.
            if (ex.NativeErrorCode == 1223) DeclinedElevation = true;
            return false;
        }
    }
}

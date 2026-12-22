using System.Diagnostics.Eventing.Reader;
using Microsoft.Win32;
using Upo.Core;
using Upo.Windows;

namespace Upo.Diagnostics.Discovery;

/// <summary>Áreas del Registro pertinentes para rendimiento. No se recorre el Registro completo.</summary>
public sealed class RegistryConnector : ISourceConnector
{
    public string Name => "Registro";
    private const string Ccs = @"SYSTEM\CurrentControlSet\", Cv = @"Software\Microsoft\Windows\CurrentVersion\";
    private static readonly (string Hive, string Path, int Depth, string Label)[] Areas =
    [
        ("HKLM", Ccs + @"Control\Power", 4, "Energía"), ("HKLM", Ccs + @"Control\GraphicsDrivers", 1, "Controladores gráficos"), ("HKLM", Ccs + @"Control\Session Manager", 2, "Administrador de sesión y memoria"),
        ("HKLM", Ccs + @"Control\PriorityControl", 0, "Prioridad de procesos"), ("HKLM", Ccs + @"Control\FileSystem", 0, "Sistema de archivos"), ("HKLM", Ccs + @"Control\DeviceGuard", 3, "Seguridad por virtualización"), ("HKLM", Ccs + @"Control\CrashControl", 1, "Volcados de error"),
        ("HKLM", Ccs + @"Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}", 2, "Parámetros del controlador de GPU"), ("HKLM", Ccs + @"Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}", 2, "Parámetros de adaptadores de red"), ("HKLM", Ccs + @"Control\Class\{4d36e96a-e325-11ce-bfc1-08002be10318}", 2, "Controladores de almacenamiento"),
        ("HKLM", Ccs + "Services", 1, "Servicios y controladores registrados"), ("HKLM", Ccs + @"Services\Tcpip\Parameters", 3, "TCP/IP"), ("HKLM", Ccs + @"Services\Tcpip6\Parameters", 1, "TCP/IP v6"), ("HKLM", Ccs + @"Services\LanmanWorkstation\Parameters", 0, "Cliente SMB"), ("HKLM", Ccs + @"Services\LanmanServer\Parameters", 0, "Servidor SMB"),
        ("HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", 3, "Programador multimedia"), ("HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options", 1, "Opciones de ejecución de imágenes"), ("HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon", 0, "Inicio de sesión"),
        ("HKLM", @"SOFTWARE\Microsoft\DirectX", 2, "DirectX"), ("HKLM", @"SOFTWARE\Khronos", 3, "Vulkan y OpenCL"), ("HKLM", @"SOFTWARE\Policies\Microsoft", 6, "Políticas del equipo"), ("HKLM", Cv + "Policies", 3, "Políticas de Windows"), ("HKLM", Cv + "WindowsUpdate", 3, "Windows Update"), ("HKLM", Cv + "DeliveryOptimization", 2, "Optimización de entrega"),
        ("HKLM", Cv + @"Explorer\StartupApproved", 1, "Estado de inicio (equipo)"), ("HKLM", Cv + "Run", 0, "Inicio (equipo)"), ("HKLM", @"SOFTWARE\Microsoft\Windows\Dwm", 1, "Administrador de ventanas"), ("HKLM", Cv + "Uninstall", 1, "Programas instalados"), ("HKLM", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", 1, "Programas de 32 bits"),
        ("HKCU", @"Software\Microsoft\GameBar", 1, "Barra de juego"), ("HKCU", Cv + "GameDVR", 1, "Capturas"), ("HKCU", @"System\GameConfigStore", 3, "Configuración por juego"), ("HKCU", @"Software\Microsoft\DirectX", 2, "Preferencias gráficas"), ("HKCU", Cv + @"Themes\Personalize", 0, "Personalización"),
        ("HKCU", Cv + @"Explorer\Advanced", 1, "Explorador"), ("HKCU", Cv + @"Explorer\VisualEffects", 1, "Efectos visuales"), ("HKCU", Cv + @"Explorer\StartupApproved", 1, "Estado de inicio (usuario)"), ("HKCU", Cv + "Run", 0, "Inicio (usuario)"), ("HKCU", Cv + "BackgroundAccessApplications", 1, "Aplicaciones en segundo plano"),
        ("HKCU", Cv + "StorageSense", 3, "Sensor de almacenamiento"), ("HKCU", Cv + "ContentDeliveryManager", 0, "Sugerencias de contenido"), ("HKCU", Cv + "PushNotifications", 0, "Notificaciones"), ("HKCU", Cv + "Policies", 3, "Políticas del usuario"), ("HKCU", @"Software\Policies\Microsoft", 5, "Políticas de Microsoft (usuario)"), ("HKCU", @"Software\Microsoft\Windows\DWM", 0, "Ventanas (usuario)"),
        ("HKCU", @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers", 0, "Modos de compatibilidad"), ("HKCU", @"Control Panel\Desktop", 1, "Escritorio"), ("HKCU", @"Control Panel\Mouse", 0, "Ratón"), ("HKCU", @"Control Panel\Keyboard", 0, "Teclado"), ("HKCU", @"Control Panel\Accessibility", 2, "Accesibilidad"), ("HKCU", Cv + "Uninstall", 1, "Programas del usuario"),
        ("HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", 0, "Versión de Windows"), ("HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Svchost", 1, "Grupos de servicios"), ("HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Drivers32", 0, "Códecs multimedia"), ("HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Windows", 0, "Bibliotecas cargadas al iniciar"),
        ("HKLM", Ccs + @"Control\Lsa", 1, "Autenticación local"), ("HKLM", Ccs + @"Control\Print\Monitors", 2, "Monitores de impresión"), ("HKLM", Ccs + @"Control\SecurityProviders", 2, "Proveedores de seguridad"), ("HKLM", Ccs + @"Control\Terminal Server", 1, "Escritorio remoto"), ("HKLM", Ccs + @"Control\Processor", 1, "Procesador"), ("HKLM", Ccs + @"Control\NetworkProvider", 2, "Proveedores de red"), ("HKLM", Ccs + "Control", 0, "Control del sistema"),
        ("HKLM", Cv + "RunOnce", 0, "Inicio único (equipo)"), ("HKLM", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", 0, "Inicio de 32 bits"), ("HKCU", Cv + "RunOnce", 0, "Inicio único (usuario)"), ("HKLM", Cv + @"Explorer\ShellIconOverlayIdentifiers", 1, "Iconos superpuestos del Explorador"), ("HKLM", Cv + @"Explorer\Browser Helper Objects", 1, "Complementos del Explorador"), ("HKLM", Cv + @"Authentication\Credential Providers", 1, "Proveedores de inicio de sesión"), ("HKLM", Cv + "App Paths", 1, "Rutas de programas"),
        ("HKLM", @"SOFTWARE\Classes\*\shellex\ContextMenuHandlers", 1, "Menú contextual de archivos"), ("HKLM", @"SOFTWARE\Classes\Directory\shellex\ContextMenuHandlers", 1, "Menú contextual de carpetas"), ("HKLM", @"SOFTWARE\Classes\Directory\Background\shellex\ContextMenuHandlers", 1, "Menú contextual del escritorio"),
        ("HKLM", @"SOFTWARE\Microsoft\NET Framework Setup\NDP", 3, ".NET Framework"), ("HKLM", @"SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes", 1, "Bibliotecas de Visual C++"), ("HKLM", @"SOFTWARE\WOW6432Node\Microsoft\VisualStudio\14.0\VC\Runtimes", 1, "Bibliotecas de Visual C++ (32 bits)"),
    ];
    // Voluminosas: miles de claves. Solo en el nivel especializado.
    private static readonly (string Hive, string Path, int Depth, string Label)[] Large =
    [
        ("HKLM", Cv + @"Component Based Servicing\Packages", 1, "Componentes y actualizaciones de Windows"), ("HKLM", Ccs + @"Control\Class", 2, "Parámetros de todos los controladores"), ("HKLM", Ccs + @"Control\WMI\Autologger", 2, "Trazas que arrancan con Windows"), ("HKLM", Ccs + @"Control\Video", 2, "Adaptadores de vídeo"),
        ("HKLM", @"SYSTEM\DriverDatabase\DriverPackages", 1, "Almacén de controladores"), ("HKLM", @"SOFTWARE\Microsoft\PolicyManager\current", 4, "Directivas aplicadas"), ("HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts", 0, "Fuentes tipográficas"),
    ];

    public IEnumerable<SourceInfo> Discover(AuditLevel level, CancellationToken ct) => Areas.Select(a => new SourceInfo(SourceKind.Registry, a.Label, $@"{a.Hive}\{a.Path}"))
        .Concat(Large.Select(a => new SourceInfo(SourceKind.Registry, a.Label, $@"{a.Hive}\{a.Path}") { State = level < AuditLevel.Specialized ? SourceState.Deferred : SourceState.Discovered, Note = level < AuditLevel.Specialized ? "Miles de claves: se lee en el análisis especializado." : null }));

    public void Read(SourceInfo s, IObservationWriter w, AuditLevel level, CancellationToken ct)
    {
        var a = Areas.Concat(Large).First(x => $@"{x.Hive}\{x.Path}" == s.Area);
        using var root = RegistryKey.OpenBaseKey(a.Hive == "HKLM" ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, RegistryView.Registry64);
        using var k = root.OpenSubKey(a.Path);
        if (k is null) { s.State = SourceState.Empty; s.Note = "La clave no existe: Windows usa los valores predeterminados."; return; }
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var denied = 0;
        Walk(k, "", a.Depth);
        s.Properties = names.Count;
        if (denied > 0) { s.Failed += denied; s.Note = $"{denied} subclaves requieren permisos de administrador."; }

        void Walk(RegistryKey key, string rel, int depth)
        {
            ct.ThrowIfCancellationRequested();
            if (w.IsFull(s)) { s.State = SourceState.Truncated; return; }
            s.Instances++;
            foreach (var n in key.GetValueNames()) { var shown = n.Length == 0 ? "(predeterminado)" : n; names.Add(shown); w.Add(s, $@"{s.Area}\{rel}", shown, key.GetValue(n, null, RegistryValueOptions.DoNotExpandEnvironmentNames)); }
            if (depth == 0) return;
            foreach (var n in key.GetSubKeyNames())
            {
                try { using var c = key.OpenSubKey(n); if (c is not null) Walk(c, rel.Length == 0 ? n : $@"{rel}\{n}", depth - 1); }
                catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException) { denied++; }
            }
        }
    }
}

public sealed class PowerSettingsConnector : ISourceConnector
{
    public string Name => "Energía";
    public IEnumerable<SourceInfo> Discover(AuditLevel level, CancellationToken ct) { yield return new(SourceKind.PowerSettings, "Parámetros del plan activo", "PowrProf") { Properties = 2 }; }
    public void Read(SourceInfo s, IObservationWriter w, AuditLevel level, CancellationToken ct)
    {
        foreach (var x in Native.PowerSettings()) { ct.ThrowIfCancellationRequested(); s.Instances++; var id = $"{x.Group} > {x.Name}"; w.Add(s, id, "Con corriente", x.Ac); w.Add(s, id, "Con batería", x.Dc); }
    }
}

public sealed class EventChannelConnector : ISourceConnector
{
    public string Name => "Eventos y ETW";
    public IEnumerable<SourceInfo> Discover(AuditLevel level, CancellationToken ct)
    {
        yield return new(SourceKind.EventChannels, "Canales de eventos", "EventLog") { Properties = 5 };
        yield return new(SourceKind.EtwProviders, "Proveedores ETW registrados", "ETW") { Properties = 1 };
    }
    public void Read(SourceInfo s, IObservationWriter w, AuditLevel level, CancellationToken ct)
    {
        using var session = new EventLogSession();
        if (s.Kind == SourceKind.EtwProviders) { foreach (var p in session.GetProviderNames()) { s.Instances++; w.Add(s, p, "Proveedor", "Registrado"); } return; }
        foreach (var n in session.GetLogNames())
        {
            ct.ThrowIfCancellationRequested(); s.Instances++;
            try
            {
                using var c = new EventLogConfiguration(n, session);
                w.Add(s, n, "Habilitado", c.IsEnabled); w.Add(s, n, "Tipo", c.LogType); w.Add(s, n, "Modo", c.LogMode); w.Add(s, n, "Tamaño máximo", c.MaximumSizeInBytes);
                if (c.IsEnabled && c.LogType is EventLogType.Administrative or EventLogType.Operational) w.Add(s, n, "Registros", session.GetLogInformation(n, PathType.LogName).RecordCount);
            }
            catch (Exception e) when (e is EventLogException or UnauthorizedAccessException) { s.Failed++; }
        }
        if (s.Failed > 0) s.Note = $"{s.Failed} canales no permiten la lectura con los permisos actuales.";
    }
}

public sealed class TaskConnector : ISourceConnector
{
    public string Name => "Tareas programadas";
    public IEnumerable<SourceInfo> Discover(AuditLevel level, CancellationToken ct) { yield return new(SourceKind.ScheduledTasks, "Tareas programadas", "TaskScheduler") { Properties = 8 }; }
    public void Read(SourceInfo s, IObservationWriter w, AuditLevel level, CancellationToken ct)
    {
        foreach (var t in Tasks.All(ct))
        {
            s.Instances++;
            w.Add(s, t.Path, "Activada", t.Enabled); w.Add(s, t.Path, "Desencadenadores", string.Join(", ", t.Triggers)); w.Add(s, t.Path, "Programa", t.Executable); w.Add(s, t.Path, "El programa existe", t.Executable is null ? null : t.ExecutableExists);
            w.Add(s, t.Path, "Editor", t.Company); w.Add(s, t.Path, "Último resultado", $"0x{t.LastResult:X8}"); w.Add(s, t.Path, "Privilegios máximos", t.Highest);
        }
    }
}

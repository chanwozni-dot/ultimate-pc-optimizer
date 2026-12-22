namespace Upo.Core;

/// <summary>Valor de configuración leído. null = no existe y Windows usa su valor predeterminado.</summary>
public sealed record ConfigValue(string Id, object? Value);
public sealed record IfeoDebugger(string Image, string Command);
public sealed record CompatLayer(string Executable, string Layers);
public sealed record VolumeInfo(string Letter, long Total, long Free);
public sealed record MemoryStick(string Slot, long Bytes, long Configured, long Declared);
public sealed record PageFile(string Path, long Megabytes);

/// <summary>Comprobación declarativa: añadir una línea a la tabla añade una lectura y una regla.</summary>
public sealed record ConfigCheck(string Id, string Address, Category Category, Func<object, bool> Bad, FindingState State, string Title, string Detail, string Action, string? Doc)
{
    /// <summary>Valor predeterminado de Windows al que se puede volver. null = solo se informa (p. ej. ajustes de seguridad).</summary>
    public SettingValue? Default { get; init; }
    /// <summary>Otro valor que debe coincidir para que este tenga efecto.</summary>
    public (string Address, int Value)? Needs { get; init; }
}

public static class ConfigChecks
{
    private const string Ccs = @"HKLM\SYSTEM\CurrentControlSet\", Mm = Ccs + @"Control\Session Manager\Memory Management|", Learn = "https://learn.microsoft.com/";
    private static bool Is(object v, params int[] n) => v is int i && n.Contains(i);
    public static readonly IReadOnlyList<ConfigCheck> All =
    [
        new("cfg.clear-pagefile", Mm + "ClearPageFileAtShutdown", Category.Memoria, v => Is(v, 1), FindingState.Improvable, "Windows borra el archivo de paginación en cada apagado", "Alarga el apagado, sobre todo en discos mecánicos. Puede ser una exigencia de seguridad de una empresa.", "Si nadie lo exige, revisa la directiva «Apagado: borrar el archivo de paginación de la memoria virtual».", Learn + "windows/security/threat-protection/security-policy-settings/shutdown-clear-virtual-memory-pagefile"),
        new("cfg.large-cache", Mm + "LargeSystemCache", Category.Memoria, v => Is(v, 1), FindingState.Improvable, "La caché del sistema está ajustada como en un servidor", "Es un ajuste heredado de «optimizadores» que no corresponde a un equipo de uso personal.", "El valor predeterminado de LargeSystemCache es 0.", null) { Default = SettingValue.DWord(0) },
        new("cfg.paging-executive", Mm + "DisablePagingExecutive", Category.Memoria, v => Is(v, 1), FindingState.Improvable, "Se impide paginar el núcleo de Windows", "Reserva RAM de forma permanente sin mejora demostrada.", "El valor predeterminado de DisablePagingExecutive es 0.", null) { Default = SettingValue.DWord(0) },
        new("cfg.prefetch", Ccs + @"Control\Session Manager\Memory Management\PrefetchParameters|EnablePrefetcher", Category.Almacenamiento, v => Is(v, 0), FindingState.Improvable, "La precarga de programas está desactivada", "Las aplicaciones y el arranque pueden tardar más, sobre todo en discos mecánicos.", "El valor predeterminado de EnablePrefetcher es 3.", null) { Default = SettingValue.DWord(3) },
        new("cfg.mitigations", Mm + "FeatureSettingsOverride", Category.Seguridad, v => Is(v, 3), FindingState.Problem, "Se desactivaron protecciones del procesador", "El valor 3 anula las mitigaciones de Spectre y Meltdown.", "Restablécelo salvo que un administrador lo haya decidido.", "https://support.microsoft.com/help/4073119") { Needs = (Mm + "FeatureSettingsOverrideMask", 3) },
        new("cfg.priority", Ccs + @"Control\PriorityControl|Win32PrioritySeparation", Category.Cpu, v => Is(v, 24), FindingState.Improvable, "El procesador prioriza servicios en segundo plano", "Resta respuesta a la aplicación que estás usando.", "En Opciones de rendimiento > Opciones avanzadas, elige «Programas».", null) { Default = SettingValue.DWord(2) },
        new("cfg.responsiveness", @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile|SystemResponsiveness", Category.Cpu, v => v is int i && i is >= 0 and < 10, FindingState.Improvable, "Hay un «truco» multimedia que no tiene el efecto prometido", "Windows trata los valores de SystemResponsiveness menores que 10 como 20, el predeterminado.", "Puedes devolverlo a 20. No esperes cambios de rendimiento.", Learn + "windows/win32/procthread/multimedia-class-scheduler-service") { Default = SettingValue.DWord(20) },
        new("cfg.net-throttling", @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile|NetworkThrottlingIndex", Category.Red, v => Is(v, -1), FindingState.Improvable, "Se desactivó la limitación de red multimedia", "Es un «truco» muy extendido sin mejora demostrada. El límite existe para proteger la reproducción de audio y vídeo.", "El valor predeterminado de NetworkThrottlingIndex es 10.", null) { Default = SettingValue.DWord(10) },
        new("cfg.ipv6", Ccs + @"Services\Tcpip6\Parameters|DisabledComponents", Category.Red, v => Is(v, 255, -1), FindingState.Improvable, "IPv6 está desactivado por completo", "Microsoft no lo recomienda y no garantiza el funcionamiento de algunos componentes.", "Si nadie lo configuró a propósito, restablece DisabledComponents a 0.", Learn + "troubleshoot/windows-server/networking/configure-ipv6-in-windows"),
        new("cfg.no-updates", @"HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU|NoAutoUpdate", Category.Seguridad, v => Is(v, 1), FindingState.Problem, "Las actualizaciones automáticas están desactivadas por directiva", "El equipo deja de recibir correcciones de seguridad por sí solo.", "Restablece la directiva si no la administra tu empresa.", Learn + "windows/deployment/update/waas-wu-settings"),
        new("cfg.defender", @"HKLM\SOFTWARE\Policies\Microsoft\Windows Defender|DisableAntiSpyware", Category.Seguridad, v => Is(v, 1), FindingState.Problem, "Una directiva intenta desactivar Microsoft Defender", "Es habitual en malware y en programas de «optimización».", "Quita la directiva si no la puso un administrador y analiza el equipo.", Learn + "windows-hardware/customize/desktop/unattend/security-malware-windows-defender-disableantispyware"),
        new("cfg.smartscreen", @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer|SmartScreenEnabled", Category.Seguridad, v => v is string s && s.Equals("Off", StringComparison.OrdinalIgnoreCase), FindingState.Problem, "SmartScreen está desactivado", "Windows no avisa al abrir programas descargados desconocidos.", "Actívalo en Seguridad de Windows > Control de aplicaciones y navegador.", Learn + "windows/security/operating-system-security/virus-and-threat-protection/microsoft-defender-smartscreen/"),
        new("cfg.power-throttling", Ccs + @"Control\Power\PowerThrottling|PowerThrottlingOff", Category.Procesos, v => Is(v, 1), FindingState.Improvable, "Se desactivó el ahorro en procesos de segundo plano", "Los programas en segundo plano pueden gastar más CPU y batería.", "Borra PowerThrottlingOff salvo que lo necesites.", Learn + "windows/win32/procthread/quality-of-service") { Default = SettingValue.Missing },
        new("cfg.tdr", Ccs + @"Control\GraphicsDrivers|TdrLevel", Category.Gpu, v => Is(v, 0), FindingState.Problem, "La recuperación del controlador gráfico está desactivada", "Si la GPU se bloquea, el equipo entero queda congelado en vez de recuperarse.", "Microsoft reserva TdrLevel para pruebas. El valor predeterminado es 3.", Learn + "windows-hardware/drivers/display/tdr-registry-keys") { Default = SettingValue.Missing },
        new("cfg.dumps", Ccs + @"Control\CrashControl|CrashDumpEnabled", Category.Windows, v => Is(v, 0), FindingState.Improvable, "Windows no guarda información de los pantallazos azules", "Si el sistema falla no quedará rastro para averiguar la causa.", "Actívalo en Propiedades del sistema > Inicio y recuperación.", Learn + "troubleshoot/windows-server/performance/memory-dump-file-options"),
        new("cfg.auto-end", @"HKCU\Control Panel\Desktop|AutoEndTasks", Category.Windows, v => v is "1", FindingState.Improvable, "Windows cierra los programas sin preguntar al apagar", "Puedes perder trabajo sin guardar a cambio de un apagado algo más corto.", "El valor predeterminado de AutoEndTasks es 0.", null) { Default = SettingValue.Text("0") },
        new("cfg.svchost-split", Ccs + @"Control|SvcHostSplitThresholdInKB", Category.Servicios, v => v is int i && i != 3670016, FindingState.Improvable, "Se cambió la agrupación de servicios de Windows", "Agrupar servicios ahorra algo de RAM, pero un fallo en uno puede arrastrar a los demás.", "El valor habitual en Windows es 3670016 KB.", null) { Default = SettingValue.DWord(3670016) },
    ];
}

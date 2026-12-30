using System.Diagnostics.Eventing.Reader;
using Microsoft.Win32;
using Upo.Core;
using Upo.Windows;

namespace Upo.Diagnostics.Modules;

public sealed class SystemModule : IScanModule
{
    public string Id => "system"; public string Name => "Sistema operativo"; public Category Category => Category.Windows;
    public void Scan(ModuleResult r, AuditData data, CancellationToken ct)
    {
        r.Try("Versión de Windows", () =>
        {
            var o = Wmi.Query("SELECT Caption,Version FROM Win32_OperatingSystem", ct: ct).First();
            r.Add("os.name", "Edición", o.Str("Caption"), "CIM Win32_OperatingSystem");
            r.Add("os.build", "Compilación", o.Str("Version"), "CIM Win32_OperatingSystem");
            r.Add("os.display", "Versión", Reg.Value(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "DisplayVersion"), "Registro CurrentVersion");
        });
        var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
        r.Add("os.uptime", "Tiempo desde el arranque", $"{(int)up.TotalDays} d {up.Hours} h", "GetTickCount64");
        if (up.TotalDays > 14) r.Report("os.uptime.long", FindingState.Improvable, "El equipo lleva mucho tiempo sin reiniciarse", $"{(int)up.TotalDays} días. El inicio rápido hace que apagar no siempre lo ponga a cero.", "Reinicia cuando te convenga.");
        r.Try("Reinicio pendiente", () =>
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var a = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending");
            using var b = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired");
            var p = a is not null || b is not null;
            r.Add("os.reboot", "Reinicio pendiente", p, "Registro CBS y Windows Update");
            if (p) r.Report("os.reboot.pending", FindingState.Problem, "Hay un reinicio pendiente", "Hay actualizaciones o componentes a medio instalar.", "Reinicia antes de optimizar o medir rendimiento.");
        });
        r.Try("Última actualización", () =>
        {
            var last = Wmi.Query("SELECT HotFixID,InstalledOn FROM Win32_QuickFixEngineering", ct: ct).Select(h => (Id: h.Str("HotFixID"), Ok: DateTime.TryParse(h.Str("InstalledOn"), System.Globalization.CultureInfo.InvariantCulture, out var d), Date: d)).Where(x => x.Ok).OrderByDescending(x => x.Date).FirstOrDefault();
            r.Add("os.lastupdate", "Última actualización registrada", last.Ok ? $"{last.Id} ({last.Date:d})" : null, "CIM Win32_QuickFixEngineering");
        });
        r.Try("Variables de entorno", () =>
        {
            var missing = 0; var total = 0; var dup = 0;
            foreach (var target in new[] { EnvironmentVariableTarget.User, EnvironmentVariableTarget.Machine })
            {
                var parts = (Environment.GetEnvironmentVariable("Path", target) ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                total += parts.Length; dup += parts.Length - parts.Distinct(StringComparer.OrdinalIgnoreCase).Count();
                missing += parts.Count(p => !Directory.Exists(Environment.ExpandEnvironmentVariables(p.Trim('"'))));
            }
            r.Add("env.path", "Entradas en PATH", total, "Entorno de usuario y equipo");
            r.Add("env.path.missing", "Entradas PATH inexistentes", missing, "Comprobación de carpetas");
            r.Add("env.path.dup", "Entradas PATH duplicadas", dup, "Comparación de texto");
            if (missing + dup > 0) r.Report("env.path.broken", FindingState.Improvable, "PATH contiene entradas sobrantes", $"{missing} inexistentes y {dup} duplicadas. El efecto en rendimiento es insignificante.", "Revísalas en Variables de entorno; algunas pueden pertenecer a unidades extraíbles.");
        });
    }
}

public sealed class PowerModule : IScanModule
{
    public string Id => "power"; public string Name => "Energía"; public Category Category => Category.Windows;
    public void Scan(ModuleResult r, AuditData data, CancellationToken ct)
    {
        r.Try("Plan de energía", () =>
        {
            var g = Native.ActiveScheme();
            r.Add("power.scheme", "Plan activo", Native.SchemeName(g), "PowerGetActiveScheme");
            r.Add("power.scheme.guid", "Identificador", g.ToString(), "PowerGetActiveScheme");
            r.Add("power.schemes", "Planes disponibles", string.Join(", ", Native.Schemes().Select(Native.SchemeName)), "PowerEnumerate");
            r.Add("power.balanced.available", "Plan Equilibrado disponible", Native.Schemes().Contains(new("381b4222-f694-41f0-9685-ff5bb260df2e")), "PowerEnumerate");
            r.Add("power.saver.available", "Plan Economizador disponible", Native.Schemes().Contains(new("a1841308-3541-4fab-bc81-f71556f20b4a")), "PowerEnumerate");
            var sub = new Guid("54533251-82be-4824-96c1-47b60b740d00");
            var max = Native.PowerAcValue(g, sub, new("bc5038f7-23e0-4960-96da-33abaf5935ec"));
            r.Add("power.cpu.min", "Estado mínimo de CPU (corriente)", Native.PowerAcValue(g, sub, new("893dee8e-2bef-41e0-89c6-b55d0929964c")), "PowerReadACValueIndex", "%");
            r.Add("power.cpu.max", "Estado máximo de CPU (corriente)", max, "PowerReadACValueIndex", "%");
            // Cada procesador expone solo algunos: el que falta no se publica ni se propone.
            foreach (var t in PowerTunings.All) r.Try("Energía " + t.Alias, () => r.Add(PowerTunings.Fact(t), "Parámetro " + t.Alias, (int)Native.PowerAcValue(g, t.Sub, t.Setting), "PowerReadACValueIndex"));
        });
        r.Try("Alimentación", () =>
        {
            var p = Native.Power();
            r.Add("power.ac", "Conectado a la corriente", p.AcLine == 1, "GetSystemPowerStatus");
            r.Add("power.saver", "Ahorro de batería activo", p.SaverOn == 1, "GetSystemPowerStatus");
        });
    }
}

public sealed class VisualModule : IScanModule
{
    public static readonly (string Key, string Label)[] Effects =
    [
        ("ClientAreaAnimation", "Animaciones de controles y ventanas"), ("MinimizeAnimation", "Animación al minimizar y maximizar"), ("MenuAnimation", "Animación de menús"),
        ("ComboBoxAnimation", "Animación de listas desplegables"), ("ListBoxSmoothScrolling", "Desplazamiento suave de listas"), ("SelectionFade", "Desvanecido de selección"),
        ("ToolTipAnimation", "Animación de sugerencias"), ("CursorShadow", "Sombra del puntero"), ("DropShadow", "Sombra de ventanas"), ("DragFullWindows", "Contenido al arrastrar ventanas")
    ];
    public string Id => "visual"; public string Name => "Efectos visuales"; public Category Category => Category.Windows;
    public void Scan(ModuleResult r, AuditData data, CancellationToken ct)
    {
        var h = new VisualEffectHandler();
        foreach (var (k, l) in Effects) r.Try(l, () => r.Add("visual." + k, l, h.Read(k).AsBool, "SystemParametersInfo"));
        r.Try("Transparencia", () => r.Add("visual.transparency", "Transparencia", (Reg.Int(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency") ?? 1) != 0, "Registro Personalize"));
    }
}

public sealed class FeaturesModule : IScanModule
{
    public string Id => "features"; public string Name => "Características opcionales"; public Category Category => Category.Windows;
    public TimeSpan Timeout => TimeSpan.FromSeconds(90);
    public void Scan(ModuleResult r, AuditData data, CancellationToken ct) => r.Try("Características opcionales", () =>
    {
        var on = Wmi.Query("SELECT Name,Caption FROM Win32_OptionalFeature WHERE InstallState=1", timeoutSeconds: 80, ct: ct);
        r.Add("features.count", "Características activas", on.Count, "CIM Win32_OptionalFeature");
        foreach (var f in on) r.Add("features." + f.Str("Name"), f.Str("Caption") is { Length: > 0 } c ? c : f.Str("Name"), "Activa", "CIM Win32_OptionalFeature");
        if (on.Any(f => f.Str("Name").Equals("SMB1Protocol", StringComparison.OrdinalIgnoreCase)))
            r.Report("features.smb1", FindingState.Problem, "SMB 1.0 está activo", "Es un protocolo antiguo e inseguro.", "Desactívalo salvo que un dispositivo antiguo lo necesite.", "https://learn.microsoft.com/windows-server/storage/file-server/troubleshoot/smbv1-not-installed-by-default-in-windows");
    });
}

public sealed class EventsModule : IScanModule
{
    public string Id => "events"; public string Name => "Errores y estabilidad"; public Category Category => Category.Windows;
    public void Scan(ModuleResult r, AuditData data, CancellationToken ct)
    {
        void Count(string key, string label, string log, string filter, string title, string detail, string action, int threshold = 1) => r.Try(label, () =>
        {
            var q = new EventLogQuery(log, PathType.LogName, $"*[System[{filter} and TimeCreated[timediff(@SystemTime) <= 2592000000]]]");
            using var reader = new EventLogReader(q);
            var n = 0;
            while (reader.ReadEvent() is { } e) { e.Dispose(); ct.ThrowIfCancellationRequested(); if (++n >= 5000) break; }
            r.Add("events." + key, label + " (30 días)", n, $"Registro de eventos: {log}");
            if (n >= threshold) r.Report("events." + key, FindingState.Problem, title, $"{n} registros en los últimos 30 días. {detail}", action);
        });
        Count("power", "Apagados inesperados", "System", "Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41", "Hubo apagados inesperados", "Puede ser un corte de luz, un bloqueo o la fuente de alimentación.", "Revisa temperaturas, alimentación y estabilidad de overclock.");
        Count("bugcheck", "Pantallazos azules", "System", "Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] and EventID=1001", "Hubo pantallazos azules", "Suelen deberse a controladores o hardware.", "Consulta el código en el Visor de eventos antes de optimizar.");
        Count("disk", "Errores de disco", "System", "Provider[@Name='disk'] and (EventID=7 or EventID=51 or EventID=153)", "Hay errores de lectura o escritura", "Un disco con errores causa tirones y pérdida de datos.", "Haz copia de seguridad y comprueba el disco y sus cables.");
        Count("whea", "Errores de hardware (WHEA)", "System", "Provider[@Name='Microsoft-Windows-WHEA-Logger'] and (Level=1 or Level=2 or Level=3)", "Windows registró errores de hardware", "Pueden indicar inestabilidad de CPU, RAM o PCIe.", "Prueba valores de fábrica en la UEFI si hay overclock.");
        Count("display", "Reinicios del controlador gráfico", "System", "Provider[@Name='Display'] and EventID=4101", "El controlador gráfico dejó de responder", "Produce congelaciones en juegos.", "Reinstala el controlador oficial y revisa overclock y temperaturas.");
        r.Try("Detalle de cierres de aplicaciones", () =>
        {
            var l = new List<(string App, string Module)>(); using var reader = new EventLogReader(new EventLogQuery("Application", PathType.LogName, "*[System[Provider[@Name='Application Error'] and EventID=1000 and TimeCreated[timediff(@SystemTime) <= 2592000000]]]"));
            while (l.Count < 5000 && reader.ReadEvent() is { } e) using (e) { ct.ThrowIfCancellationRequested(); if (e.Properties.Count > 3) l.Add((e.Properties[0].Value?.ToString() ?? "", e.Properties[3].Value?.ToString() ?? "")); }
            data.Set<CrashInfo>(l.GroupBy(x => x.App).Select(g => new CrashInfo(g.Key, g.GroupBy(x => x.Module).MaxBy(m => m.Count())!.Key, g.Count())).OrderByDescending(x => x.Count).ToList());
        });
        r.Try("Fallos de servicios", () =>
        {
            var l = new List<string>(); using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, "*[System[Provider[@Name='Service Control Manager'] and (EventID=7000 or EventID=7031 or EventID=7034) and TimeCreated[timediff(@SystemTime) <= 2592000000]]]"));
            while (l.Count < 5000 && reader.ReadEvent() is { } e) using (e) { ct.ThrowIfCancellationRequested(); if (e.Properties.Count > 0 && e.Properties[0].Value is string n) l.Add(n); }
            data.Set<ServiceFailure>(l.GroupBy(x => x).Select(g => new ServiceFailure(g.Key, g.Count())).OrderByDescending(x => x.Count).ToList());
        });
        Count("apps", "Cierres de aplicaciones", "Application", "Provider[@Name='Application Error'] and EventID=1000", "Varias aplicaciones se cerraron por error", "Pueden repetirse para una misma aplicación.", "Consulta el Monitor de confiabilidad para ver cuáles.", 5);
    }
}

public sealed class SecurityModule : IScanModule
{
    public string Id => "security"; public string Name => "Seguridad"; public Category Category => Category.Seguridad;
    public void Scan(ModuleResult r, AuditData data, CancellationToken ct)
    {
        r.Try("Antivirus", () =>
        {
            r.Try("Productos antivirus", () => r.Add("sec.av.products", "Antivirus registrados", string.Join(", ", Wmi.Query("SELECT displayName FROM AntiVirusProduct", @"root\SecurityCenter2", ct: ct).Select(a => a.Str("displayName")).Distinct()), "Centro de seguridad (WMI)"));
            var h = Probes.Antivirus();
            r.Add("sec.av", "Estado del antivirus", h switch { Probes.Health.Good => "Correcto", Probes.Health.NotMonitored => "No supervisado", Probes.Health.Poor => "Requiere atención", Probes.Health.Snoozed => "Pausado", _ => null }, "WscGetSecurityProviderHealth");
            if (h is null) r.Gap("Estado del antivirus", "El Centro de seguridad no respondió.");
            else if (h != Probes.Health.Good) r.Report("sec.av.state", FindingState.Problem, "Windows avisa de un problema con el antivirus", $"Estado informado: {r.Facts[^1].Display}. Puede que la protección esté pausada o desactualizada.", "Abre Seguridad de Windows o tu antivirus y comprueba la protección.", "https://learn.microsoft.com/windows/win32/api/wscapi/nf-wscapi-wscgetsecurityproviderhealth");
            r.Report("sec.keep", FindingState.DoNotModify, "Mantener las protecciones activas", "Esta aplicación nunca desactiva antivirus, firewall ni mitigaciones para ganar FPS.");
        });
        r.Try("Firewall", () =>
        {
            var off = new List<string>();
            foreach (var (k, n) in new[] { ("DomainProfile", "Dominio"), ("StandardProfile", "Privado"), ("PublicProfile", "Público") })
            {
                var on = Reg.Int(RegistryHive.LocalMachine, $@"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\{k}", "EnableFirewall");
                r.Add("sec.fw." + k, $"Firewall, perfil {n}", on is null ? null : on != 0, "Registro FirewallPolicy (configuración local)");
                if (on == 0) off.Add(n);
            }
            if (off.Count > 0) r.Report("sec.fw.off", FindingState.Problem, "El firewall de Windows tiene perfiles desactivados", string.Join(", ", off) + ".", "Actívalos, salvo que otro firewall lo gestione.");
        });
        r.Try("Control de cuentas", () =>
        {
            var on = Reg.Int(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA") != 0;
            r.Add("sec.uac", "Control de cuentas (UAC) activo", on, "Registro Policies");
            if (!on) r.Report("sec.uac.off", FindingState.Problem, "UAC está desactivado", "Cualquier programa se ejecuta con privilegios elevados.", "Reactívalo desde el Panel de control.");
        });
        r.Try("Seguridad basada en virtualización", () =>
        {
            var d = Wmi.Query("SELECT VirtualizationBasedSecurityStatus,SecurityServicesRunning FROM Win32_DeviceGuard", @"root\Microsoft\Windows\DeviceGuard", ct: ct).First();
            r.Add("sec.vbs", "VBS en ejecución", d.Num("VirtualizationBasedSecurityStatus") == 2, "CIM Win32_DeviceGuard");
            r.Add("sec.hvci", "Integridad de memoria en ejecución", d.GetValueOrDefault("SecurityServicesRunning") is uint[] s && s.Contains(2u), "CIM Win32_DeviceGuard");
        });
        r.Try("Arranque seguro", () => { var v = Reg.Int(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled"); r.Add("sec.secureboot", "Arranque seguro", v is null ? null : v == 1, "Registro SecureBoot"); });
        if (!Native.IsElevated()) r.Gap("BitLocker", "Requiere permisos de administrador.");
        else r.Try("BitLocker", () => { foreach (var v in Wmi.Query("SELECT DriveLetter,ProtectionStatus FROM Win32_EncryptableVolume", @"root\cimv2\Security\MicrosoftVolumeEncryption", ct: ct)) r.Add("sec.bl." + v.Str("DriveLetter"), $"BitLocker en {v.Str("DriveLetter")}", v.Num("ProtectionStatus") == 1, "CIM Win32_EncryptableVolume"); });
    }
}

public sealed class NetworkModule : IScanModule
{
    public string Id => "network"; public string Name => "Red y latencia"; public Category Category => Category.Red;
    public void Scan(ModuleResult r, AuditData data, CancellationToken ct) => r.Try("Adaptadores de red", () =>
    {
        var nics = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up && n.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Loopback).ToList();
        var i = 0; var links = new List<NetLink>(); data.Set<NetLink>(links);
        foreach (var n in nics)
        {
            var ip = n.GetIPProperties();
            var gw = ip.GatewayAddresses.Select(g => g.Address).FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !a.Equals(System.Net.IPAddress.Any));
            if (gw is null) continue;
            var k = $"net{i++}."; var st = n.GetIPStatistics();
            r.Add(k + "name", "Adaptador", $"{n.Description} ({n.NetworkInterfaceType})", "GetAdaptersAddresses");
            r.Add(k + "speed", "Velocidad de enlace", n.Speed / 1_000_000, "GetAdaptersAddresses", "Mbps");
            links.Add(new(n.Description, n.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Ethernet, n.Speed / 1_000_000));
            r.Add(k + "dns", "Servidores DNS configurados", ip.DnsAddresses.Count, "GetAdaptersAddresses");
            r.Add(k + "errors", "Errores y descartes de entrada", st.IncomingPacketsWithErrors + st.IncomingPacketsDiscarded, "GetIfEntry2");
            r.Try("Latencia al router", () =>
            {
                using var ping = new System.Net.NetworkInformation.Ping(); var times = new List<long>();
                for (var j = 0; j < 10; j++) { ct.ThrowIfCancellationRequested(); var p = ping.Send(gw, 800); if (p.Status == System.Net.NetworkInformation.IPStatus.Success) times.Add(p.RoundtripTime); Thread.Sleep(100); }
                if (times.Count == 0) { r.Gap("Latencia al router", "El router no responde a ping."); return; }
                r.Add(k + "ping", "Latencia media al router", times.Average(), "ICMP local (10 envíos, sin salir a internet)", "ms");
                r.Add(k + "loss", "Pérdida hasta el router", (10 - times.Count) * 10, "ICMP local", "%");
                if (times.Count < 9 || times.Average() > 15) r.Report(k + "lan", FindingState.Problem, "La red local muestra latencia o pérdidas", $"{times.Average():0.#} ms de media y {(10 - times.Count) * 10} % de pérdida hasta el router.", "Prueba con cable o acércate al router. Los ajustes TCP genéricos no lo resuelven.");
            });
        }
        r.Add("net.count", "Adaptadores con salida", i, "GetAdaptersAddresses");
        r.Report("net.no-tweaks", FindingState.DoNotModify, "No aplicar «trucos» TCP genéricos", "Windows ajusta TCP automáticamente. Microsoft desaconseja cambiar TcpAckFrequency sin estudiar el entorno.", null, "https://learn.microsoft.com/troubleshoot/windows-server/networking/registry-entry-control-tcp-acknowledgment-behavior");
    });
}

/// <summary>Lee la tabla ConfigChecks. Solo consulta valores concretos; no recorre el Registro.</summary>
public sealed class ConfigModule : IScanModule
{
    public string Id => "config"; public string Name => "Configuración modificada"; public Category Category => Category.Windows;
    public void Scan(ModuleResult r, AuditData data, CancellationToken ct)
    {
        var values = new List<ConfigValue>();
        foreach (var c in ConfigChecks.All) r.Try(c.Title, () =>
        {
            static object? Read(string a) { var i = a.IndexOf('|'); return Reg.Value(a.StartsWith("HKLM") ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, a[5..i], a[(i + 1)..]); }
            var bar = c.Address.IndexOf('|'); var v = Read(c.Address);
            values.Add(new(c.Id, c.Needs is { } n && Read(n.Address) as int? != n.Value ? null : v)); r.Add(c.Id, c.Address[(bar + 1)..], v?.ToString() ?? "Predeterminado de Windows", "Registro " + c.Address[5..bar]);
        });
        data.Set<ConfigValue>(values);
        r.Try("Depuradores asociados a programas", () =>
        {
            var l = new List<IfeoDebugger>(); using var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64); using var k = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options");
            var denied = 0;
            foreach (var n in k?.GetSubKeyNames() ?? [])
                try { using var s = k!.OpenSubKey(n); if (s?.GetValue("Debugger") is string d && d.Trim() != "") l.Add(new(n, d)); } catch (System.Security.SecurityException) { denied++; }
            if (denied > 0) r.Gap("Depuradores asociados a programas", $"{denied} entradas requieren permisos de administrador.");
            data.Set<IfeoDebugger>(l); r.Add("config.ifeo", "Programas con depurador asociado", l.Count, "Registro Image File Execution Options");
        });
        r.Try("Modos de compatibilidad", () =>
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers");
            var l = (k?.GetValueNames() ?? []).Where(n => n.Length > 3 && File.Exists(n)).Select(n => new CompatLayer(n, k!.GetValue(n)?.ToString() ?? "")).ToList();
            data.Set<CompatLayer>(l); r.Add("config.layers", "Programas con modo de compatibilidad", l.Count, "Registro AppCompatFlags");
        });
    }
}

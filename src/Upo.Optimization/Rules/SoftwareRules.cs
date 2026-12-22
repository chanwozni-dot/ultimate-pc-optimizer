using Upo.Core;
using Upo.Windows;

namespace Upo.Optimization.Rules;

/// <summary>Procesos, servicios, tareas, inicio y aplicaciones, cruzados entre sí.</summary>
public static class SoftwareRules
{
    private static Rule R(string id, string name, Category c, string sources, string condition, Action<RuleContext> run) => new(new(id, name, c, sources, condition), run);
    private static readonly HashSet<string> SystemNames = new(StringComparer.OrdinalIgnoreCase) { "svchost.exe", "runtimebroker.exe", "csrss.exe", "lsass.exe", "services.exe", "smss.exe", "wininit.exe", "winlogon.exe", "explorer.exe", "taskhostw.exe", "dllhost.exe", "conhost.exe", "spoolsv.exe", "sihost.exe", "dwm.exe", "rundll32.exe", "fontdrvhost.exe", "ctfmon.exe" };
    private static readonly string[] Overlays = ["Discord", "GameOverlayUI", "gameoverlayui64", "NVIDIA Overlay", "nvsphelper64", "RadeonSoftware", "Overwolf", "RTSS", "MSIAfterburner", "obs64", "Medal", "GameBar"];
    private static readonly string[] Launchers = ["steam", "steamwebhelper", "EpicGamesLauncher", "EpicWebHelper", "EADesktop", "UbisoftConnect", "upc", "UplayWebCore", "GalaxyClient", "Battle.net", "RiotClientServices"];
    private static readonly string[] Tuners = ["CCleaner", "Advanced SystemCare", "Driver Booster", "Razer Cortex", "Wise Care", "Glary Utilities", "Avast Cleanup", "AVG TuneUp", "Auslogics", "IObit", "PC Manager", "Ashampoo WinOptimizer", "Hone"];
    private static readonly string[] Essential = ["EventLog", "Schedule", "Winmgmt", "CryptSvc", "Dhcp", "Dnscache", "BFE", "mpssvc", "AudioSrv", "AudioEndpointBuilder", "ProfSvc", "wuauserv", "BITS", "SysMain", "wscsvc", "TrustedInstaller", "PlugPlay", "Power", "msiserver", "UsoSvc"];
    private static bool OutsideWindows(string? p) => p is not null && Path.IsPathFullyQualified(p) && SystemNames.Contains(Path.GetFileName(p)) && !p.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\", StringComparison.OrdinalIgnoreCase);
    /// <summary>Misma carpeta de instalación: se compara el primer tramo bajo Archivos de programa, AppData o la unidad.</summary>
    public static bool SameApp(string exe, string dll)
    {
        static string Root(string p) { var s = p.Split('\\'); var n = p.Contains(@"\AppData\", StringComparison.OrdinalIgnoreCase) ? 7 : p.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) ? 4 : p.Contains(@"\steamapps\common\", StringComparison.OrdinalIgnoreCase) ? Array.FindIndex(s, x => x.Equals("common", StringComparison.OrdinalIgnoreCase)) + 2 : 3; return string.Join('\\', s.Take(Math.Min(n, s.Length - 1))); }
        return Root(exe).Equals(Root(dll), StringComparison.OrdinalIgnoreCase);
    }
    private static bool Own(TaskInfo t) => t.Path.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase);
    private static bool AtLogon(TaskInfo t) => t.Triggers.Any(x => x is "LogonTrigger" or "BootTrigger");
    private static long Ram(RuleContext c, string? exe) => exe is null ? 0 : (c.Report.Data.Get<ProcessInfo>() ?? []).Where(p => string.Equals(p.Path, exe, StringComparison.OrdinalIgnoreCase)).Sum(p => p.WorkingSet);

    public static IEnumerable<Rule> All()
    {
        // ---- Seguridad ----
        yield return R("sec.impostor", "Programas con nombre de Windows fuera de Windows", Category.Seguridad, "Tareas, servicios, inicio y procesos", "Un ejecutable con nombre del sistema está fuera de la carpeta de Windows", c =>
        {
            var hits = c.Need<TaskInfo>().Where(t => !Own(t)).Select(t => ($"la tarea {t.Path}", t.Executable, t.ExecutableExists)).Concat(c.Need<ServiceInfo>().Select(s => ($"el servicio {s.Display}", s.Executable, true)))
                .Concat((c.Report.Data.Get<StartupEntry>() ?? []).Select(s => ($"el inicio «{s.Name}»", s.Executable, true))).Concat((c.Report.Data.Get<ProcessInfo>() ?? []).Select(p => ($"el proceso {p.Name}", p.Path, true))).Where(x => OutsideWindows(x.Item2)).GroupBy(x => x.Item2!, StringComparer.OrdinalIgnoreCase).Select(g => (string.Join(" y ", g.Select(x => x.Item1).Distinct().Take(3)), g.Key, g.All(x => x.Item3))).ToList();
            foreach (var (who, path, exists) in hits) c.Say(FindingState.Problem, $"Posible malware en {who}", $"Apunta a {path}. Windows no guarda ahí ese programa; imitar nombres del sistema es una técnica habitual del malware. {(exists ? "El archivo existe." : "El archivo ya no está, pero la entrada sigue registrada.")}", "Analiza el equipo sin conexión con tu antivirus o Microsoft Defender. No abras el archivo.", "https://support.microsoft.com/windows/security/threat-malware-protection/virus-and-threat-protection-in-the-windows-security-app", path);
        });
        yield return R("task.scripts", "Tareas que ejecutan scripts", Category.Seguridad, "Programador de tareas", "Una tarea ajena a Windows inicia un intérprete de scripts", c =>
        {
            foreach (var t in c.Need<TaskInfo>().Where(t => t.Enabled && !Own(t) && Path.GetFileNameWithoutExtension(t.Executable ?? "").ToLowerInvariant() is "wscript" or "cscript" or "mshta" or "powershell" or "pwsh" or "cmd"))
                c.Say(FindingState.Improvable, $"La tarea {t.Path} ejecuta un script", $"Usa {Path.GetFileName(t.Executable)}{(t.Highest ? " con privilegios máximos" : "")}. Puede ser legítima, pero conviene saber quién la creó.", "Revísala en el Programador de tareas.", key: t.Path);
        });
        // ---- Datos profundos ----
        yield return R("mod.injected", "Bibliotecas ajenas dentro de otros programas", Category.Aplicaciones, "Bibliotecas cargadas × procesos", "Una biblioteca de terceros está cargada en 5 o más programas que no son suyos", c =>
        {
            var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\"; var paths = c.Need<ProcessInfo>().Where(p => p.Path is not null).GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Path!, StringComparer.OrdinalIgnoreCase);
            var hits = c.Deep("Procesos:Bibliotecas cargadas").Where(o => !o.Value.StartsWith(win, StringComparison.OrdinalIgnoreCase) && Path.IsPathFullyQualified(o.Value))
                .Where(o => paths.TryGetValue(o.Instance, out var exe) && !SameApp(exe, o.Value)).GroupBy(o => o.Value, StringComparer.OrdinalIgnoreCase).Select(g => (Dll: g.Key, Apps: g.Select(o => o.Instance).Distinct(StringComparer.OrdinalIgnoreCase).ToList())).Where(x => x.Apps.Count >= 5)
                .Select(x => (x.Dll, x.Apps, Company: Images.Company(x.Dll))).Where(x => !Vendors.IsMicrosoft(x.Company) && !Vendors.IsProtected(x.Company, x.Dll)).ToList();
            foreach (var g in hits.GroupBy(x => x.Company ?? Path.GetFileName(x.Dll)))
                c.Say(FindingState.Improvable, $"{g.Key} se carga dentro de otros programas", $"{string.Join(", ", g.Select(x => Path.GetFileName(x.Dll)).Take(3))} está en {g.Max(x => x.Apps.Count)} programas, entre ellos {string.Join(", ", g.First().Apps.Take(4))}. Suele deberse a superposiciones o personalización y puede causar cierres.", "Si un juego se cierra, prueba a cerrar ese programa antes de jugar.", key: g.Key);
        });
        yield return R("win.event-noise", "Errores que se repiten sin parar", Category.Windows, "Registro de eventos (30 días)", "Un mismo error aparece 300 veces o más en 30 días en los registros Sistema o Aplicación", c =>
        {
            foreach (var o in c.Deep("EventLog:Eventos de los últimos 30 días").Where(o => o.Property == "Veces" && o.Instance.Split(" | ") is ["System" or "Application", _, _, "Error" or "Crítico"]).Select(o => (P: o.Instance.Split(" | "), N: int.Parse(o.Value, System.Globalization.CultureInfo.InvariantCulture))).Where(x => x.N >= 300).OrderByDescending(x => x.N).Take(5))
                c.Say(FindingState.Improvable, $"{o.P[1]} registró el mismo error {o.N:N0} veces en 30 días", $"Evento {o.P[2]} del registro {o.P[0]}.", "Abre el Visor de eventos y busca ese origen e identificador para ver la causa.", key: $"{o.P[1]}:{o.P[2]}");
        });
        // ---- Tareas ----
        yield return new(new("task.orphan", "Tareas × programas inexistentes", Category.Procesos, "Programador de tareas, sistema de archivos", "La tarea está activada y Windows confirma que su programa no existe") { Risk = RiskLevel.Low, Benefit = "Evita intentos fallidos", Apply = "Desactiva la tarea sin borrarla", Verify = "Relectura del estado", Revert = "Vuelve a activarla" }, c =>
        {
            foreach (var t in c.Need<TaskInfo>().Where(t => !t.ExecutableExists && !Vendors.IsMicrosoft(t.Author) && c.Handlers.IsAllowed("task", t.Path)))
            {
                var def = Task(t, "orphan", $"Desactivar la tarea «{t.Name}», cuyo programa no existe", "El programa que debía ejecutar ya no está.", "Windows deja de intentar iniciar algo que falla. El ahorro es mínimo.", "Si reinstalas el programa, quizá tengas que volver a activarla.", RiskLevel.Low);
                c.Offer(!t.Enabled ? new(def, FindingState.AlreadyOptimal, "Desactivada", "Desactivada", "Ya está desactivada.", []) : new(def, FindingState.Opportunity, "Activada", "Desactivada", $"No existe {t.Executable}.{(OutsideWindows(t.Executable) ? " Además imita el nombre de un programa de Windows: consulta el aviso de seguridad en Auditoría." : "")}", [new("task", t.Path, SettingValue.Bool(true), SettingValue.Bool(false))]));
            }
        });
        yield return new(new("task.logon", "Tareas de terceros al iniciar sesión", Category.Procesos, "Programador de tareas, procesos", "Una tarea de terceros se inicia con Windows y no es seguridad, controlador ni actualizador") { Risk = RiskLevel.Medium, Benefit = "Menos programas al arrancar", Apply = "Desactiva la tarea sin borrarla", Verify = "Relectura del estado", Revert = "Vuelve a activarla" }, c =>
        {
            foreach (var t in c.Need<TaskInfo>().Where(t => t.ExecutableExists && t.Executable is not null && AtLogon(t) && c.Handlers.IsAllowed("task", t.Path) && !Vendors.IsMicrosoft(t.Company) && !OutsideWindows(t.Executable)))
            {
                var ram = Ram(c, t.Executable); var who = t.Company ?? t.Author ?? "editor no identificado";
                var def = Task(t, "logon", $"No ejecutar «{t.Name}» al iniciar sesión", "Se inicia sola con Windows.", ram > 0 ? $"Ahora mismo su programa usa {SystemRules.Mb(ram)}." : "Menos trabajo al arrancar. No se midió consumo porque no está en ejecución.", "El programa puede perder una función automática, como avisos o control de dispositivos.", RiskLevel.Medium);
                c.Offer(!t.Enabled ? new(def, FindingState.AlreadyOptimal, "Desactivada", "Desactivada", "Ya está desactivada.", []) : Vendors.IsProtected(t.Path, t.Company, t.Executable) || Vendors.IsUpdater(t.Name, t.Path, Path.GetFileName(t.Executable)) ? new(def, FindingState.DoNotModify, "Activada", "Sin cambios", $"Es seguridad, controlador o un actualizador ({who}). Se protege.", [])
                    : new(def, FindingState.Opportunity, "Activada", "Desactivada", $"Decide tú si la necesitas ({who}).", [new("task", t.Path, SettingValue.Bool(true), SettingValue.Bool(false))], false));
            }
        });
        yield return R("task.duplicate-updaters", "Actualizadores repetidos", Category.Aplicaciones, "Programador de tareas", "Un mismo programa registra 3 o más tareas de actualización", c =>
        {
            foreach (var g in c.Need<TaskInfo>().Where(t => t.Enabled && t.ExecutableExists && !Own(t) && !Vendors.IsMicrosoft(t.Company) && Vendors.IsUpdater(t.Name, Path.GetFileName(t.Executable))).GroupBy(t => t.Company ?? System.Text.RegularExpressions.Regex.Match(t.Name, @"^[A-Za-z ]+").Value.Trim()).Where(g => g.Key.Length > 2 && g.Count() >= 3))
                c.Say(FindingState.Opportunity, $"{g.Key} tiene {g.Count()} tareas de actualización", string.Join(", ", g.Take(6).Select(t => t.Name)) + (g.Count() > 6 ? "…" : "") + ". Suelen quedar de instalaciones anteriores.", "Actualiza o reinstala el programa. No se automatiza porque una de ellas mantiene sus parches al día.", key: g.Key);
        });
        yield return R("task.failing", "Tareas que fallan", Category.Procesos, "Programador de tareas", "La última ejecución de una tarea de terceros devolvió un error de sistema", c =>
        {
            var l = c.Need<TaskInfo>().Where(t => t.Enabled && !Own(t) && t.ExecutableExists && t.LastResult < 0 && (uint)t.LastResult is not (0x800710E0 or 0xC000013A or 0x80041306)).ToList();
            if (l.Count > 0) c.Say(FindingState.Improvable, l.Count == 1 ? "Una tarea ajena a Windows termina con error" : $"{l.Count} tareas ajenas a Windows terminan con error", string.Join("; ", l.Take(8).Select(t => $"{System.Text.RegularExpressions.Regex.Replace(t.Name, @"-?S-1-5-21[\d-]+", "")} (0x{t.LastResult:X8})")) + ".", "Repara o actualiza el programa que las creó.");
        });
        // ---- Servicios ----
        yield return new(new("svc.third-party", "Servicios de terceros × memoria que usan", Category.Servicios, "Win32_Service, procesos", "Servicio automático de terceros que no es seguridad, controlador, actualizador ni de Windows") { Risk = RiskLevel.Medium, Benefit = "Memoria y arranque", Apply = "ChangeServiceConfig: automático a manual, nunca deshabilitado", Verify = "Relectura del tipo de inicio", Revert = "Restaura tipo y retardo" }, c =>
        {
            var procs = c.Need<ProcessInfo>().ToDictionary(p => p.Pid);
            foreach (var s in c.Need<ServiceInfo>().Where(s => s.StartMode is "Auto" or "Manual" && s.Company is not null && !Vendors.IsMicrosoft(s.Company)))
            {
                var ok = c.Handlers.IsAllowed("service-start", s.Name); if (s.StartMode == "Manual" && !ok) continue; var ram = procs.GetValueOrDefault(s.Pid)?.WorkingSet ?? 0;
                var def = new OptimizationDefinition { Id = "service.manual." + s.Name.ToLowerInvariant(), Name = $"Iniciar «{s.Display}» solo cuando haga falta", Category = Category.Servicios, Description = $"Pasa el servicio {s.Name} de automático a manual. No lo detiene ni lo deshabilita.", Reason = "Se inicia con Windows aunque no uses su programa.",
                    Benefit = ram > 0 ? $"Ahora mismo usa {SystemRules.Mb(ram)}." : "Ahora no está en ejecución: el beneficio sería mínimo.", Risks = "Si su programa no sabe iniciarlo, dejará de funcionar hasta que lo reviertas.", Risk = RiskLevel.Medium, Compatibility = "Windows 10 y 11", RequiresAdmin = true, Requirements = "Administrador", Restart = RestartNeed.Reboot,
                    ApplyMethod = "ChangeServiceConfig (API de servicios).", Documentation = "https://learn.microsoft.com/windows/win32/api/winsvc/nf-winsvc-changeserviceconfigw" };
                c.Offer(s.StartMode == "Manual" ? new(def, FindingState.AlreadyOptimal, "Manual", "Manual", "Ya se inicia solo cuando hace falta.", []) : !ok ? new(def, FindingState.DoNotModify, "Automático", "Sin cambios", $"Es seguridad, controlador, VPN o un actualizador ({s.Company}). Se protege.", [])
                    : new(def, FindingState.Opportunity, "Automático", "Manual", $"De {s.Company}. Decide tú si lo necesitas siempre activo.", [Change(c, s.Name)], false));
            }
            static SettingChange Change(RuleContext c, string n) { var v = c.Handlers.Get("service-start", n).Read(n); return new("service-start", n, v, SettingValue.Text("3;" + v.Data!.Split(';')[1])); }
        });
        yield return R("svc.missing", "Servicios × programas inexistentes", Category.Servicios, "Win32_Service, sistema de archivos", "Windows confirma que falta el ejecutable del servicio", c =>
        {
            foreach (var s in c.Need<ServiceInfo>().Where(s => s.StartMode != "Disabled" && s.RawPath is not null)) if (Target(s.RawPath!) is { } p && Images.IsMissing(p)) c.Say(FindingState.Improvable, $"El servicio «{s.Display}» apunta a un archivo que no existe", $"{p}. Suele quedar tras una desinstalación incompleta.", "Reinstala y desinstala el programa, o usa su herramienta de limpieza oficial.", key: s.Name);
            static string? Target(string raw) { var c = Environment.ExpandEnvironmentVariables(raw.Trim()); if (c.StartsWith('"')) { var e = c.IndexOf('"', 1); return e > 1 ? c[1..e] : null; } var i = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase); return i > 0 && c.IndexOf(".exe", i + 4, StringComparison.OrdinalIgnoreCase) < 0 ? c[..(i + 4)] : null; }
        });
        yield return R("svc.unquoted", "Rutas de servicio sin comillas", Category.Seguridad, "Win32_Service", "La ruta contiene espacios y no lleva comillas", c =>
        {
            var l = c.Need<ServiceInfo>().Where(s => s.StartMode != "Disabled" && s.RawPath is { } r && !r.StartsWith('"') && r.IndexOf(".exe", StringComparison.OrdinalIgnoreCase) is > 0 and var i && r[..i].Contains(' ')).ToList();
            if (l.Count > 0) c.Say(FindingState.Improvable, $"{l.Count} servicios tienen la ruta sin comillas", string.Join(", ", l.Take(8).Select(s => s.Display)) + ". Si alguien puede escribir en las carpetas superiores, permitiría suplantarlos.", "Actualiza esos programas. Corregirlo corresponde a su fabricante.", "https://cwe.mitre.org/data/definitions/428.html");
        });
        yield return R("svc.failures", "Errores × servicios", Category.Servicios, "Eventos 7000, 7031 y 7034, Win32_Service", "Un servicio falló 3 o más veces en 30 días", c =>
        {
            var s = c.Need<ServiceInfo>(); foreach (var f in c.Need<ServiceFailure>().Where(f => f.Count >= 3)) { var m = s.FirstOrDefault(x => x.Display == f.Service || x.Name == f.Service); c.Say(FindingState.Problem, $"El servicio «{f.Service}» falló {f.Count} veces en 30 días", m is null ? "No figura entre los servicios actuales: puede ser un controlador o haberse desinstalado." : $"Editor: {m.Company ?? "no identificado"}. Estado actual: {(m.State == "Running" ? "en ejecución" : "detenido")}.", m is null ? "No requiere acción si los fallos son antiguos." : "Repara o reinstala el programa al que pertenece.", key: f.Service); }
        });
        yield return R("svc.stopped", "Servicios automáticos detenidos con error", Category.Servicios, "Win32_Service", "Inicio automático, detenido y con código de error", c =>
        {
            var l = c.Need<ServiceInfo>().Where(s => s.StartMode == "Auto" && s.State == "Stopped" && s.ExitCode is not (0 or 1077)).ToList(); if (l.Count > 0) c.Say(FindingState.Improvable, $"{l.Count} servicios automáticos se detuvieron con error", string.Join("; ", l.Take(8).Select(s => $"{s.Display} (código {s.ExitCode})")) + ".", "Consulta el error en el Visor de eventos o repara el programa.");
        });
        yield return R("svc.essential", "Servicios esenciales deshabilitados", Category.Servicios, "Win32_Service", "Un servicio básico de Windows está deshabilitado", c =>
        {
            foreach (var s in c.Need<ServiceInfo>().Where(s => s.StartMode == "Disabled" && Essential.Contains(s.Name, StringComparer.OrdinalIgnoreCase))) c.Say(FindingState.Problem, $"El servicio «{s.Display}» está deshabilitado", "Forma parte del funcionamiento normal de Windows. Suele deshabilitarlo un «optimizador».", "Restaura su inicio predeterminado en Servicios.", "https://learn.microsoft.com/windows/iot/iot-enterprise/optimize/services", s.Name);
        });
        // ---- Inicio ----
        yield return new(new("startup.store", "Aplicaciones de Store al iniciar", Category.Aplicaciones, "Registro SystemAppData", "La tarea de inicio está en estado activado") { Risk = RiskLevel.Low, Benefit = "Menos aplicaciones al arrancar", Apply = "Estado 1: desactivada por el usuario", Verify = "Relectura del estado", Revert = "Restaura el estado original" }, c =>
        {
            foreach (var s in c.Need<StoreStartup>())
            {
                var prot = Vendors.IsProtected(s.Package) || s.Package.Contains("SecHealth", StringComparison.OrdinalIgnoreCase);
                var def = new OptimizationDefinition { Id = "startup.store." + s.Address.ToLowerInvariant(), Name = $"No iniciar «{s.Package}» con Windows", Category = Category.Aplicaciones, Description = $"Desactiva la tarea de inicio {s.TaskId} de esta aplicación de Microsoft Store.", Reason = "Se carga en segundo plano al iniciar sesión.", Benefit = "Menos memoria ocupada al arrancar. No se ha medido.", Risks = "No recibirás sus avisos hasta que la abras.",
                    Compatibility = "Windows 10 y 11", Restart = RestartNeed.SignOut, ApplyMethod = "El mismo estado que cambia Configuración > Aplicaciones > Inicio.", Evidence = Evidence.Community, Documentation = "https://learn.microsoft.com/uwp/api/windows.applicationmodel.startuptaskstate" };
                c.Offer(s.State is 0 or 1 or 3 ? new(def, FindingState.AlreadyOptimal, "Desactivada", "Desactivada", "Ya no se inicia con Windows.", []) : s.State != 2 || prot ? new(def, FindingState.DoNotModify, "Activada", "Sin cambios", s.State == 4 ? "La impone una directiva." : "Se protege.", []) : new(def, FindingState.Opportunity, "Activada", "Desactivada", "Decide tú si la necesitas al arrancar.", [new("registry", s.Address, SettingValue.DWord(2), SettingValue.DWord(1))], false));
            }
        });
        yield return R("startup.weight", "Programas de inicio × RAM medida", Category.Aplicaciones, "Registro Run, procesos", "Los programas de inicio usan más del 8 % de la RAM", c =>
        {
            var l = c.Need<StartupEntry>().Where(e => e.Enabled && e.Executable is not null).DistinctBy(e => e.Executable!.ToLowerInvariant()).Select(e => (e.Name, Ram: Ram(c, e.Executable))).Where(x => x.Ram > 0).OrderByDescending(x => x.Ram).ToList(); var total = l.Sum(x => x.Ram); c.Explain($"Programas de inicio en ejecución: {l.Count}, {SystemRules.Mb(total)}.");
            if (SystemRules.Gb(total) > c.Num("mem.total") * 0.08) c.Say(FindingState.Improvable, $"Los programas de inicio ocupan {SystemRules.Mb(total)}", string.Join("; ", l.Take(6).Select(x => $"{x.Name} ({SystemRules.Mb(x.Ram)})")) + ". Incluye memoria compartida.", "Revisa en Optimizaciones cuáles puedes quitar del inicio.");
        });
        yield return R("startup.missing", "Inicio × programas inexistentes", Category.Aplicaciones, "Registro Run, sistema de archivos", "Una entrada activada apunta a un archivo inexistente", c =>
        {
            foreach (var e in c.Need<StartupEntry>().Where(e => e.Enabled)) if (e.Executable is { } p && Images.IsMissing(p)) c.Say(FindingState.Improvable, $"«{e.Name}» intenta iniciar un programa que no existe", p, "Puedes desactivarla en Optimizaciones.", key: e.Name);
        });
        // ---- Aplicaciones ----
        yield return R("app.crashes", "Cierres × aplicación × módulo que falla", Category.Aplicaciones, "Eventos Application Error, programas, GPU", "Una aplicación se cerró por error 3 o más veces en 30 días", c =>
        {
            var l = c.Need<CrashInfo>(); if (l.Any(x => x.Count >= 3)) c.Replaces("events.apps"); var apps = c.Report.Data.Get<InstalledApp>() ?? [];
            foreach (var x in l.Where(x => x.Count >= 3).Take(15))
            {
                var m = x.Module.ToLowerInvariant(); var gpu = new[] { "ati", "amd", "nvwgf", "nvoglv", "igd", "igc", "d3d", "dxgi" }.Any(m.StartsWith); var app = apps.FirstOrDefault(a => Path.GetFileNameWithoutExtension(x.App) is { Length: > 3 } n && n.ToLowerInvariant() is not ("setup" or "install" or "installer" or "update" or "updater" or "launcher" or "helper" or "game" or "java" or "node" or "python") && a.Name.Replace(" ", "").StartsWith(n, StringComparison.OrdinalIgnoreCase));
                c.Say(FindingState.Problem, $"{x.App} se cerró por error {x.Count} veces en 30 días", $"Módulo más frecuente: {x.Module}{(gpu ? ", relacionado con los gráficos" : "")}.{(app is null ? "" : $" Programa: {app.Name} {app.Version}.")}", gpu ? "Actualiza el controlador gráfico y quita overclock y superposiciones." : "Actualiza o reinstala esa aplicación.", key: x.App);
            }
        });
        yield return R("app.overlays", "Superposiciones simultáneas", Category.Videojuegos, "Procesos", "Hay 3 o más programas con superposición en ejecución", c =>
        {
            var l = c.Need<ProcessGroup>().Where(g => Overlays.Contains(g.Name, StringComparer.OrdinalIgnoreCase)).ToList(); if (l.Count >= 3) c.Say(FindingState.Opportunity, "Hay varias superposiciones posibles a la vez", string.Join(", ", l.Select(g => $"{g.Name} ({SystemRules.Mb(g.WorkingSetBytes)})")) + ". Varias capas sobre un juego pueden causar tirones o cierres.", "Deja activa solo la que uses.");
        });
        yield return R("app.launchers", "Lanzadores abiertos × RAM", Category.Videojuegos, "Procesos", "Los lanzadores de juegos usan más de 500 MB", c =>
        {
            var l = c.Need<ProcessGroup>().Where(g => Launchers.Contains(g.Name, StringComparer.OrdinalIgnoreCase)).ToList(); var ram = l.Sum(g => g.WorkingSetBytes); if (ram > 500L << 20) c.Say(FindingState.Opportunity, $"Los lanzadores de juegos usan {SystemRules.Mb(ram)}", string.Join(", ", l.Select(g => $"{g.Name} ({SystemRules.Mb(g.WorkingSetBytes)})")) + ".", "Cierra los que no pertenezcan al juego que vas a abrir.");
        });
        yield return R("app.tuners", "Otros optimizadores instalados", Category.Aplicaciones, "Registro Uninstall", "Hay otro programa que modifica Windows para optimizarlo", c =>
        {
            var l = c.Need<InstalledApp>().Where(a => Tuners.Any(t => a.Name.StartsWith(t, StringComparison.OrdinalIgnoreCase))).ToList(); if (l.Count > 0) c.Say(FindingState.Improvable, "Hay otros programas de optimización", string.Join(", ", l.Select(a => a.Name)) + ". Pueden deshacer cambios o aplicar ajustes sin explicarlos.", "Usa solo uno para saber quién cambió qué.");
        });
    }

    private static OptimizationDefinition Task(TaskInfo t, string kind, string name, string reason, string benefit, string risks, RiskLevel risk) => new()
    {
        Id = $"task.{kind}.{t.Path.ToLowerInvariant()}", Name = name, Category = Category.Procesos, Description = $"Desactiva la tarea {t.Path}. No la borra.", Reason = reason, Benefit = benefit, Risks = risks, Risk = risk, Compatibility = "Windows 10 y 11",
        RequiresAdmin = t.Highest, Requirements = t.Highest ? "Administrador: la tarea usa privilegios máximos" : "Ninguno, salvo que la creara un administrador", ApplyMethod = "Programador de tareas (IRegisteredTask.Enabled).", Documentation = "https://learn.microsoft.com/windows/win32/api/taskschd/nf-taskschd-iregisteredtask-put_enabled"
    };
}

using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Upo.Core;
using Upo.Windows;

namespace Upo.Diagnostics.Modules;

public sealed class ProcessModule : IScanModule
{
    public string Id => "processes"; public string Name => "Procesos"; public Category Category => Category.Procesos;
    public void Scan(ModuleResult r, AuditData data, CancellationToken ct) => r.Try("Procesos", () =>
    {
        var list = Processes.Measure(TimeSpan.FromSeconds(3), out var denied, ct);
        data.Set<ProcessInfo>(list);
        var groups = list.GroupBy(p => p.Name).Select(g => new ProcessGroup(g.Key, g.Count(), g.Sum(p => p.WorkingSet), g.Sum(p => p.Cpu), g.Select(p => p.Company).FirstOrDefault(c => c is not null))).OrderByDescending(g => g.WorkingSetBytes).ToList();
        data.Set<ProcessGroup>(groups);
        r.Add("proc.count", "Procesos activos", list.Count, "API de procesos");
        foreach (var g in groups) r.Add("proc." + g.Name, g.Name, $"{g.WorkingSetBytes / 1048576:N0} MB en {g.Count} proceso(s), {g.CpuPercent:0.0} % CPU{(g.Publisher is null ? "" : ", " + g.Publisher)}", "Conjunto de trabajo (incluye memoria compartida) y muestra de 3 s");
        if (denied > 0) r.Gap("CPU de procesos protegidos", $"Windows no permite leer {denied} procesos sin permisos adicionales.");
    });
}

internal static class Processes
{
    public static List<ProcessInfo> Measure(TimeSpan window, out int denied, CancellationToken ct)
    {
        var first = Cpu(out _); var t = Stopwatch.StartNew(); ct.WaitHandle.WaitOne(window); ct.ThrowIfCancellationRequested();
        var second = Cpu(out denied); var ms = t.Elapsed.TotalMilliseconds * Environment.ProcessorCount; var company = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase); var list = new List<ProcessInfo>();
        foreach (var p in Process.GetProcesses())
            using (p)
            {
                if (p.Id == 0) continue;
                try
                {
                    string? path = null; try { path = p.MainModule?.FileName; } catch (System.ComponentModel.Win32Exception) { }
                    if (path is not null && !company.ContainsKey(path)) company[path] = Files.Company(path);
                    var cpu = first.TryGetValue(p.Id, out var a) && second.TryGetValue(p.Id, out var b) && b >= a ? 100 * (b - a).TotalMilliseconds / ms : 0;
                    list.Add(new(p.Id, p.ProcessName, path, path is null ? null : company[path], p.WorkingSet64, cpu, p.HandleCount, p.Threads.Count));
                }
                catch (InvalidOperationException) { } // terminó durante la lectura
            }
        return list;
    }
    private static Dictionary<int, TimeSpan> Cpu(out int denied)
    {
        var d = new Dictionary<int, TimeSpan>(); denied = 0;
        foreach (var p in Process.GetProcesses()) using (p) try { d[p.Id] = p.TotalProcessorTime; } catch (System.ComponentModel.Win32Exception) { denied++; } catch (InvalidOperationException) { }
        return d;
    }
}

/// <summary>Medición prolongada, solo en el análisis especializado. Observa la carga existente; no genera estrés.</summary>
/// <summary>Observa el equipo sin generar carga. Cuanto más dura, más fiable es: solo la larga puede ver fugas de memoria.</summary>
public sealed class SamplingModule(int seconds = 60) : IScanModule
{
    public const int Step = 5; public const int Long = 300;
    public string Id => "sampling"; public string Name => $"Medición sostenida ({seconds} s)"; public Category Category => Category.Cpu; public TimeSpan Timeout => TimeSpan.FromSeconds(seconds * 2);
    private static double Median(List<double> l) => l.Order().ElementAt(l.Count / 2);
    public void Scan(ModuleResult r, AuditData data, CancellationToken ct)
    {
        var samples = Math.Max(2, seconds / Step); var sampler = new Native.CpuSampler(); var note = $"{samples} muestras en {seconds} s";
        List<double> cpu = [], free = [], reads = [], dpc = [], queue = [], freq = [], gpu = []; var disks = new Dictionary<string, List<double>>(); var grow = new Dictionary<int, List<long>>();
        void Keep(List<double> l, double? v) { if (v is { } x) l.Add(x); }
        // Una consulta que falla en una muestra no invalida las demás: el dato queda sin publicar si no hubo ninguna.
        void Ask(string query, Action<Dictionary<string, object?>> each) { try { foreach (var x in Wmi.Query(query, ct: ct)) each(x); } catch (Exception e) when (e is System.Management.ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException) { } }
        r.Try("Carga sostenida", () =>
        {
            var procs = Processes.Measure(TimeSpan.FromMilliseconds(100), out _, ct).ToDictionary(p => p.Pid); var start = Stopwatch.StartNew(); var a = Process.GetProcesses().ToDictionary(p => p.Id, p => { using (p) try { return p.TotalProcessorTime; } catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return TimeSpan.MinValue; } });
            for (var i = 0; i < samples; i++)
            {
                ct.WaitHandle.WaitOne(TimeSpan.FromSeconds(Math.Max(0, (i + 1) * Step - start.Elapsed.TotalSeconds))); ct.ThrowIfCancellationRequested(); cpu.Add(sampler.Next()); free.Add(Native.Memory().AvailPhys / 1073741824.0);
                Ask("SELECT Name,PercentIdleTime FROM Win32_PerfFormattedData_PerfDisk_PhysicalDisk WHERE Name<>'_Total'", d => (disks.TryGetValue(d.Str("Name"), out var l) ? l : disks[d.Str("Name")] = []).Add(100 - Math.Min(100, d.Num("PercentIdleTime") ?? 100)));
                Ask("SELECT PageReadsPersec FROM Win32_PerfFormattedData_PerfOS_Memory", d => Keep(reads, d.Num("PageReadsPersec")));
                Ask("SELECT ProcessorQueueLength FROM Win32_PerfFormattedData_PerfOS_System", d => Keep(queue, d.Num("ProcessorQueueLength")));
                Ask("SELECT PercentDPCTime,PercentInterruptTime,PercentProcessorPerformance FROM Win32_PerfFormattedData_Counters_ProcessorInformation WHERE Name='_Total'", d => { Keep(dpc, d.Num("PercentDPCTime") + d.Num("PercentInterruptTime")); Keep(freq, d.Num("PercentProcessorPerformance")); });
                if (i % 6 == 0 || i == samples - 1) foreach (var p in Process.GetProcesses()) using (p) try { if (p.Id > 4) (grow.TryGetValue(p.Id, out var l) ? l : grow[p.Id] = []).Add(p.PrivateMemorySize64); } catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            }
            var ms = start.Elapsed.TotalMilliseconds * Environment.ProcessorCount; var top = new List<SustainedLoad>(); var leaks = new List<MemoryGrowth>();
            foreach (var p in Process.GetProcesses()) using (p) try
            {
                if (p.Id != 0 && a.TryGetValue(p.Id, out var o) && o != TimeSpan.MinValue && p.TotalProcessorTime >= o) top.Add(new(p.ProcessName, procs.GetValueOrDefault(p.Id)?.Company, 100 * (p.TotalProcessorTime - o).TotalMilliseconds / ms));
                if (a.ContainsKey(p.Id) && grow.TryGetValue(p.Id, out var g) && g.Count >= 6 && g.Zip(g.Skip(1)).All(x => x.Second > x.First)) leaks.Add(new(p.ProcessName, g[0], g[^1], seconds));
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            data.Set<SustainedLoad>(top.GroupBy(x => x.Name).Select(g => new SustainedLoad(g.Key, g.First().Company, g.Sum(x => x.Cpu))).OrderByDescending(x => x.Cpu).ToList());
            data.Set<DiskLoad>(disks.Select(d => new DiskLoad(d.Key, Median(d.Value))).ToList());
            if (seconds >= Long) data.Set<MemoryGrowth>(leaks);
            r.Add("sample.seconds", "Duración de la medición", seconds, "Reloj del sistema", "s"); r.Add("sample.cpu", "CPU media", cpu.Average(), "GetSystemTimes, " + note, "%"); r.Add("sample.cpu.max", "CPU máxima", cpu.Max(), "GetSystemTimes, " + note, "%"); r.Add("sample.ram.min", "RAM libre mínima", free.Min(), "GlobalMemoryStatusEx, " + note, "GB");
            foreach (var d in disks) r.Add("sample.disk." + d.Key, $"Ocupación mediana del disco {d.Key}", Median(d.Value), "Contador PhysicalDisk, " + note, "%");
            foreach (var (key, label, l, unit) in new[] { ("sample.reads", "Lecturas de disco por falta de RAM (mediana)", reads, "/s"), ("sample.dpc", "CPU en controladores: DPC e interrupciones (mediana)", dpc, "%"), ("sample.queue", "Hilos esperando procesador (mediana)", queue, "hilos"), ("sample.freq", "Rendimiento respecto a la frecuencia base (mediana)", freq, "%") }) if (l.Count > 0) r.Add(key, label, Median(l), "Contadores de rendimiento, " + note, unit); else r.Gap(label, "Windows no publicó el contador.");
        });
    }
}

public sealed class ServicesModule : IScanModule
{
    public string Id => "services"; public string Name => "Servicios"; public Category Category => Category.Servicios;
    public void Scan(ModuleResult r, AuditData data, CancellationToken ct) => r.Try("Servicios", () =>
    {
        const string s = "CIM Win32_Service";
        var all = Wmi.Query("SELECT Name,DisplayName,State,StartMode,PathName,ExitCode,ProcessId FROM Win32_Service", ct: ct).Select(x => { var e = Files.Executable(x.Str("PathName")); return new ServiceInfo(x.Str("Name"), x.Str("DisplayName"), x.Str("State"), x.Str("StartMode"), e, x.Str("PathName"), Files.Company(e), (int)(x.Num("ProcessId") ?? 0), x.Num("ExitCode") ?? 0); }).ToList();
        data.Set<ServiceInfo>(all);
        r.Add("svc.total", "Servicios instalados", all.Count, s); r.Add("svc.running", "En ejecución", all.Count(x => x.State == "Running"), s); r.Add("svc.auto", "Inicio automático", all.Count(x => x.StartMode == "Auto"), s);
        foreach (var x in all) r.Add("svc." + x.Name, x.Display, $"{(x.State == "Running" ? "En ejecución" : "Detenido")}, inicio {x.StartMode switch { "Auto" => "automático", "Manual" => "manual", "Disabled" => "deshabilitado", var m => m }}{(x.Company is null ? "" : ", " + x.Company)}", s);
        r.Report("svc.sysmain", FindingState.DoNotModify, "No desactivar SysMain", "Microsoft lo clasifica como servicio que no debe desactivarse.", null, "https://learn.microsoft.com/windows/iot/iot-enterprise/optimize/services");
    });
}

public sealed class TasksModule : IScanModule
{
    public string Id => "tasks"; public string Name => "Tareas programadas"; public Category Category => Category.Procesos;
    public void Scan(ModuleResult r, AuditData data, CancellationToken ct) => r.Try("Tareas programadas", () =>
    {
        var t = Tasks.All(ct); data.Set<TaskInfo>(t);
        r.Add("tasks.total", "Tareas visibles", t.Count, "Programador de tareas (COM)"); r.Add("tasks.disabled", "Desactivadas", t.Count(x => !x.Enabled), "Programador de tareas (COM)");
        foreach (var x in t) r.Add("tasks." + x.Path, x.Path, $"{(x.Enabled ? "Activada" : "Desactivada")}{(x.Triggers.Count > 0 ? ", " + string.Join(", ", x.Triggers) : "")}", "Programador de tareas (COM)");
        if (!Native.IsElevated()) r.Gap("Tareas de otros usuarios y del sistema", "Sin permisos de administrador algunas no son visibles.");
    });
}

public sealed class StartupModule : IScanModule
{
    public string Id => "startup"; public string Name => "Aplicaciones de inicio"; public Category Category => Category.Aplicaciones;
    public void Scan(ModuleResult r, AuditData data, CancellationToken ct)
    {
        var list = new List<StartupEntry>(); var ok = true; var h = new RegistryHandler();
        void Guard(string what, Action a) { var n = r.Gaps.Count; r.Try(what, a); ok &= r.Gaps.Count == n; }
        void Add(string name, string cmd, string? exe, string hive, string bucket, string origin)
        {
            var addr = $@"{hive}\{RegistryHandler.ApprovedRoot}{bucket}|{name}";
            var v = h.Read(addr);
            // Primer byte par = activado. Sin entrada = activado.
            var enabled = v.Kind != ValueKind.Binary || v.Data is not { Length: >= 2 } || (Convert.ToByte(v.Data[..2], 16) & 1) == 0;
            list.Add(new(name, cmd, exe, Files.Company(exe), addr, enabled, hive == "HKLM", origin));
        }
        foreach (var (hive, root, path, bucket) in new[] {
            ("HKCU", RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", "Run"),
            ("HKLM", RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "Run"),
            ("HKLM", RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "Run32") })
            Guard($"{hive} {bucket}", () =>
            {
                using var b = RegistryKey.OpenBaseKey(root, RegistryView.Registry64); using var k = b.OpenSubKey(path);
                foreach (var n in k?.GetValueNames() ?? []) if (n != "" && k!.GetValue(n)?.ToString() is { } c) Add(n, c, Files.Executable(c), hive, bucket, "Registro Run");
            });
        foreach (var (hive, f) in new[] { ("HKCU", Environment.SpecialFolder.Startup), ("HKLM", Environment.SpecialFolder.CommonStartup) })
            Guard("Carpeta de inicio " + hive, () =>
            {
                var dir = Environment.GetFolderPath(f);
                if (Directory.Exists(dir)) foreach (var p in Directory.EnumerateFiles(dir).Where(p => !p.EndsWith("desktop.ini", StringComparison.OrdinalIgnoreCase))) Add(Path.GetFileName(p), p, p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? p : null, hive, "StartupFolder", "Carpeta de inicio");
            });
        if (ok || list.Count > 0) data.Set<StartupEntry>(list);
        r.Add("startup.total", "Entradas de inicio", list.Count, "Registro Run y carpetas de inicio");
        r.Add("startup.enabled", "Activadas", list.Count(e => e.Enabled), "Registro StartupApproved");
        foreach (var (e, i) in list.Select((e, i) => (e, i))) r.Add($"startup.{i}", e.Name, $"{(e.Enabled ? "Activada" : "Desactivada")}, {e.Publisher ?? "editor no identificado"}", e.Origin);
        r.Try("Inicio de aplicaciones de Microsoft Store", () =>
        {
            const string root = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData"; var store = new List<StoreStartup>();
            using var k = Registry.CurrentUser.OpenSubKey(root);
            foreach (var pkg in k?.GetSubKeyNames() ?? [])
            {
                using var p = k!.OpenSubKey(pkg);
                foreach (var task in p?.GetSubKeyNames() ?? []) { using var x = p!.OpenSubKey(task); if (x?.GetValue("State") is int st && x.GetValueNames().Length > 0) store.Add(new(pkg.Split('_')[0], task, st, $@"HKCU\{root}\{pkg}\{task}|State")); }
            }
            data.Set<StoreStartup>(store);
            foreach (var x in store) r.Add("startup.store." + x.Package + x.TaskId, x.Package, x.State switch { 0 => "Desactivada", 1 => "Desactivada por el usuario", 2 => "Activada", 3 => "Desactivada por directiva", 4 => "Activada por directiva", _ => $"Estado {x.State}" }, "Registro SystemAppData");
        });
    }
}

public sealed class AppsModule : IScanModule
{
    public string Id => "apps"; public string Name => "Aplicaciones instaladas"; public Category Category => Category.Aplicaciones;
    public void Scan(ModuleResult r, AuditData data, CancellationToken ct)
    {
        r.Try("Programas tradicionales", () =>
        {
            var set = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); var apps = new List<InstalledApp>();
            foreach (var (h, v) in new[] { (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32), (RegistryHive.CurrentUser, RegistryView.Registry64) })
            {
                using var b = RegistryKey.OpenBaseKey(h, v); using var k = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                foreach (var n in k?.GetSubKeyNames() ?? [])
                {
                    using var s = k!.OpenSubKey(n);
                    if (s?.GetValue("DisplayName") is string d && d.Trim() != "" && s.GetValue("SystemComponent") as int? != 1 && apps.All(a => a.Name != d.Trim())) apps.Add(new(d.Trim(), s.GetValue("Publisher") as string, s.GetValue("DisplayVersion")?.ToString(), s.GetValue("InstallLocation") as string));
                    if (s?.GetValue("DisplayName") is string d2 && d2.Trim() != "" && s.GetValue("SystemComponent") as int? != 1) set[d2.Trim()] = $"{s.GetValue("DisplayVersion")} {s.GetValue("Publisher")}".Trim();
                }
            }
            data.Set<InstalledApp>(apps);
            r.Add("apps.classic", "Programas tradicionales", set.Count, "Registro Uninstall");
            foreach (var (n, d) in set.OrderBy(x => x.Key)) r.Add("apps." + n, n, d == "" ? "Sin versión ni editor" : d, "Registro Uninstall");
        });
        r.Try("Aplicaciones de Microsoft Store", () =>
        {
            var pk = new global::Windows.Management.Deployment.PackageManager().FindPackagesForUser("").Where(p => !p.IsFramework && !p.IsResourcePackage).ToList();
            r.Add("apps.store", "Aplicaciones empaquetadas", pk.Count, "PackageManager (WinRT)");
            r.Add("apps.store.user", "No pertenecientes al sistema", pk.Count(p => p.SignatureKind != global::Windows.ApplicationModel.PackageSignatureKind.System), "PackageManager (WinRT)");
        });
    }
}

public sealed class GamingModule : IScanModule
{
    public string Id => "gaming"; public string Name => "Configuración de juegos"; public Category Category => Category.Videojuegos;
    public void Scan(ModuleResult r, AuditData data, CancellationToken ct)
    {
        r.Try("Modo de juego", () => { var v = Reg.Int(RegistryHive.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled"); r.Add("gaming.mode", "Modo de juego", v is null ? "Valor predeterminado de Windows" : v != 0 ? "Activado" : "Desactivado", "Registro GameBar"); });
        r.Try("Grabación en segundo plano", () =>
        {
            var v = Reg.Int(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "HistoricalCaptureEnabled");
            r.Add("gaming.dvr", "Valor HistoricalCaptureEnabled", v?.ToString() ?? "No definido", "Registro GameDVR");
            if (v == 1) r.Report("gaming.dvr.check", FindingState.Improvable, "Comprueba la grabación en segundo plano", "Parece activa. Grabar continuamente consume GPU y disco. Las fuentes discrepan sobre este valor, así que no se modifica automáticamente.", "Revísalo en Configuración > Juegos > Capturas.");
        });
        r.Try("Programación de GPU por hardware", () =>
        {
            var v = Reg.Int(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode");
            r.Add("gaming.hags", "Programación de GPU por hardware (valor)", v switch { 2 => "Activada", 1 => "Desactivada", null => "Predeterminada", _ => v.ToString() }, "Registro GraphicsDrivers");
using var gpu = GpuSensor.Open(); if (gpu?.Scheduling() is not { } h) { r.Gap("Compatibilidad con la programación por hardware", "El controlador no la informa."); return; }
            r.Add("gaming.hags.supported", "La gráfica admite programación por hardware", h.Supported, "D3DKMTQueryAdapterInfo"); r.Add("gaming.hags.enabled", "Programación por hardware en uso", h.Enabled, "D3DKMTQueryAdapterInfo");
        });
        r.Try("Optimización de juegos en ventana", () => r.Add("gaming.directx", "Ajustes globales DirectX", Reg.Value(RegistryHive.CurrentUser, @"Software\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings") ?? "No definidos", "Registro UserGpuPreferences"));
    }
}

public sealed partial class GamesModule : IScanModule
{
    public string Id => "games"; public string Name => "Videojuegos instalados"; public Category Category => Category.Videojuegos;
    [GeneratedRegex("\"(?<k>[^\"]+)\"\\s+\"(?<v>[^\"]*)\"")] private static partial Regex Pair();

    public static Dictionary<string, List<string>> ParseVdf(string text)
    {
        var d = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Pair().Matches(text)) (d.TryGetValue(m.Groups["k"].Value, out var l) ? l : d[m.Groups["k"].Value] = []).Add(m.Groups["v"].Value.Replace(@"\\", @"\"));
        return d;
    }

    public void Scan(ModuleResult r, AuditData data, CancellationToken ct)
    {
        var games = new List<GameInfo>();
        r.Try("Steam", () =>
        {
            if (Reg.Value(RegistryHive.CurrentUser, @"Software\Valve\Steam", "SteamPath") is not string steam) { r.Add("games.steam", "Steam", "No instalado", "Registro Steam"); return; }
            var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            var libs = File.Exists(vdf) ? ParseVdf(File.ReadAllText(vdf)).GetValueOrDefault("path") ?? [] : [];
            foreach (var lib in libs.Append(steam).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var apps = Path.Combine(lib, "steamapps"); if (!Directory.Exists(apps)) continue;
                foreach (var f in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
                {
                    ct.ThrowIfCancellationRequested();
                    var m = ParseVdf(File.ReadAllText(f)); string? V(string k) => m.GetValueOrDefault(k)?.FirstOrDefault();
                    if (V("name") is not { } name || V("installdir") is not { } dir || V("appid") == "228980") continue;
                    var folder = Path.Combine(apps, "common", dir);
                    if (Directory.Exists(folder)) games.Add(new(name, "Steam", folder, long.TryParse(V("SizeOnDisk"), out var s) ? s : null, null) { StoreId = V("appid") });
                }
            }
        });
        r.Try("Epic Games", () =>
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");
            if (!Directory.Exists(dir)) { r.Add("games.epic", "Epic Games", "Sin manifiestos", "Carpeta de manifiestos"); return; }
            foreach (var f in Directory.EnumerateFiles(dir, "*.item"))
            {
                using var j = JsonDocument.Parse(File.ReadAllText(f)); var e = j.RootElement; string? S(string k) => e.TryGetProperty(k, out var v) ? v.GetString() : null;
                if (e.TryGetProperty("AppCategories", out var cat) && cat.ValueKind == JsonValueKind.Array && !cat.EnumerateArray().Any(x => x.GetString() == "games")) continue; // complementos y herramientas
                if (S("InstallLocation") is not { } loc || !Directory.Exists(loc)) continue;
                var exe = S("LaunchExecutable") is { Length: > 0 } x ? Path.GetFullPath(Path.Combine(loc, x)) : null;
                games.Add(new(S("DisplayName") ?? Path.GetFileName(loc), "Epic Games", loc, e.TryGetProperty("InstallSize", out var z) && z.TryGetInt64(out var n) ? n : null, exe is not null && File.Exists(exe) ? exe : null));
            }
        });
        r.Try("GOG", () =>
        {
            using var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32); using var k = b.OpenSubKey(@"SOFTWARE\GOG.com\Games");
            foreach (var n in k?.GetSubKeyNames() ?? []) { using var g = k!.OpenSubKey(n); if (g?.GetValue("path") is string p && Directory.Exists(p)) games.Add(new(g.GetValue("gameName") as string ?? n, "GOG", p, null, g.GetValue("exe") is string x && File.Exists(x) ? x : null)); }
        });
        r.Try("Xbox", () =>
        {
            foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
            {
                var root = Path.Combine(d.Name, "XboxGames"); if (!Directory.Exists(root)) continue;
                foreach (var g in Directory.EnumerateDirectories(root))
                {
                    var content = Path.Combine(g, "Content"); if (!File.Exists(Path.Combine(content, "MicrosoftGame.config"))) continue;
                    if (!Path.GetFileName(g).Equals("GameSave", StringComparison.OrdinalIgnoreCase)) games.Add(new(Path.GetFileName(g), "Xbox", content, null, null));
                }
            }
        });
        r.Try("EA, Ubisoft y otras tiendas", () =>
        {
            using var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
            void Sub(string path, string value, string platform)
            {
                using var k = b.OpenSubKey(path);
                foreach (var n in k?.GetSubKeyNames() ?? []) { using var g = k!.OpenSubKey(n); if (g?.GetValue(value) is string p && p.Trim('"') is { Length: > 3 } folder && Directory.Exists(folder)) { folder = Path.TrimEndingDirectorySeparator(folder.Replace('/', '\\')); games.Add(new(g.GetValue("DisplayName") as string ?? Path.GetFileName(folder), platform, folder, null, null)); } }
            }
            Sub(@"SOFTWARE\EA Games", "Install Dir", "EA"); Sub(@"SOFTWARE\Origin Games", "Install Dir", "EA"); Sub(@"SOFTWARE\Ubisoft\Launcher\Installs", "InstallDir", "Ubisoft"); Sub(@"SOFTWARE\Rockstar Games", "InstallFolder", "Rockstar");
            // Battle.net y Riot no publican un manifiesto: se reconocen por su orden de desinstalación.
            foreach (var (h, v) in new[] { (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32), (RegistryHive.CurrentUser, RegistryView.Registry64) })
            {
                using var root = RegistryKey.OpenBaseKey(h, v); using var k = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                foreach (var n in k?.GetSubKeyNames() ?? [])
                {
                    using var g = k!.OpenSubKey(n); var cmd = g?.GetValue("UninstallString") as string ?? ""; var name = g?.GetValue("DisplayName") as string;
                    var platform = cmd.Contains(@"Battle.net\Agent", StringComparison.OrdinalIgnoreCase) ? "Battle.net" : cmd.Contains("RiotClientServices", StringComparison.OrdinalIgnoreCase) ? "Riot" : null;
                    if (platform is null || name is null or "Battle.net" or "Riot Client" || g!.GetValue("InstallLocation") is not string loc || !Directory.Exists(loc)) continue;
                    games.Add(new(name, platform, Path.TrimEndingDirectorySeparator(loc.Replace('/', '\\')), null, null));
                }
            }
        });
        games.RemoveAll(g => g.Platform is "Rockstar" or "Riot" or "Battle.net" or "EA" or "Ubisoft" && g.Name.Trim() is "Launcher" or "Social Club" or "Rockstar Games Launcher" or "Rockstar Games Social Club" or "Riot Client" or "EA app" or "Ubisoft Connect"); // tiendas, no juegos
        games = games.GroupBy(g => Path.TrimEndingDirectorySeparator(Path.GetFullPath(g.Folder)), StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList(); // un juego de EA o Ubisoft comprado en Steam aparece dos veces
        data.Set<GameInfo>(games);
        r.Add("games.count", "Juegos detectados", games.Count, "Manifiestos y registro de las tiendas");
        foreach (var (g, i) in games.Select((g, i) => (g, i))) r.Add($"games.{i}", g.Name, $"{g.Platform}{(g.SizeBytes is { } s ? $", {Files.Gb(s)} GB" : "")}, {g.Folder}", "Manifiesto de " + g.Platform);
    }
}

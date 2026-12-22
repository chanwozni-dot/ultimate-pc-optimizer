using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Upo.Core;

namespace Upo.Windows;

public sealed record BackgroundApp(string Name, string Path, string? Company, long Bytes, IReadOnlyList<int> Pids);
public sealed record TurboOptions(IReadOnlyList<BackgroundApp> Close, bool ForceClose, bool Power, bool IntegratedGpu, bool Background, (int Width, int Height)? Resolution, IReadOnlyList<string> GameFolders);
public sealed record ThrottledProcess(int Pid, long Started, int Priority);
/// <summary>Lo necesario para volver atrás. Se guarda en disco antes de cada cambio.</summary>
public sealed record TurboState(DateTimeOffset At, Guid? Scheme, Guid? SchemeSet, Guid? Overlay, Guid? OverlaySet, bool Display, List<ThrottledProcess> Processes);

/// <summary>
/// Modo máximo rendimiento: cambios temporales en todo el equipo mientras se juega. No toca seguridad, servicios ni archivos.
/// </summary>
public sealed partial class Turbo(string statePath)
{
    public static string DefaultPath => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UltimatePcOptimizer", "modo-rendimiento.json");
    private static readonly Guid HighPerformance = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"), Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e"), BestOverlay = new("ded574b5-45a0-4f42-8737-46345c09c238");
    // Voz, grabación y mandos: frenarlos se notaría durante la partida. Las tiendas mantienen abiertos los juegos.
    private static readonly HashSet<string> Keep = new(StringComparer.OrdinalIgnoreCase) { "Discord", "ts3client_win64", "TeamSpeak", "obs64", "obs32", "Medal", "DS4Windows", "steam", "steamwebhelper", "gameoverlayui", "gameoverlayui64", "EpicGamesLauncher", "EpicWebHelper", "EADesktop", "EABackgroundService", "UbisoftConnect", "upc", "UplayWebCore", "GalaxyClient", "Battle.net", "Agent", "RiotClientServices", "Playnite.DesktopApp", "Playnite.FullscreenApp" };
    private readonly Lock _lock = new();
    private TurboState? _state;
    private IReadOnlyList<string> _games = [];
    private readonly Dictionary<(int, string), bool> _isGame = [];
    public bool Active => _state is not null;
    /// <summary>true cuando ya se vio un juego en marcha durante esta sesión.</summary>
    public bool GameSeen { get; private set; }

    // ---- Programas de fondo ----
    private static bool Under(string path, string folder) => path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
    private static bool Eligible(string name, string path, string? company, IReadOnlyList<string> games) => !Keep.Contains(name) && !Under(path, Environment.GetFolderPath(Environment.SpecialFolder.Windows)) && !Vendors.IsProtected(name, path, company) && !Vendors.IsUpdater(name) && !games.Any(g => Under(path, g)) && !path.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
    private static string? PathOf(Process p) { try { return p.MainModule?.FileName; } catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException) { return null; } }

    /// <summary>Programas de esta sesión que se pueden cerrar o frenar, del que más memoria usa al que menos.</summary>
    public static IReadOnlyList<BackgroundApp> Apps(IReadOnlyList<string> games)
    {
        using var me = Process.GetCurrentProcess(); var found = new List<(string Name, string Path, int Pid, long Bytes)>();
        foreach (var p in Process.GetProcesses()) using (p) { try { if (p.SessionId == me.SessionId && p.Id != me.Id && PathOf(p) is { } path) found.Add((p.ProcessName, path, p.Id, p.PrivateMemorySize64)); } catch (Exception e) when (e is InvalidOperationException or Win32Exception) { } }
        return found.GroupBy(x => x.Path, StringComparer.OrdinalIgnoreCase).Select(g => new BackgroundApp(g.First().Name, g.Key, Images.Company(g.Key), g.Sum(x => x.Bytes), g.Select(x => x.Pid).ToList())).Where(a => Eligible(a.Name, a.Path, a.Company, games)).OrderByDescending(a => a.Bytes).ToList();
    }
    /// <summary>Pide el cierre normal, como la X de la ventana. Solo fuerza si se indicó; entonces se pierde lo no guardado.</summary>
    public static IReadOnlyList<string> Close(IReadOnlyList<BackgroundApp> apps, bool force)
    {
        var open = new List<(Process P, string Name)>();
        foreach (var a in apps) foreach (var id in a.Pids) { try { var p = Process.GetProcessById(id); if (string.Equals(PathOf(p), a.Path, StringComparison.OrdinalIgnoreCase)) open.Add((p, a.Name)); else p.Dispose(); } catch (ArgumentException) { } }
        bool Alive(Process p) { try { return !p.HasExited; } catch (Win32Exception) { return true; } }
        try
        {
            var asked = new List<Process>(); foreach (var (p, _) in open) { try { if (p.CloseMainWindow()) asked.Add(p); } catch (InvalidOperationException) { } }
            var clock = Stopwatch.StartNew(); while (clock.Elapsed.TotalSeconds < 8 && asked.Any(Alive)) Thread.Sleep(250);
            if (force) { foreach (var (p, _) in open.Where(x => Alive(x.P))) { try { p.Kill(); } catch (Exception e) when (e is InvalidOperationException or Win32Exception) { } } Thread.Sleep(700); }
            return open.Where(x => Alive(x.P)).Select(x => x.Name).Distinct().ToList();
        }
        finally { foreach (var (p, _) in open) p.Dispose(); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Throttling { public uint Version, Control, State; }
    [LibraryImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetProcessInformation(nint process, int cls, in Throttling info, uint size);
    [LibraryImport("psapi.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool EmptyWorkingSet(nint process);
    /// <summary>EcoQoS: Windows ejecuta el proceso a baja frecuencia y en los núcleos eficientes, igual que el «modo de eficiencia» del Administrador de tareas.</summary>
    private static void Eco(Process p, bool on) => SetProcessInformation(p.Handle, 4, new Throttling { Version = 1, Control = on ? 1u : 0, State = on ? 1u : 0 }, 12);

    // ---- Energía y pantalla ----
    [LibraryImport("powrprof.dll")] private static partial uint PowerGetActualOverlayScheme(out Guid g);
    [LibraryImport("powrprof.dll")] private static partial uint PowerSetActiveOverlayScheme(Guid g);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Mode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device; public short Spec, Driver, Size, Extra; public int Fields, X, Y, Orientation, Fixed; public short Color, Duplex, YRes, TT, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form; public short LogPixels; public int Bits, Width, Height, Flags, Hz, A, B, C, D, E, F, G, H;
    }
#pragma warning disable SYSLIB1054 // estructuras con cadenas embebidas: requieren DllImport
    [DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", CharSet = CharSet.Unicode)] private static extern bool EnumModes(string? device, int i, ref Mode m);
    [DllImport("user32.dll", EntryPoint = "ChangeDisplaySettingsExW", CharSet = CharSet.Unicode)] private static extern int Change(string? device, ref Mode m, nint wnd, uint flags, nint p);
    [DllImport("user32.dll", EntryPoint = "ChangeDisplaySettingsExW", CharSet = CharSet.Unicode)] private static extern int Reset(string? device, nint m, nint wnd, uint flags, nint p);
#pragma warning restore SYSLIB1054
    private static Mode New() => new() { Size = (short)Marshal.SizeOf<Mode>() };
    private static List<Mode> Modes() { var l = new List<Mode>(); for (var i = 0; ; i++) { var m = New(); if (!EnumModes(null, i, ref m)) return l; l.Add(m); } }
    public static (int Width, int Height) Current() { var m = New(); return EnumModes(null, -1, ref m) ? (m.Width, m.Height) : throw new Win32Exception(); }
    /// <summary>Resoluciones menores que la actual, con la misma proporción, que la pantalla principal declara admitir.</summary>
    public static IReadOnlyList<(int Width, int Height)> LowerResolutions() { var c = Current(); return Modes().Select(m => (m.Width, m.Height)).Distinct().Where(m => m.Height >= 720 && m.Width < c.Width && Math.Abs((double)m.Width / m.Height - (double)c.Width / c.Height) < 0.02).OrderByDescending(m => m.Width).ToList(); }
    private static void SetResolution(int w, int h)
    {
        var now = New(); EnumModes(null, -1, ref now); var all = Modes().Where(m => m.Width == w && m.Height == h && m.Bits == now.Bits).ToList(); if (all.Count == 0) throw new InvalidOperationException("La pantalla no admite esa resolución.");
        var best = all.Where(m => m.Hz <= now.Hz).OrderByDescending(m => m.Hz).Concat(all.OrderBy(m => m.Hz)).First(); best.Fields = 0x40000 | 0x80000 | 0x100000 | 0x400000;
        if (Change(null, ref best, 0, 2, 0) != 0) throw new InvalidOperationException("Windows rechazó esa resolución.");
        // Temporal: no se guarda en el Registro, así que un reinicio también la deshace.
        if (Change(null, ref best, 0, 4, 0) != 0 || Current() != (w, h)) throw new InvalidOperationException("No se pudo cambiar la resolución.");
    }
    public static void ResetResolution() => _ = Reset(null, 0, 0, 0, 0);

    // ---- Sesión ----
    private void Save(TurboState s) { _state = s; Directory.CreateDirectory(System.IO.Path.GetDirectoryName(statePath)!); var t = statePath + ".tmp"; File.WriteAllText(t, JsonSerializer.Serialize(s)); File.Move(t, statePath, true); }

    /// <summary>Aplica cada parte por separado: si una falla, se informa y las demás siguen.</summary>
    public IReadOnlyList<string> Start(TurboOptions o)
    {
        lock (_lock)
        {
            if (Active) throw new InvalidOperationException("El modo ya está activo."); if (File.Exists(statePath)) RestoreCore();
            var log = new List<string>(); _games = o.GameFolders; GameSeen = false; _isGame.Clear(); Save(new(DateTimeOffset.Now, null, null, null, null, false, []));
            void Step(string name, Action run) { try { run(); } catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException or EntryPointNotFoundException) { log.Add($"{name}: no se pudo. {e.Message}"); } }
            var before = Native.Memory().AvailPhys;
            if (o.Close.Count > 0) Step("Cerrar programas", () => { var left = Close(o.Close, o.ForceClose); log.Add($"Programas cerrados: {o.Close.Count - o.Close.Count(a => left.Contains(a.Name))} de {o.Close.Count}." + (left.Count > 0 ? $" Siguen abiertos: {string.Join(", ", left)}." : "")); });
            if (o.Background) Step("Programas de fondo", () => { var n = Slow(true); log.Add($"{n} procesos de fondo pasaron a modo de eficiencia."); });
            if (o.Power) Step("Energía", () => log.Add(Boost(o.IntegratedGpu)));
            if (o.Resolution is { } r) Step("Resolución", () => { Save(_state! with { Display = true }); SetResolution(r.Width, r.Height); log.Add($"Pantalla a {r.Width} × {r.Height}."); });
            Thread.Sleep(500); var now = Native.Memory().AvailPhys; log.Insert(0, $"RAM libre: {before / 1073741824.0:0.0} GB → {now / 1073741824.0:0.0} GB.");
            return log;
        }
    }
    private string Boost(bool integrated)
    {
        var active = Native.ActiveScheme();
        // CPU y gráficos integrados comparten el límite de energía: forzar la CPU al máximo le quitaría margen a la gráfica.
        if (!integrated && active != HighPerformance && Native.Schemes().Contains(HighPerformance)) { Save(_state! with { Scheme = active, SchemeSet = HighPerformance }); Native.SetActiveScheme(HighPerformance); return Native.ActiveScheme() == HighPerformance ? "Plan de energía: Alto rendimiento." : throw new InvalidOperationException("Windows conservó otro plan."); }
        if (active == HighPerformance) return "El plan de energía ya era Alto rendimiento.";
        if (active != Balanced) { if (!Native.Schemes().Contains(Balanced)) return $"Se mantiene el plan «{Native.SchemeName(active)}»."; Save(_state! with { Scheme = active, SchemeSet = Balanced }); Native.SetActiveScheme(Balanced); }
        if (PowerGetActualOverlayScheme(out var o) != 0) return "Este Windows no permite cambiar el modo de energía."; if (o == BestOverlay) return "El modo de energía ya era Máximo rendimiento.";
        Save(_state! with { Overlay = o, OverlaySet = BestOverlay }); var code = PowerSetActiveOverlayScheme(BestOverlay); if (code != 0) throw new Win32Exception((int)code);
        return PowerGetActualOverlayScheme(out o) == 0 && o == BestOverlay ? "Modo de energía: Máximo rendimiento." : throw new InvalidOperationException("Windows conservó otro modo.");
    }
    private int Slow(bool trim)
    {
        var known = _state!.Processes.Select(p => p.Pid).ToHashSet(); var list = new List<ThrottledProcess>(_state.Processes); var pending = new List<int>();
        foreach (var id in Apps(_games).SelectMany(a => a.Pids).Where(i => !known.Contains(i))) { try { using var p = Process.GetProcessById(id); if (p.PriorityClass is not (ProcessPriorityClass.Normal or ProcessPriorityClass.AboveNormal)) continue; list.Add(new(id, p.StartTime.Ticks, (int)p.PriorityClass)); pending.Add(id); } catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { } }
        if (pending.Count == 0) return 0; Save(_state with { Processes = list }); var n = 0;
        foreach (var id in pending) { try { using var p = Process.GetProcessById(id); p.PriorityClass = ProcessPriorityClass.BelowNormal; Eco(p, true); if (trim) EmptyWorkingSet(p.Handle); n++; } catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { } }
        return n;
    }

    /// <summary>Se llama cada pocos segundos. Da prioridad al juego. Devuelve true si el juego que se vio ya se cerró.</summary>
    public bool Tick()
    {
        lock (_lock)
        {
            if (_state is null || _games.Count == 0) return false; var running = false;
            foreach (var p in Process.GetProcesses()) using (p)
            {
                if (p.Id <= 4) continue; var key = (p.Id, p.ProcessName); // la ruta de cada proceso se consulta una sola vez
                if (!_isGame.TryGetValue(key, out var game)) _isGame[key] = game = PathOf(p) is { } path && _games.Any(g => Under(path, g));
                if (!game) continue; running = true;
                try { if (p.WorkingSet64 > 300 << 20 && p.PriorityClass == ProcessPriorityClass.Normal && _state.Processes.All(x => x.Pid != p.Id)) { Save(_state with { Processes = [.. _state.Processes, new(p.Id, p.StartTime.Ticks, (int)ProcessPriorityClass.Normal)] }); p.PriorityClass = ProcessPriorityClass.AboveNormal; } } catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
            }
            if (running) GameSeen = true; return GameSeen && !running;
        }
    }

    /// <summary>true si quedó algo sin restaurar de una sesión anterior.</summary>
    public bool Pending => !Active && File.Exists(statePath);
    public IReadOnlyList<string> Stop() { lock (_lock) return RestoreCore(); }
    private List<string> RestoreCore()
    {
        var problems = new List<string>(); TurboState? s = _state;
        try { s ??= File.Exists(statePath) ? JsonSerializer.Deserialize<TurboState>(File.ReadAllText(statePath)) : null; } catch (Exception e) when (e is JsonException or IOException) { problems.Add("No se pudo leer el estado anterior: " + e.Message); }
        if (s is not null)
        {
            void Step(Action run) { try { run(); } catch (Exception e) when (e is Win32Exception or InvalidOperationException) { problems.Add(e.Message); } }
            if (s.Display) Step(ResetResolution);
            // Solo se deshace lo que sigue como lo dejó este modo: si alguien lo cambió después, se respeta.
            if (s.Overlay is { } o) Step(() => { if (PowerGetActualOverlayScheme(out var now) == 0 && now == s.OverlaySet && PowerSetActiveOverlayScheme(o) is not 0 and var c) throw new Win32Exception((int)c); });
            if (s.Scheme is { } g) Step(() => { if (Native.ActiveScheme() == s.SchemeSet) Native.SetActiveScheme(g); });
            foreach (var t in s.Processes) { try { using var p = Process.GetProcessById(t.Pid); if (p.StartTime.Ticks != t.Started) continue; Eco(p, false); p.PriorityClass = (ProcessPriorityClass)t.Priority; } catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { } }
        }
        if (problems.Count == 0) File.Delete(statePath);
        _state = null; return problems;
    }
}

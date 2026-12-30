using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Upo.Core;

namespace Upo.Windows;

/// <summary>Lo necesario para volver atrás. Se guarda en disco antes de cada cambio.</summary>
public sealed record SavingsState(DateTimeOffset At, List<ThrottledProcess> Processes);

/// <summary>
/// Vigilancia del modo Ahorro total: los programas de fondo pasan a modo de eficiencia, bajan de prioridad y sueltan la RAM que no usan.
/// El programa que está en primer plano no se toca. Al terminar se restaura la prioridad de todos.
/// </summary>
public sealed partial class Savings(string statePath)
{
    public static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UltimatePcOptimizer", "modo-ahorro.json");
    // Voz y grabación en tiempo real: frenarlos se notaría en una llamada o una partida.
    private static readonly HashSet<string> Keep = new(StringComparer.OrdinalIgnoreCase) { "Discord", "ts3client_win64", "TeamSpeak", "obs64", "obs32", "Medal", "DS4Windows" };
    private readonly Lock _lock = new();
    private SavingsState? _state;

    public bool Active => _state is not null;
    /// <summary>true si quedó algo sin restaurar de una sesión anterior.</summary>
    public bool Pending => !Active && File.Exists(statePath);

    [StructLayout(LayoutKind.Sequential)] private struct Throttling { public uint Version, Control, State; }
    [LibraryImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetProcessInformation(nint process, int cls, in Throttling info, uint size);
    [LibraryImport("psapi.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool EmptyWorkingSet(nint process);
    [LibraryImport("user32.dll")] private static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] private static partial uint GetWindowThreadProcessId(nint window, out uint pid);
    /// <summary>EcoQoS: Windows ejecuta el proceso a baja frecuencia y en los núcleos eficientes, igual que el «modo de eficiencia» del Administrador de tareas.</summary>
    private static void Eco(Process p, bool on) => SetProcessInformation(p.Handle, 4, new Throttling { Version = 1, Control = on ? 1u : 0, State = on ? 1u : 0 }, 12);
    private static int Foreground() { var w = GetForegroundWindow(); if (w == 0) return 0; GetWindowThreadProcessId(w, out var pid); return (int)pid; }

    private void Save(SavingsState s) { _state = s; Directory.CreateDirectory(Path.GetDirectoryName(statePath)!); var t = statePath + ".tmp"; File.WriteAllText(t, JsonSerializer.Serialize(s)); File.Move(t, statePath, true); }

    public IReadOnlyList<string> Start()
    {
        lock (_lock)
        {
            if (Active) throw new InvalidOperationException("El ahorro ya está activo.");
            if (File.Exists(statePath)) RestoreCore();
            var log = new List<string>(); Save(new(DateTimeOffset.Now, []));
            var before = Native.Memory().AvailPhys; var n = Apply(true); Thread.Sleep(400); var now = Native.Memory().AvailPhys;
            log.Add($"RAM libre: {before / 1073741824.0:0.0} GB → {now / 1073741824.0:0.0} GB. {n} procesos de fondo en modo de eficiencia.");
            return log;
        }
    }

    /// <summary>Se llama cada pocos segundos: frena a los programas nuevos que no estén en primer plano y vuelve a soltar su RAM.</summary>
    public void Tick() { lock (_lock) { if (_state is not null) Apply(true); } }

    /// <summary>Frena a los programas de fondo y suelta su RAM. Devuelve cuántos quedaron en modo de ahorro.</summary>
    private int Apply(bool trim)
    {
        var fg = Foreground();
        var list = new List<ThrottledProcess>(_state!.Processes);
        // El programa que pasa a primer plano recupera su velocidad.
        foreach (var t in list.Where(t => t.Pid == fg).ToList()) { Restore(t); list.Remove(t); }
        var known = list.Select(t => t.Pid).ToHashSet();
        foreach (var app in Turbo.Apps([]))
        {
            if (Keep.Contains(app.Name) || app.Pids.Contains(fg)) continue;
            foreach (var id in app.Pids)
            {
                if (!known.Add(id)) continue;
                try
                {
                    using var p = Process.GetProcessById(id);
                    if (p.PriorityClass is not (ProcessPriorityClass.Normal or ProcessPriorityClass.AboveNormal)) continue;
                    list.Add(new(id, p.StartTime.Ticks, (int)p.PriorityClass));
                }
                catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException) { }
            }
        }
        Save(_state with { Processes = list });
        var n = 0;
        foreach (var t in list)
        {
            try
            {
                using var p = Process.GetProcessById(t.Pid);
                if (p.StartTime.Ticks != t.Started) continue;
                if (p.PriorityClass is ProcessPriorityClass.Normal or ProcessPriorityClass.AboveNormal)
                {
                    try { p.PriorityClass = ProcessPriorityClass.BelowNormal; Eco(p, true); } catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
                }
                if (trim) EmptyWorkingSet(p.Handle);
                n++;
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { }
        }
        return n;
    }

    private static void Restore(ThrottledProcess t)
    {
        try
        {
            using var p = Process.GetProcessById(t.Pid);
            if (p.StartTime.Ticks != t.Started) return;
            Eco(p, false); p.PriorityClass = (ProcessPriorityClass)t.Priority;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { }
    }

    public IReadOnlyList<string> Stop() { lock (_lock) return RestoreCore(); }
    private List<string> RestoreCore()
    {
        var problems = new List<string>(); SavingsState? s = _state;
        try { s ??= File.Exists(statePath) ? JsonSerializer.Deserialize<SavingsState>(File.ReadAllText(statePath)) : null; } catch (Exception e) when (e is JsonException or IOException) { problems.Add("No se pudo leer el estado anterior: " + e.Message); }
        if (s is not null) foreach (var t in s.Processes) Restore(t);
        if (problems.Count == 0) File.Delete(statePath);
        _state = null; return problems;
    }
}

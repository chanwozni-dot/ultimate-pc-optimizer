namespace Upo.Core;

public enum AuditLevel { Quick, Deep, Specialized }
public enum SourceKind { WmiClass, PerformanceCounters, Registry, PowerSettings, EventChannels, EtwProviders, ScheduledTasks, Files, Modules, Packages }
/// <summary>Excluded = descubierta, pero no se lee por seguridad, privacidad o duplicidad. Deferred = reservada para un nivel superior.</summary>
public enum SourceState { Discovered, Analyzed, Truncated, Empty, RequiresAdmin, TimedOut, Failed, Excluded, Deferred }

public sealed class SourceInfo(SourceKind kind, string name, string area)
{
    public SourceKind Kind { get; } = kind;
    public string Name { get; } = name;
    public string Area { get; } = area;
    public string Id => $"{Area}:{Name}";
    public SourceState State { get; set; } = SourceState.Discovered;
    public string? Note { get; set; }
    /// <summary>Propiedades que la fuente declara (esquema), se lean o no.</summary>
    public int Properties { get; set; }
    /// <summary>Propiedades distintas que devolvieron al menos un valor.</summary>
    public int PropertiesRead { get; set; }
    public int Instances { get; set; }
    public int Collected { get; set; }
    public int Unique { get; set; }
    public int Duplicated { get; set; }
    public int Missing { get; set; }
    public int Redacted { get; set; }
    public int Failed { get; set; }
    public TimeSpan Duration { get; set; }
    public bool WasRead => State is SourceState.Analyzed or SourceState.Truncated or SourceState.Empty;
    /// <summary>Valores obtenidos respecto a los posibles.</summary>
    public double Coverage => Collected + Missing + Failed == 0 ? 0 : 100.0 * Collected / (Collected + Missing + Failed);
}

public sealed record Observation(string Source, string Instance, string Property, string Value);

/// <summary>Contadores separados: ninguno se obtiene sumando conceptos distintos.</summary>
public sealed record DiscoveryStats(int Discovered, int Analyzed, int Failed, int NeedAdmin, int Excluded, int Deferred, int PropertiesDiscovered, int PropertiesRead,
    int Instances, int Collected, int Unique, int Duplicated, int Missing, int Redacted, int FailedValues)
{
    public static DiscoveryStats From(IReadOnlyList<SourceInfo> s) => new(s.Count, s.Count(x => x.WasRead), s.Count(x => x.State is SourceState.Failed or SourceState.TimedOut), s.Count(x => x.State == SourceState.RequiresAdmin),
        s.Count(x => x.State == SourceState.Excluded), s.Count(x => x.State == SourceState.Deferred), s.Sum(x => x.Properties), s.Sum(x => x.PropertiesRead), s.Sum(x => x.Instances), s.Sum(x => x.Collected), s.Sum(x => x.Unique),
        s.Sum(x => x.Duplicated), s.Sum(x => x.Missing), s.Sum(x => x.Redacted), s.Sum(x => x.Failed));
}

public interface IObservationSink { void Write(IReadOnlyList<Observation> batch); }
public interface IObservationQuery
{
    IReadOnlyList<Observation> OfSource(string source, int limit = 500);
    IReadOnlyList<Observation> Search(string text, int limit = 500);
}

/// <summary>Recibe los valores de una fuente. El conector no decide qué es duplicado ni privado.</summary>
public interface IObservationWriter
{
    void Add(SourceInfo source, string instance, string property, object? value);
    /// <summary>true cuando se alcanzó el máximo por fuente.</summary>
    bool IsFull(SourceInfo source);
}
public interface ISourceConnector
{
    string Name { get; }
    /// <summary>Descubre fuentes sin leer sus datos.</summary>
    IEnumerable<SourceInfo> Discover(AuditLevel level, CancellationToken ct);
    void Read(SourceInfo source, IObservationWriter writer, AuditLevel level, CancellationToken ct);
}

// ---- Datos tipados para correlacionar ----
public sealed record ProcessInfo(int Pid, string Name, string? Path, string? Company, long WorkingSet, double Cpu, int Handles, int Threads);
public sealed record ServiceInfo(string Name, string Display, string State, string StartMode, string? Executable, string? RawPath, string? Company, int Pid, long ExitCode);
public sealed record TaskInfo(string Path, string Name, bool Enabled, IReadOnlyList<string> Triggers, string? Executable, string? RawCommand, bool ExecutableExists, string? Company, string? Author, int LastResult, bool Highest);
public sealed record InstalledApp(string Name, string? Publisher, string? Version, string? Location);
public sealed record StoreStartup(string Package, string TaskId, int State, string Address);
public sealed record CrashInfo(string App, string Module, int Count);
public sealed record SustainedLoad(string Name, string? Company, double Cpu);
public sealed record DiskLoad(string Disk, double BusyPercent);
/// <summary>Proceso cuya memoria privada creció en todas las lecturas.</summary>
public sealed record MemoryGrowth(string Name, long From, long To, int Seconds);
public sealed record ServiceFailure(string Service, int Count);
public sealed record NetLink(string Name, bool Ethernet, long Mbps);

using System.Collections.Concurrent;
using System.Globalization;

namespace Upo.Core;

public enum Category { Hardware, Windows, Procesos, Servicios, Memoria, Gpu, Cpu, Almacenamiento, Red, Aplicaciones, Seguridad, Videojuegos }

/// <summary>Las seis clases de resultado que la auditoría distingue.</summary>
public enum FindingState { Problem, Opportunity, Improvable, AlreadyOptimal, DoNotModify, Incompatible }

public enum ModuleStatus { Pending, Running, Completed, Partial, Unavailable, Failed, Cancelled }

/// <summary>Un dato leído realmente del sistema, junto con la fuente de la que procede.</summary>
public sealed record Fact(string Key, string Label, object? Value, string Source, string? Unit = null)
{
    public string Display => Value switch
    {
        null => "No disponible",
        bool b => b ? "Sí" : "No",
        double d => d.ToString("0.##", CultureInfo.CurrentCulture) + Suffix,
        long or int or uint or ulong => string.Format(CultureInfo.CurrentCulture, "{0:N0}", Value) + Suffix,
        _ => Value + Suffix
    };
    private string Suffix => Unit is null ? "" : " " + Unit;
}

/// <summary>Resultado informativo. No es ejecutable: si existe acción automática se expresa como Optimization.</summary>
public sealed record Finding(string Id, Category Category, FindingState State, string Title, string Detail, string? ManualAction = null, string? Documentation = null);

/// <summary>Comprobación que no se pudo realizar. Se muestra siempre al usuario.</summary>
public sealed record AuditGap(string What, string Reason);

public sealed class ModuleResult(string id, string name, Category category)
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    public Category Category { get; } = category;
    public ModuleStatus Status { get; set; } = ModuleStatus.Pending;
    public TimeSpan Duration { get; set; }
    public List<Fact> Facts { get; } = [];
    public List<Finding> Findings { get; } = [];
    public List<AuditGap> Gaps { get; } = [];

    public void Add(string key, string label, object? value, string source, string? unit = null) => Facts.Add(new(key, label, value, source, unit));
    public void Report(string id, FindingState state, string title, string detail, string? action = null, string? doc = null)
        => Findings.Add(new(id, Category, state, title, detail, action, doc));
    public void Gap(string what, string reason) => Gaps.Add(new(what, reason));

    /// <summary>Ejecuta una comprobación aislada: si falla queda registrada como no analizada y las demás continúan.</summary>
    public void Try(string what, Action action)
    {
        try { action(); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { Gap(what, Describe(ex)); }
    }
    public static string Describe(Exception ex) => ex is UnauthorizedAccessException or System.Security.SecurityException
        ? "Requiere permisos de administrador." : $"{ex.GetType().Name}: {ex.Message.Trim()}";
}

public interface IScanModule
{
    string Id { get; }
    string Name { get; }
    Category Category { get; }
    TimeSpan Timeout => TimeSpan.FromSeconds(60);
    void Scan(ModuleResult result, AuditData data, CancellationToken ct);
}

/// <summary>Colecciones tipadas que comparten los módulos y los proveedores de optimizaciones.</summary>
public sealed class AuditData
{
    private readonly ConcurrentDictionary<Type, object> _sets = new();
    public void Set<T>(IReadOnlyList<T> items) => _sets[typeof(T)] = items;
    public void Merge(AuditData other) { foreach (var (k, v) in other._sets) _sets[k] = v; }
    /// <summary>null significa «no analizado», que no es lo mismo que una lista vacía.</summary>
    public IReadOnlyList<T>? Get<T>() => _sets.TryGetValue(typeof(T), out var v) ? (IReadOnlyList<T>)v : null;
}

public sealed class AuditReport(DateTimeOffset startedAt, TimeSpan duration, bool elevated, IReadOnlyList<ModuleResult> modules, AuditData data)
{
    private readonly Dictionary<string, Fact> _facts = modules.SelectMany(m => m.Facts).GroupBy(f => f.Key).ToDictionary(g => g.Key, g => g.First());
    public DateTimeOffset StartedAt { get; } = startedAt;
    public TimeSpan Duration { get; } = duration;
    public bool Elevated { get; } = elevated;
    public IReadOnlyList<ModuleResult> Modules { get; } = modules;
    public AuditData Data { get; } = data;
    public IEnumerable<Finding> Findings => Modules.SelectMany(m => m.Findings);
    public Fact? Fact(string key) => _facts.GetValueOrDefault(key);
    public string Text(string key) => Fact(key)?.Display ?? "No disponible";
    public double? Number(string key) => Fact(key)?.Value is IConvertible c and not string and not bool ? c.ToDouble(CultureInfo.InvariantCulture) : null;
    public bool? Flag(string key) => Fact(key)?.Value as bool?;
}

public sealed record StartupEntry(string Name, string Command, string? Executable, string? Publisher, string ApprovedAddress, bool Enabled, bool MachineWide, string Origin);
public sealed record GpuInfo(string Name, long DedicatedBytes, long SharedBytes, uint VendorId, bool IsIntegratedHeuristic, string? FeatureLevel, string? Driver, string? DriverDate);
public sealed record DiskInfo(string Name, string Media, string Bus, long SizeBytes, string Health, IReadOnlyList<string> Letters);
public sealed record GameInfo(string Name, string Platform, string Folder, long? SizeBytes, string? Executable)
{
    /// <summary>Identificador público en la tienda, si se conoce.</summary>
    public string? StoreId { get; init; }
}
public sealed record ProcessGroup(string Name, int Count, long WorkingSetBytes, double CpuPercent, string? Publisher);

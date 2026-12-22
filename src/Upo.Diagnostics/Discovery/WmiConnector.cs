using System.Collections.Concurrent;
using System.Management;
using Upo.Core;

namespace Upo.Diagnostics.Discovery;

/// <summary>Enumera las clases WMI reales de cada espacio de nombres y lee las pertinentes con sus propiedades declaradas.</summary>
public sealed class WmiConnector : ISourceConnector
{
    public string Name => "WMI/CIM";
    private static readonly string[] Namespaces = [@"root\cimv2", @"root\StandardCimv2", @"root\Microsoft\Windows\Storage", @"root\wmi", @"root\cimv2\power", @"root\Microsoft\Windows\DeviceGuard", @"root\SecurityCenter2",
        @"root\Microsoft\Windows\Defender", @"root\Microsoft\Windows\SMB", @"root\Microsoft\Windows\DeliveryOptimization", @"root\cimv2\TerminalServices",
        @"root\Microsoft\Windows\Wdac", @"root\Microsoft\Windows\winrm", @"root\Microsoft\Windows\AppBackgroundTask", @"root\Microsoft\Windows\PS_MMAgent", @"root\Microsoft\Windows\HardwareManagement", @"root\Microsoft\Windows\EventTracingManagement", @"root\Microsoft\Windows\CI", @"root\Microsoft\Windows\Dns",
        @"root\DEFAULT", @"root\cimv2\Security\MicrosoftTpm", @"root\cimv2\Security\MicrosoftVolumeEncryption", @"root\virtualization\v2"];
    // MSIProv reconfigura programas al consultarse; no debe leerse nunca.
    private static readonly HashSet<string> UnsafeProviders = new(StringComparer.OrdinalIgnoreCase) { "MSIProv" };
    private static readonly Dictionary<string, string> Skip = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Win32_Product"] = "Consultarla puede reparar o reconfigurar programas.", ["CIM_DataFile"] = "Recorrería todos los archivos del disco.", ["Win32_Directory"] = "Recorrería todas las carpetas.", ["Win32_ShortcutFile"] = "Recorrería todos los accesos directos.",
        ["Win32_NTLogEvent"] = "Contenido de eventos: lo analiza el módulo de estabilidad.", ["Win32_UserAccount"] = "Privacidad.", ["Win32_Account"] = "Privacidad.", ["Win32_Group"] = "Privacidad.", ["Win32_SystemAccount"] = "Privacidad.", ["Win32_SID"] = "Privacidad.",
        ["Win32_NetworkLoginProfile"] = "Privacidad.", ["Win32_UserProfile"] = "Privacidad.", ["Win32_LogonSession"] = "Privacidad.", ["Win32_LoggedOnUser"] = "Privacidad.", ["MSFT_NetTCPConnection"] = "Privacidad: conexiones activas.", ["MSFT_NetUDPEndpoint"] = "Privacidad: conexiones activas.", ["MSFT_DNSClientCache"] = "Privacidad: sitios visitados.",
        ["MSFT_NetNeighbor"] = "Privacidad: otros equipos de tu red.", ["MSFT_NetRoute"] = "Privacidad: direcciones de red.", ["MSFT_NetIPAddress"] = "Privacidad: direcciones de red.", ["Win32_IP4RouteTable"] = "Privacidad: direcciones de red.", ["Win32_IP4PersistedRouteTable"] = "Privacidad: direcciones de red.", ["Win32_TSNetworkAdapterListSetting"] = "Privacidad: direcciones de red.",
        ["Win32_PowerSettingDataIndex"] = "Los mismos parámetros se leen del plan activo con PowrProf.", ["Win32_PowerSettingDataIndexInPlan"] = "Los mismos parámetros se leen del plan activo con PowrProf.", ["Win32_PerfFormattedData_PerfProc_Process"] = "Mismos contadores que PerfProc_ProcessV2.",
        ["Win32_PingStatus"] = "Exige una dirección de destino.", ["Win32_PerfFormattedData_PerfProc_Thread"] = "Miles de valores por hilo sin utilidad para recomendar.", ["Win32_Thread"] = "Miles de valores por hilo sin utilidad para recomendar.",
        ["Win32_PerfFormattedData_PerfProc_FullImage_Costly"] = "Contador de coste alto.", ["Win32_PerfFormattedData_PerfProc_Image_Costly"] = "Contador de coste alto.", ["Win32_PerfFormattedData_PerfProc_ProcessAddressSpace_Costly"] = "Contador de coste alto.", ["Win32_PerfFormattedData_PerfProc_ThreadDetails_Costly"] = "Contador de coste alto."
    };
    // Lentas o voluminosas: solo en el nivel especializado.
    private static readonly string[] Heavy = ["MSFT_NetEvent", "MSFT_NetFirewall", "MSFT_NetAddressFilter", "MSFT_NetApplicationFilter", "MSFT_NetInterfaceFilter", "MSFT_NetInterfaceTypeFilter", "MSFT_NetNetworkLayerSecurityFilter", "MSFT_NetProtocolPortFilter", "MSFT_NetServiceFilter", "MSFT_NetIPsec", "MSFT_NetConSec", "MSFT_NetMainMode", "MSFT_NetQuickMode", "MSFT_NetSecDelta", "Win32_CodecFile", "Win32_ClassicCOMClass", "Win32_COM", "Win32_DCOM", "Win32_ProgIDSpecification", "Win32_LogicalFileSecurity", "Win32_LogicalShare", "Win32_SecuritySetting", "Win32_ReliabilityRecords"];
    private static readonly HashSet<string> Metadata = new(StringComparer.OrdinalIgnoreCase) { "CreationClassName", "SystemCreationClassName", "CSCreationClassName", "OSCreationClassName", "Frequency_Object", "Frequency_PerfTime", "Frequency_Sys100NS", "Timestamp_Object", "Timestamp_PerfTime", "Timestamp_Sys100NS", "RelID" };
    private readonly ConcurrentDictionary<string, string[]> _keys = new();

    public IEnumerable<SourceInfo> Discover(AuditLevel level, CancellationToken ct)
    {
        foreach (var ns in Namespaces)
        {
            var list = new List<SourceInfo>();
            try
            {
                using var root = new ManagementClass(new ManagementScope(ns), new ManagementPath(""), null);
                using var classes = root.GetSubclasses(new System.Management.EnumerationOptions { EnumerateDeep = true, Rewindable = false, Timeout = TimeSpan.FromSeconds(30) });
                foreach (var b in classes)
                {
                    ct.ThrowIfCancellationRequested();
                    using var c = (ManagementClass)b;
                    var name = c.ClassPath.ClassName;
                    if (name.StartsWith("__", StringComparison.Ordinal)) continue;
                    var q = c.Qualifiers.Cast<QualifierData>().ToDictionary(x => x.Name, x => x.Value, StringComparer.OrdinalIgnoreCase);
                    var derivation = (string[])c["__DERIVATION"];
                    // Esquemas sin instancias propias: no son fuentes consultables y no se cuentan.
                    if (q.ContainsKey("abstract") || derivation.Any(d => d is "__Event" or "__ExtrinsicEvent" or "EventTrace" or "MSNT_SystemTrace" or "WMIEvent") || name is "EventTrace" or "WMIEvent") continue;
                    var props = c.Properties.Cast<PropertyData>().Where(p => !Metadata.Contains(p.Name)).ToList();
                    var perf = name.StartsWith("Win32_Perf", StringComparison.OrdinalIgnoreCase);
                    var s = new SourceInfo(perf ? SourceKind.PerformanceCounters : SourceKind.WmiClass, name, ns) { Properties = props.Count };
                    _keys[s.Id] = props.Where(p => p.Qualifiers.Cast<QualifierData>().Any(k => k.Name.Equals("key", StringComparison.OrdinalIgnoreCase))).Select(p => p.Name).ToArray();
                    var provider = q.GetValueOrDefault("provider") as string;
                    string? why = UnsafeProviders.Contains(provider ?? "") ? "Su proveedor (Windows Installer) puede reconfigurar programas al consultarse."
                        : Skip.TryGetValue(name, out var reason) ? reason
                        : q.ContainsKey("association") ? "Relación entre clases: no aporta propiedades nuevas."
                        : name.StartsWith("Msft_", StringComparison.Ordinal) || name.Contains("WMIProvider") || name is "WDMClassesOfDriver" ? "Funcionamiento interno de WMI, no del equipo."
                        : name.StartsWith("Win32_PerfRawData", StringComparison.OrdinalIgnoreCase) ? "Mismos contadores que la versión con formato."
                        : null;
                    if (why is not null) { s.State = SourceState.Excluded; s.Note = why; }
                    else if (level < AuditLevel.Specialized && Heavy.Any(h => name.StartsWith(h, StringComparison.OrdinalIgnoreCase))) { s.State = SourceState.Deferred; s.Note = "Consulta lenta: se lee en el análisis especializado."; }
                    list.Add(s);
                }
            }
            catch (ManagementException ex) { list.Add(new(SourceKind.WmiClass, "(espacio de nombres)", ns) { State = ex.ErrorCode == ManagementStatus.AccessDenied ? SourceState.RequiresAdmin : ex.ErrorCode == ManagementStatus.InvalidNamespace ? SourceState.Excluded : SourceState.Failed, Note = ex.ErrorCode == ManagementStatus.InvalidNamespace ? "No existe en este Windows." : ex.Message.Trim() }); }
            catch (UnauthorizedAccessException) { list.Add(new(SourceKind.WmiClass, "(espacio de nombres)", ns) { State = SourceState.RequiresAdmin, Note = "Requiere permisos de administrador." }); }
            foreach (var s in list) yield return s;
        }
    }

    public void Read(SourceInfo s, IObservationWriter w, AuditLevel level, CancellationToken ct)
    {
        var limit = TimeSpan.FromSeconds(level == AuditLevel.Specialized ? 45 : 12);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        using var c = new ManagementClass(new ManagementScope(s.Area), new ManagementPath(s.Name), null);
        // EnumerateDeep=false evita recibir otra vez las instancias de las clases derivadas.
        using var all = c.GetInstances(new System.Management.EnumerationOptions { EnumerateDeep = false, Rewindable = false, ReturnImmediately = true, Timeout = limit });
        var keys = _keys.GetValueOrDefault(s.Id) ?? [];
        foreach (var b in all)
        {
            using var o = b;
            ct.ThrowIfCancellationRequested();
            var id = string.Join(" | ", keys.Where(k => !Metadata.Contains(k) && !Privacy.IsSensitive(k)).Select(k => o[k]?.ToString()).Where(v => !string.IsNullOrEmpty(v)));
            if (id.Length == 0) id = s.Instances == 0 ? "" : $"{s.Name} #{s.Instances + 1}";
            s.Instances++;
            foreach (var p in o.Properties) if (!Metadata.Contains(p.Name)) w.Add(s, id, p.Name, p.Value);
            if (w.IsFull(s)) { s.State = SourceState.Truncated; s.Note = "Se alcanzó el máximo de datos por fuente."; return; }
            if (clock.Elapsed > limit) { s.State = SourceState.Truncated; s.Note = $"Se detuvo a los {limit.TotalSeconds:0} s; los datos son parciales."; return; }
        }
    }
}

using System.Management;

namespace Upo.Windows;

public static class Wmi
{
    /// <summary>Consulta CIM/WMI de solo lectura. Devuelve diccionarios para no filtrar objetos COM.</summary>
    public static List<Dictionary<string, object?>> Query(string select, string scope = @"root\cimv2", int timeoutSeconds = 25, CancellationToken ct = default)
    {
        using var s = new ManagementObjectSearcher(new ManagementScope(scope), new ObjectQuery(select),
            new System.Management.EnumerationOptions { Timeout = TimeSpan.FromSeconds(timeoutSeconds), ReturnImmediately = true, Rewindable = false });
        using var results = s.Get();
        var list = new List<Dictionary<string, object?>>();
        foreach (var item in results)
        {
            using var o = (ManagementObject)item;
            list.Add(o.Properties.Cast<PropertyData>().ToDictionary(p => p.Name, p => (object?)p.Value, StringComparer.OrdinalIgnoreCase));
            ct.ThrowIfCancellationRequested();
        }
        return list;
    }
    public static string Str(this Dictionary<string, object?> r, string k) => r.GetValueOrDefault(k)?.ToString()?.Trim() ?? "";
    public static long? Num(this Dictionary<string, object?> r, string k)
    {
        try { return r.GetValueOrDefault(k) is { } v ? Convert.ToInt64(v, System.Globalization.CultureInfo.InvariantCulture) : null; }
        catch (Exception e) when (e is FormatException or OverflowException or InvalidCastException) { return null; }
    }
}

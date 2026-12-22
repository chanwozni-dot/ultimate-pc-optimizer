using System.Runtime.InteropServices;
using System.Xml.Linq;
using Upo.Core;

namespace Upo.Windows;

/// <summary>Programador de tareas mediante su API COM.</summary>
public static class Tasks
{
    private static dynamic Connect()
    {
        dynamic s = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true)!)!;
        s.Connect();
        return s;
    }

    public static List<TaskInfo> All(CancellationToken ct = default)
    {
        var list = new List<TaskInfo>();
        dynamic service = Connect();
        try { Walk(service.GetFolder(@"\")); } finally { Marshal.FinalReleaseComObject(service); }
        return list;

        void Walk(dynamic folder)
        {
            foreach (dynamic t in folder.GetTasks(1)) { ct.ThrowIfCancellationRequested(); try { list.Add(Read(t)); } catch (Exception e) when (e is COMException or UnauthorizedAccessException or FileNotFoundException or System.Xml.XmlException) { } }
            foreach (dynamic f in folder.GetFolders(0)) Walk(f);
        }
    }

    private static TaskInfo Read(dynamic t)
    {
        var x = XDocument.Parse((string)t.Xml); var ns = x.Root!.Name.Namespace;
        var actions = x.Root.Element(ns + "Actions")?.Elements().ToList() ?? []; var exec = actions.FirstOrDefault(a => a.Name == ns + "Exec");
        var principal = x.Root.Descendants(ns + "Principal").FirstOrDefault();
        var raw = exec?.Element(ns + "Command")?.Value.Trim().Trim('"');
        var exe = raw is null ? null : Resolve(raw);
        // Solo «falta» si faltan todas las acciones y las variables de la ruta pertenecen a este usuario.
        var exists = actions.Count == 0 || actions.Any(a => a.Name != ns + "Exec" || !Missing(a.Element(ns + "Command")?.Value.Trim().Trim('"'), principal?.Element(ns + "UserId")?.Value));
        // GetVersionInfo solo lee metadatos del archivo.
        var company = exe is not null && File.Exists(exe) ? System.Diagnostics.FileVersionInfo.GetVersionInfo(exe!).CompanyName?.Trim() : null;
        return new((string)t.Path, (string)t.Name, (bool)t.Enabled, x.Root.Element(ns + "Triggers")?.Elements().Select(e => e.Name.LocalName).Distinct().ToList() ?? [], exe ?? raw, raw, exists, company,
            x.Root.Element(ns + "RegistrationInfo")?.Element(ns + "Author")?.Value, (int)t.LastTaskResult, x.Root.Descendants(ns + "RunLevel").Any(e => e.Value == "HighestAvailable"));
    }

    public static bool Missing(string? raw, string? taskUser) => raw is not null && !(UsesProfile(raw) && !IsCurrentUser(taskUser)) && Resolve(raw) is { } p && Images.IsMissing(p);
    private static bool UsesProfile(string raw) => new[] { "%LOCALAPPDATA%", "%APPDATA%", "%USERPROFILE%", "%TEMP%", "%TMP%", "%HOMEPATH%", "%USERNAME%", "%ONEDRIVE%" }.Any(v => raw.Contains(v, StringComparison.OrdinalIgnoreCase));
    private static bool IsCurrentUser(string? user)
    {
        if (string.IsNullOrWhiteSpace(user)) return false;
        using var me = System.Security.Principal.WindowsIdentity.GetCurrent();
        try { var sid = user.StartsWith("S-1-", StringComparison.OrdinalIgnoreCase) ? new System.Security.Principal.SecurityIdentifier(user) : (System.Security.Principal.SecurityIdentifier)new System.Security.Principal.NTAccount(user).Translate(typeof(System.Security.Principal.SecurityIdentifier)); return sid == me.User; }
        catch (Exception e) when (e is System.Security.Principal.IdentityNotMappedException or ArgumentException or SystemException) { return false; }
    }

    /// <summary>Ruta completa, o null si es relativa y no se encuentra: en ese caso no se puede afirmar que falte.</summary>
    private static string? Resolve(string raw)
    {
        var p = Environment.ExpandEnvironmentVariables(raw).Trim('"');
        if (Path.IsPathFullyQualified(p)) return p;
        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).Prepend(Environment.SystemDirectory)
            .SelectMany(d => new[] { Path.Combine(d.Trim('"'), p), Path.Combine(d.Trim('"'), p + ".exe") }).FirstOrDefault(File.Exists);
    }

    public static bool GetEnabled(string path) { dynamic s = Connect(); try { return (bool)s.GetFolder(@"\").GetTask(path).Enabled; } finally { Marshal.FinalReleaseComObject(s); } }
    public static void SetEnabled(string path, bool on) { dynamic s = Connect(); try { s.GetFolder(@"\").GetTask(path).Enabled = on; } finally { Marshal.FinalReleaseComObject(s); } }
}

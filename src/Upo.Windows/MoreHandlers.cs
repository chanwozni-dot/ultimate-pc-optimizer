using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Upo.Core;

namespace Upo.Windows;

/// <summary>Un único ajuste dentro de una cadena DirectX «clave=valor;». Conserva los demás al aplicar y al revertir. Dirección: valor de registro|clave.</summary>
public sealed class DirectXTokenHandler : ISettingHandler
{
    private const string Path = @"Software\Microsoft\DirectX\UserGpuPreferences";
    private static readonly string[] Keys = ["SwapEffectUpgradeEnable", "AutoHDREnable", "GpuPreference"];
    public string Kind => "directx";
    private static (string Name, string Key) Split(string a) { var i = a.LastIndexOf('|'); return i > 0 ? (a[..i], a[(i + 1)..]) : ("", ""); }
    public bool IsAllowed(string a) { var (n, k) = Split(a); return n.Length > 0 && Keys.Contains(k) && (k != "GpuPreference") == (n == "DirectXUserGlobalSettings"); }
    private static string Raw(string name) { using var k = Registry.CurrentUser.OpenSubKey(Path); return k?.GetValue(name) as string ?? ""; }
    public SettingValue Read(string a) { var (n, k) = Split(a); return Tokens.Get(Raw(n), k) is { } v ? SettingValue.Text(v) : SettingValue.Missing; }
    public void Write(string a, SettingValue v)
    {
        if (!IsAllowed(a)) throw new InvalidOperationException("Destino no permitido.");
        var (n, k) = Split(a); var text = Tokens.Set(Raw(n), k, v.Kind == ValueKind.Missing ? null : v.Data!);
        using var key = Registry.CurrentUser.CreateSubKey(Path, true);
        if (text.Length == 0) key.DeleteValue(n, false); else key.SetValue(n, text, RegistryValueKind.String);
    }
}

public static class Tokens
{
    private static IEnumerable<string> Split(string s) => s.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    public static string? Get(string s, string key) => Split(s).Where(t => t.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase)).Select(t => t[(key.Length + 1)..]).FirstOrDefault();
    public static string Set(string s, string key, string? value) { var rest = Split(s).Where(t => !t.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase)); return string.Concat((value is null ? rest : rest.Append($"{key}={value}")).Select(t => t + ";")); }
}

/// <summary>Activa o desactiva tareas que no pertenecen a Windows. Nunca las crea, edita ni borra.</summary>
public sealed class TaskHandler : ISettingHandler
{
    public string Kind => "task";
    public bool IsAllowed(string a) => a.Length > 1 && a[0] == '\\' && !a.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase) && !a.Contains("..") && !a.Contains('/') && !Vendors.IsProtected(a) && !a.StartsWith(@"\OneDrive", StringComparison.OrdinalIgnoreCase) && !a.StartsWith(@"\MicrosoftEdge", StringComparison.OrdinalIgnoreCase);
    public SettingValue Read(string a) => SettingValue.Bool(Tasks.GetEnabled(a));
    public void Write(string a, SettingValue v) { if (!IsAllowed(a)) throw new InvalidOperationException("Destino no permitido."); Tasks.SetEnabled(a, v.AsBool ?? throw new ArgumentException("Se esperaba un valor lógico.")); }
}

/// <summary>Tipo de inicio de servicios de terceros. Valor «inicio;retardado»: 2 automático, 3 manual. Nunca admite «deshabilitado».</summary>
public sealed partial class ServiceStartHandler : ISettingHandler
{
    [LibraryImport("advapi32.dll", EntryPoint = "OpenSCManagerW", SetLastError = true)] private static partial nint OpenSCManager(nint m, nint d, uint access);
    [LibraryImport("advapi32.dll", EntryPoint = "OpenServiceW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)] private static partial nint OpenService(nint scm, string name, uint access);
    [LibraryImport("advapi32.dll", EntryPoint = "ChangeServiceConfigW", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool Change(nint s, uint type, uint start, uint error, nint path, nint group, nint tag, nint deps, nint user, nint pass, nint display);
    [LibraryImport("advapi32.dll", EntryPoint = "ChangeServiceConfig2W", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool Change2(nint s, uint level, in int info);
    [LibraryImport("advapi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CloseServiceHandle(nint h);
    private const uint NoChange = 0xFFFFFFFF;

    public string Kind => "service-start";
    private static RegistryKey? Key(string n) => Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{n}");
    public bool IsAllowed(string a)
    {
        if (a.Length == 0 || a.IndexOfAny(['\\', '/']) >= 0) return false;
        using var k = Key(a);
        // Solo programas de usuario (0x10/0x20) y nunca controladores, componentes de Windows, seguridad ni aplicaciones empaquetadas.
        if (k?.GetValue("Type") is not int type || (type & 0x30) == 0 || k.GetValue("ImagePath") is not string path) return false;
        var exe = Images.Executable(path); var company = Images.Company(exe);
        return company is { Length: > 0 } && !Vendors.IsMicrosoft(company) && !Vendors.IsProtected(a, company, k.GetValue("DisplayName") as string) && !Vendors.IsUpdater(a, Path.GetFileName(exe), k.GetValue("DisplayName") as string)
            && !exe!.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase) && !exe.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase);
    }
    public SettingValue Read(string a) { using var k = Key(a); return k?.GetValue("Start") is int s ? SettingValue.Text($"{s};{k.GetValue("DelayedAutostart") as int? ?? 0}") : throw new InvalidOperationException("El servicio ya no existe."); }
    public void Write(string a, SettingValue v)
    {
        if (!IsAllowed(a)) throw new InvalidOperationException("Destino no permitido.");
        var p = v.Data?.Split(';') ?? []; if (p.Length != 2 || p[0] is not ("2" or "3") || p[1] is not ("0" or "1")) throw new InvalidOperationException("Tipo de inicio no permitido.");
        var scm = OpenSCManager(0, 0, 1); if (scm == 0) throw Error();
        try
        {
            var s = OpenService(scm, a, 2); if (s == 0) throw Error();
            try
            {
                if (!Change(s, NoChange, uint.Parse(p[0]), NoChange, 0, 0, 0, 0, 0, 0, 0)) throw Error();
                using var k = Key(a);
                if ((k?.GetValue("DelayedAutostart") as int? ?? 0) != int.Parse(p[1]) && !Change2(s, 3, int.Parse(p[1]))) throw Error();
            }
            finally { CloseServiceHandle(s); }
        }
        finally { CloseServiceHandle(scm); }
    }
    private static Exception Error() { var e = Marshal.GetLastPInvokeError(); return e == 5 ? new UnauthorizedAccessException() : new System.ComponentModel.Win32Exception(e); }
}

/// <summary>Estado máximo de CPU con corriente. Dirección: GUID del plan.</summary>
public sealed class CpuMaxHandler : ISettingHandler
{
    private static readonly Guid Sub = new("54533251-82be-4824-96c1-47b60b740d00"), Max = new("bc5038f7-23e0-4960-96da-33abaf5935ec");
    public string Kind => "cpu-max";
    public bool IsAllowed(string a) => Guid.TryParse(a, out _);
    public SettingValue Read(string a) => SettingValue.DWord((int)Native.PowerAcValue(Guid.Parse(a), Sub, Max));
    public void Write(string a, SettingValue v) { var n = v.AsInt ?? -1; if (n is < 0 or > 100) throw new InvalidOperationException("Porcentaje no permitido."); Native.SetPowerAcValue(Guid.Parse(a), Sub, Max, (uint)n); }
}

public static partial class Images
{
    public static string? Company(string? path) { try { return path is not null && File.Exists(path) ? System.Diagnostics.FileVersionInfo.GetVersionInfo(path).CompanyName?.Trim() : null; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; } }
    /// <summary>Extrae la ruta del ejecutable de una línea de comandos, con o sin comillas.</summary>
    public static string? Executable(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        var c = Environment.ExpandEnvironmentVariables(command.Trim());
        if (c.StartsWith('"')) { var e = c.IndexOf('"', 1); return e > 1 ? c[1..e] : null; }
        for (var i = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase); i >= 0; i = c.IndexOf(".exe", i + 4, StringComparison.OrdinalIgnoreCase)) if (File.Exists(c[..(i + 4)])) return c[..(i + 4)];
        var first = c.Split(' ')[0]; return File.Exists(first) ? first : null;
    }
    /// <summary>true solo si Windows confirma que no existe. «Acceso denegado» o unidad ausente devuelven false.</summary>
    public static bool IsMissing(string path)
    {
        try { if (!Path.IsPathFullyQualified(path) || !new DriveInfo(Path.GetPathRoot(path)!).IsReady) return false; File.GetAttributes(path); return false; }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }
    [GeneratedRegex(@"^HKCU\\Software\\Classes\\Local Settings\\Software\\Microsoft\\Windows\\CurrentVersion\\AppModel\\SystemAppData\\[^\\|]+\\[^\\|]+\|State$", RegexOptions.IgnoreCase)] public static partial Regex StoreStartup();
}

/// <summary>Parámetros de energía con corriente. Dirección: GUID del plan|alias de PowerTunings.</summary>
public sealed class PowerTuningHandler : ISettingHandler
{
    public string Kind => "power-ac";
    private static (Guid Scheme, PowerTuning Tuning)? Split(string a) { var i = a.IndexOf('|'); return i > 0 && Guid.TryParse(a[..i], out var g) && PowerTunings.All.FirstOrDefault(t => t.Alias == a[(i + 1)..]) is { } t ? (g, t) : null; }
    public bool IsAllowed(string a) => Split(a) is not null;
    public SettingValue Read(string a) { var (g, t) = Split(a) ?? throw new InvalidOperationException("Destino no permitido."); return SettingValue.DWord((int)Native.PowerAcValue(g, t.Sub, t.Setting)); }
    public void Write(string a, SettingValue v)
    {
        var (g, t) = Split(a) ?? throw new InvalidOperationException("Destino no permitido."); var n = v.AsInt ?? -1; if (n < 0 || n > t.Max) throw new InvalidOperationException("Valor no permitido.");
        if (!Native.Schemes().Contains(g)) throw new InvalidOperationException("El plan de energía ya no existe."); Native.SetPowerAcValue(g, t.Sub, t.Setting, (uint)n);
    }
}

/// <summary>El control «Modo de energía» de Configuración, que se suma al plan Equilibrado.</summary>
public sealed partial class PowerModeHandler : ISettingHandler
{
    public static readonly Guid Best = new("ded574b5-45a0-4f42-8737-46345c09c238"); private static readonly Guid Saver = new("961cc777-2547-4f9d-8174-7d86181b8a7a");
    [LibraryImport("powrprof.dll")] private static partial uint PowerGetActualOverlayScheme(out Guid g);
    [LibraryImport("powrprof.dll")] private static partial uint PowerSetActiveOverlayScheme(Guid g);
    public string Kind => "power-mode";
    public bool IsAllowed(string a) => a == "active";
    /// <summary>Windows guarda un modo para la corriente y otro para la batería, y solo da el que está en uso: con batería se leería el equivocado.</summary>
    public SettingValue Read(string a) { if (Native.Power().AcLine == 0) throw new InvalidOperationException("Conecta el equipo a la corriente para leer o cambiar este ajuste."); var e = PowerGetActualOverlayScheme(out var g); return e == 0 ? SettingValue.Guid(g) : throw new System.ComponentModel.Win32Exception((int)e); }
    public void Write(string a, SettingValue v) { var g = Guid.Parse(v.Data!); if (g != Best && g != Saver && g != Guid.Empty) throw new InvalidOperationException("Modo de energía no permitido."); var e = PowerSetActiveOverlayScheme(g); if (e != 0) throw new System.ComponentModel.Win32Exception((int)e); }
}

/// <summary>Frecuencia de una pantalla, sin tocar su resolución. Solo admite las que la propia pantalla declara.</summary>
public sealed partial class DisplayHzHandler : ISettingHandler
{
    [GeneratedRegex(@"^\\\\\.\\DISPLAY\d{1,3}$")] private static partial Regex Device();
    public string Kind => "display-hz";
    public bool IsAllowed(string a) => Device().IsMatch(a);
    public SettingValue Read(string a) => SettingValue.DWord((Native.Displays().FirstOrDefault(d => d.Device == a) ?? throw new InvalidOperationException("La pantalla ya no está conectada.")).Hz);
    public void Write(string a, SettingValue v) { if (!IsAllowed(a)) throw new InvalidOperationException("Destino no permitido."); Native.SetRefresh(a, v.AsInt ?? throw new ArgumentException("Se esperaba una frecuencia.")); }
}

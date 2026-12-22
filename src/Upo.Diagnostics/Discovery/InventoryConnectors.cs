using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using Upo.Core;
using Upo.Windows;

namespace Upo.Diagnostics.Discovery;

/// <summary>Versión, editor y fecha de controladores y bibliotecas del sistema. No abre su contenido.</summary>
public sealed class SystemFilesConnector : ISourceConnector
{
    public const string Drivers = "Archivos de controladores";
    public string Name => "Archivos del sistema";
    private static readonly string Sys = Environment.GetFolderPath(Environment.SpecialFolder.System);
    private static string Folder(SourceInfo s) => s.Name == Drivers ? Path.Combine(Sys, "drivers") : Sys;
    public IEnumerable<SourceInfo> Discover(AuditLevel level, CancellationToken ct)
    {
        yield return new(SourceKind.Files, Drivers, "Archivos") { Properties = 5 };
        yield return new(SourceKind.Files, "Bibliotecas y programas de System32", "Archivos") { Properties = 5, State = level < AuditLevel.Specialized ? SourceState.Deferred : SourceState.Discovered, Note = level < AuditLevel.Specialized ? "Miles de archivos: se lee en el análisis especializado." : null };
    }
    public void Read(SourceInfo s, IObservationWriter w, AuditLevel level, CancellationToken ct)
    {
        foreach (var f in new DirectoryInfo(Folder(s)).EnumerateFiles("*.*", new EnumerationOptions { IgnoreInaccessible = true }))
        {
            if (f.Extension.ToLowerInvariant() is not (".sys" or ".dll" or ".exe")) continue;
            ct.ThrowIfCancellationRequested(); s.Instances++;
            try
            {
                var v = FileVersionInfo.GetVersionInfo(f.FullName);
                w.Add(s, f.FullName, "Editor", v.CompanyName); w.Add(s, f.FullName, "Versión", v.FileVersion); w.Add(s, f.FullName, "Descripción", v.FileDescription); w.Add(s, f.FullName, "Bytes", f.Length); w.Add(s, f.FullName, "Modificado", f.LastWriteTimeUtc);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { s.Failed++; }
        }
    }
}

/// <summary>Bibliotecas que cada proceso tiene cargadas. Permite ver qué programas se inyectan en los demás.</summary>
public sealed class LoadedModulesConnector : ISourceConnector
{
    public const string Id = "Procesos:Bibliotecas cargadas";
    public string Name => "Bibliotecas cargadas";
    public IEnumerable<SourceInfo> Discover(AuditLevel level, CancellationToken ct) { yield return new(SourceKind.Modules, "Bibliotecas cargadas", "Procesos") { Properties = 1 }; }
    public void Read(SourceInfo s, IObservationWriter w, AuditLevel level, CancellationToken ct)
    {
        var denied = 0;
        foreach (var p in Process.GetProcesses())
            using (p)
            {
                ct.ThrowIfCancellationRequested();
                try { foreach (ProcessModule m in p.Modules) using (m) w.Add(s, p.ProcessName, "Biblioteca", m.FileName); s.Instances++; }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) { denied++; }
            }
        if (denied > 0) s.Note = $"{denied} procesos protegidos o de otro usuario no permiten la lectura.";
    }
}

/// <summary>Paquetes instalados para este usuario según Windows.</summary>
public sealed class PackagesConnector : ISourceConnector
{
    public string Name => "Paquetes de Windows";
    public IEnumerable<SourceInfo> Discover(AuditLevel level, CancellationToken ct) { yield return new(SourceKind.Packages, "Paquetes de aplicaciones", "PackageManager") { Properties = 6 }; }
    public void Read(SourceInfo s, IObservationWriter w, AuditLevel level, CancellationToken ct)
    {
        foreach (var p in new global::Windows.Management.Deployment.PackageManager().FindPackagesForUser(""))
        {
            ct.ThrowIfCancellationRequested(); s.Instances++; var v = p.Id.Version; var n = $"{p.Id.Name} {p.Id.Architecture}";
            w.Add(s, n, "Versión", $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}"); w.Add(s, n, "Origen", p.SignatureKind.ToString()); w.Add(s, n, "Componente compartido", p.IsFramework); w.Add(s, n, "En desarrollo", p.IsDevelopmentMode);
            try { w.Add(s, n, "Instalado", p.InstalledDate.UtcDateTime); w.Add(s, n, "Estado correcto", p.Status.VerifyIsOK()); }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or FileNotFoundException or UnauthorizedAccessException) { s.Failed++; }
        }
    }
}

/// <summary>Recuento por origen, identificador y gravedad. Nunca se lee el texto del evento: puede contener datos personales.</summary>
public sealed class EventStatsConnector : ISourceConnector
{
    public const string Id = "EventLog:Eventos de los últimos 30 días";
    private const int MaxPerChannel = 50_000;
    public string Name => "Estadística de eventos";
    public IEnumerable<SourceInfo> Discover(AuditLevel level, CancellationToken ct) { yield return new(SourceKind.EventChannels, "Eventos de los últimos 30 días", "EventLog") { Properties = 2 }; }
    public void Read(SourceInfo s, IObservationWriter w, AuditLevel level, CancellationToken ct)
    {
        using var session = new EventLogSession(); var denied = 0; var cut = 0;
        foreach (var log in level == AuditLevel.Specialized ? session.GetLogNames() : ["System", "Application"])
        {
            ct.ThrowIfCancellationRequested();
            var counts = new Dictionary<(string, int, byte), (int N, DateTime Last)>();
            try
            {
                if (level == AuditLevel.Specialized) { using var c = new EventLogConfiguration(log, session); if (!c.IsEnabled || c.LogType is not (EventLogType.Administrative or EventLogType.Operational) || session.GetLogInformation(log, PathType.LogName).RecordCount is null or 0) continue; }
                using var reader = new EventLogReader(new EventLogQuery(log, PathType.LogName, "*[System[TimeCreated[timediff(@SystemTime) <= 2592000000]]]") { Session = session, ReverseDirection = true }) { BatchSize = 256 };
                var n = 0;
                while (n < MaxPerChannel && reader.ReadEvent() is { } e)
                    using (e) { if (++n % 500 == 0) ct.ThrowIfCancellationRequested(); var k = (e.ProviderName ?? "?", e.Id, e.Level ?? 0); var o = counts.GetValueOrDefault(k); var t = e.TimeCreated?.ToUniversalTime() ?? default; counts[k] = (o.N + 1, t > o.Last ? t : o.Last); }
                if (n == MaxPerChannel) cut++;
            }
            catch (Exception e) when (e is EventLogException or UnauthorizedAccessException) { denied++; }
            foreach (var ((p, id, lv), (n, last)) in counts) { s.Instances++; var i = $"{log} | {p} | {id} | {lv switch { 1 => "Crítico", 2 => "Error", 3 => "Advertencia", _ => "Información" }}"; w.Add(s, i, "Veces", n); w.Add(s, i, "Última vez", last); }
        }
        if (denied + cut > 0) { s.Note = $"{denied} canales sin permiso de lectura y {cut} leídos solo en su parte más reciente."; if (cut > 0) s.State = SourceState.Truncated; }
    }
}

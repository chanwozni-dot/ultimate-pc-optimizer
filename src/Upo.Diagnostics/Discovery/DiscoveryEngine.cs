using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Hashing;
using System.Text;
using Upo.Core;

namespace Upo.Diagnostics.Discovery;

public sealed record DiscoveryProgress(int Done, int Total, string Current);

/// <summary>Descubre las fuentes que existen en este Windows y lee las pertinentes. Solo lectura.</summary>
public sealed class DiscoveryEngine(IReadOnlyList<ISourceConnector> connectors, TimeSpan? sourceLimit = null)
{
    public static DiscoveryEngine CreateDefault() => new([new WmiConnector(), new RegistryConnector(), new PowerSettingsConnector(), new EventChannelConnector(), new TaskConnector(), new SystemFilesConnector(), new LoadedModulesConnector(), new PackagesConnector(), new EventStatsConnector()]);

    public async Task<IReadOnlyList<SourceInfo>> RunAsync(AuditLevel level, IObservationSink sink, IProgress<DiscoveryProgress>? progress = null, CancellationToken ct = default)
    {
        var found = new ConcurrentBag<(ISourceConnector C, SourceInfo S)>();
        await Task.WhenAll(connectors.Select(async c =>
        {
            using var own = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var work = Task.Factory.StartNew(() => c.Discover(level, own.Token).ToList(), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            // WMI puede bloquearse sin atender la cancelación: se abandona el hilo y su lista no se usa.
            try { foreach (var s in await work.WaitAsync(sourceLimit ?? TimeSpan.FromSeconds(60), ct)) found.Add((c, s)); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { own.Cancel(); Observe(work); throw; }
            catch (Exception ex) { own.Cancel(); Observe(work); found.Add((c, new(SourceKind.WmiClass, c.Name, "Conector") { State = ex is TimeoutException ? SourceState.TimedOut : SourceState.Failed, Note = ex is TimeoutException ? "No terminó de enumerar sus fuentes a tiempo." : ModuleResult.Describe(ex) })); }
        }));

        var todo = found.Where(x => x.S.State == SourceState.Discovered).ToList();
        var writer = new Writer(sink, level == AuditLevel.Specialized ? 1_000_000 : 200_000);
        var done = 0;
        // Pocos hilos: WmiPrvSE hace el trabajo real y no debe competir con el usuario.
        var opt = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4), CancellationToken = ct };
        await Parallel.ForEachAsync(todo, opt, async (x, token) =>
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var limit = sourceLimit ?? TimeSpan.FromSeconds(level == AuditLevel.Specialized ? 75 : 25);
            using var own = CancellationTokenSource.CreateLinkedTokenSource(token);
            var work = Task.Factory.StartNew(() => x.C.Read(x.S, writer, level, own.Token), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            try
            {
                await work.WaitAsync(limit, token);
                if (x.S.State == SourceState.Discovered) x.S.State = x.S.Instances == 0 ? SourceState.Empty : SourceState.Analyzed;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { own.Cancel(); Observe(work); throw; }
            catch (TimeoutException)
            {
                // Un proveedor bloqueado no se puede interrumpir: se abandona su hilo y se ignora lo que envíe después.
                own.Cancel(); Observe(work);
                x.S.State = SourceState.TimedOut; x.S.Note = $"El proveedor no respondió en {limit.TotalSeconds:0} s.";
            }
            catch (Exception ex)
            {
                var code = (ex as System.Management.ManagementException)?.ErrorCode;
                var denied = ex is UnauthorizedAccessException or System.Security.SecurityException || code is System.Management.ManagementStatus.AccessDenied or System.Management.ManagementStatus.PrivilegeNotHeld;
                x.S.State = denied ? SourceState.RequiresAdmin : code is System.Management.ManagementStatus.Timedout ? SourceState.TimedOut : code is System.Management.ManagementStatus.NotSupported or System.Management.ManagementStatus.InvalidClass or System.Management.ManagementStatus.ProviderNotCapable ? SourceState.Empty : SourceState.Failed;
                x.S.Note = denied ? "Requiere permisos de administrador." : x.S.State == SourceState.Empty ? "Este equipo no ofrece instancias de esta clase." : ModuleResult.Describe(ex);
            }
            x.S.Duration = clock.Elapsed; writer.Finish(x.S);
            var n = Interlocked.Increment(ref done);
            if (n % 10 == 0 || n == todo.Count) progress?.Report(new(n, todo.Count, x.S.Name));
        });
        writer.Flush();
        return found.Select(x => x.S).OrderBy(s => s.Area, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void Observe(Task t) => t.ContinueWith(x => _ = x.Exception, TaskScheduler.Default);

    /// <summary>Normaliza, protege datos personales, deduplica y guarda por lotes para no retener todo en memoria.</summary>
    internal sealed class Writer(IObservationSink sink, int maxPerSource) : IObservationWriter
    {
        private readonly ConcurrentDictionary<UInt128, byte> _seen = new();
        private readonly ConcurrentDictionary<SourceInfo, HashSet<string>> _props = new();
        private readonly ConcurrentDictionary<SourceInfo, byte> _closed = new();
        private readonly Lock _gate = new();
        private List<Observation> _batch = [];

        /// <summary>Tope global: protege la memoria y el disco de equipos modestos.</summary>
        internal const int MaxTotal = 3_000_000;
        public bool IsFull(SourceInfo s) => s.Collected >= maxPerSource || _seen.Count >= MaxTotal;

        public void Add(SourceInfo s, string instance, string property, object? value)
        {
            if (_closed.ContainsKey(s)) return;
            if (IsFull(s)) { s.State = SourceState.Truncated; s.Note ??= "Se alcanzó el máximo de datos."; return; }
            if (Privacy.IsSensitive(property)) { s.Redacted++; return; }
            string? text;
            try { text = Format(value); } catch (Exception e) when (e is InvalidCastException or FormatException) { s.Failed++; return; }
            if (string.IsNullOrWhiteSpace(text)) { s.Missing++; return; }
            text = Privacy.Scrub(text); instance = Privacy.Scrub(instance);
            s.Collected++;
            _props.GetOrAdd(s, _ => new(StringComparer.OrdinalIgnoreCase)).Add(property);
            // Mismo elemento, propiedad y valor vistos desde otra clase = la misma información.
            var scope = instance.Length == 0 ? s.Id : instance;
            var key = XxHash128.HashToUInt128(Encoding.UTF8.GetBytes($"{scope}\u001f{property}\u001f{text}".ToLowerInvariant()));
            if (!_seen.TryAdd(key, 0)) { s.Duplicated++; return; }
            s.Unique++;
            lock (_gate)
            {
                _batch.Add(new(s.Id, instance, property, text));
                if (_batch.Count >= 2000) { sink.Write(_batch); _batch = []; }
            }
        }
        public void Finish(SourceInfo s) { _closed.TryAdd(s, 0); if (_props.TryRemove(s, out var p)) s.PropertiesRead = p.Count; }
        public void Flush() { lock (_gate) { if (_batch.Count > 0) sink.Write(_batch); _batch = []; } }

        private static string? Format(object? v) => v switch
        {
            null => null,
            string s => s.Length > 500 ? s[..500] + "…" : s.Trim(),
            byte[] b => b.Length == 0 ? null : Convert.ToHexString(b.AsSpan(0, Math.Min(32, b.Length))) + (b.Length > 32 ? $"… ({b.Length} bytes)" : ""),
            System.Management.ManagementBaseObject => "(objeto)",
            Array a => a.Length == 0 ? null : string.Join(", ", a.Cast<object?>().Take(20).Select(Format)) + (a.Length > 20 ? $"… ({a.Length})" : ""),
            DateTime d => d.ToString("s", CultureInfo.InvariantCulture),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => v.ToString()
        };
    }
}

public static partial class Privacy
{
    [System.Text.RegularExpressions.GeneratedRegex(@"S-1-5-21-[\d-]+")] private static partial System.Text.RegularExpressions.Regex Sid();
    [System.Text.RegularExpressions.GeneratedRegex(@"\b(?:[0-9A-F]{2}[:-]){5}[0-9A-F]{2}\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase)] private static partial System.Text.RegularExpressions.Regex Mac();
    [System.Text.RegularExpressions.GeneratedRegex(@"\b192\.168\.\d{1,3}\.\d{1,3}\b|\b(?:fe80|f[cd][0-9a-f]{2}|2[0-9a-f]{3}):[0-9a-f:]*:[0-9a-f:%]+", System.Text.RegularExpressions.RegexOptions.IgnoreCase)] private static partial System.Text.RegularExpressions.Regex Ip();
    [System.Text.RegularExpressions.GeneratedRegex(@"[\w.+-]+@[\w-]+\.[a-z]{2,}", System.Text.RegularExpressions.RegexOptions.IgnoreCase)] private static partial System.Text.RegularExpressions.Regex Mail();
    // El último tramo de un identificador USB contiene el número de serie del dispositivo.
    [System.Text.RegularExpressions.GeneratedRegex(@"((?:usbstor[\\#][^\\#]+|usb[\\#]vid_\w+&pid_\w+(?:&mi_\w+)?)[\\#])[^\\#\s]+", System.Text.RegularExpressions.RegexOptions.IgnoreCase)] private static partial System.Text.RegularExpressions.Regex Usb();

    // Identificadores personales, credenciales, direcciones y contenido de línea de comandos.
    private static readonly string[] Parts = ["serial", "password", "passwd", "secret", "credential", "token", "productkey", "productid", "digitalproduct", "licen", "username", "useraccount", "registereduser", "registeredowner", "owner", "email", "macaddress",
        "physicaladdress", "networkaddress", "permanentaddress", "ipaddress", "ipv4address", "ipv6address", "nameserver", "defaultipgateway", "gateway", "dhcpserver", "domain", "hostname", "systemname", "csname", "computername", "pscomputer", "uuid", "machineguid", "commandline", "ssid", "sid", "uniqueid", "currentaddress", "initiatoraddress", "remoteaddress", "localaddress", "destinationprefix", "nexthop"];
    private static readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase) { "Side", "Residual" };
    private static readonly (string Text, string Replacement)[] Personal = new[] { (Environment.UserName, "<usuario>"), (Environment.MachineName, "<equipo>") }.Where(x => x.Item1.Length >= 3).ToArray();
    public static bool IsSensitive(string property) => !Allowed.Contains(property) && Parts.Any(p => p == "sid" ? property.Equals("SID", StringComparison.OrdinalIgnoreCase) || property.EndsWith("Sid", StringComparison.Ordinal) : property.Contains(p, StringComparison.OrdinalIgnoreCase));
    public static string Scrub(string s)
    {
        foreach (var (t, r) in Personal) if (s.Contains(t, StringComparison.OrdinalIgnoreCase)) s = s.Replace(t, r, StringComparison.OrdinalIgnoreCase);
        if (s.Length < 7) return s;
        if (s.Contains("S-1-5-21-", StringComparison.Ordinal)) s = Sid().Replace(s, "<sid>");
        if (s.Contains(':') || s.Contains('-')) s = Mac().Replace(s, "<mac>");
        if (s.Contains(':') || s.Contains("192.168.", StringComparison.Ordinal)) s = Ip().Replace(s, "<ip>");
        if (s.Contains('@')) s = Mail().Replace(s, "<correo>");
        return s.Contains("usb", StringComparison.OrdinalIgnoreCase) ? Usb().Replace(s, "$1<serie>") : s;
    }
}

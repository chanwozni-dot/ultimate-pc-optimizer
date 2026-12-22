using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace Upo.Online;

public sealed record Release(Version Version, string Notes, string Page, string? InstallerUrl, string? Sha256, long Size);

/// <summary>Consulta las versiones publicadas en GitHub. Solo descarga e instala cuando la persona lo confirma.</summary>
public sealed class Updater(HttpClient http)
{
    public const string Repository = "chanwozni-dot/ultimate-pc-optimizer";
    private const long MaxSize = 500L << 20;

    /// <summary>null = todavía no hay ninguna versión publicada.</summary>
    public async Task<Release?> LatestAsync(CancellationToken ct = default)
    {
        using var r = await http.GetAsync($"https://api.github.com/repos/{Repository}/releases/latest", ct);
        if (r.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        r.EnsureSuccessStatusCode(); return Parse(await r.Content.ReadAsStringAsync(ct));
    }
    public static Release Parse(string json)
    {
        using var j = JsonDocument.Parse(json); var e = j.RootElement; string S(JsonElement x, string k) => x.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        if (!Version.TryParse(S(e, "tag_name").TrimStart('v'), out var v)) throw new InvalidDataException("La versión publicada no tiene un número válido.");
        var a = e.GetProperty("assets").EnumerateArray().FirstOrDefault(x => S(x, "name").EndsWith("-setup.exe", StringComparison.OrdinalIgnoreCase)); var ok = a.ValueKind == JsonValueKind.Object;
        var url = ok ? S(a, "browser_download_url") : ""; var digest = ok ? S(a, "digest") : "";
        return new(v, S(e, "body"), S(e, "html_url"), url.StartsWith($"https://github.com/{Repository}/releases/download/", StringComparison.OrdinalIgnoreCase) ? url : null, digest.StartsWith("sha256:", StringComparison.Ordinal) && digest.Length == 71 ? digest[7..] : null, ok ? a.GetProperty("size").GetInt64() : 0);
    }
    public static bool IsNewer(Release r, Version current) => Normal(r.Version) > Normal(current);
    private static Version Normal(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    /// <summary>Descarga a una carpeta nueva y comprueba tamaño y huella SHA-256. Si algo no coincide, borra el archivo.</summary>
    public async Task<string> DownloadAsync(Release r, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (r.InstallerUrl is null || r.Sha256 is null) throw new InvalidDataException("Esta versión no publica un instalador con huella verificable.");
        if (r.Size is <= 0 or > MaxSize) throw new InvalidDataException("El tamaño publicado no es válido.");
        var dir = Directory.CreateTempSubdirectory("upo-actualizar-"); var path = Path.Combine(dir.FullName, "UltimatePcOptimizer-setup.exe");
        try
        {
            using var resp = await http.GetAsync(r.InstallerUrl, HttpCompletionOption.ResponseHeadersRead, ct); resp.EnsureSuccessStatusCode();
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); long total = 0;
            await using (var from = await resp.Content.ReadAsStreamAsync(ct)) await using (var to = File.Create(path))
            {
                var b = new byte[81920]; int n;
                while ((n = await from.ReadAsync(b, ct)) > 0) { total += n; if (total > r.Size) throw new InvalidDataException("La descarga supera el tamaño publicado."); hash.AppendData(b, 0, n); await to.WriteAsync(b.AsMemory(0, n), ct); progress?.Report(100.0 * total / r.Size); }
            }
            if (total != r.Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(r.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("La descarga no coincide con la huella publicada. No se instalará.");
            return path;
        }
        catch { dir.Delete(true); throw; }
    }
    /// <summary>Vuelve a comprobar la huella con el archivo bloqueado contra escritura y abre el instalador, que pide permiso por sí mismo.</summary>
    public static void Launch(string path, string sha256)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (!Convert.ToHexString(SHA256.HashData(f)).Equals(sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("El instalador cambió después de descargarse.");
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }
}

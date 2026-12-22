using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Upo.Core;

namespace Upo.Online;

/// <summary>Única clase que sabe crear clientes HTTP. Nada de este proyecto se ejecuta sin que la persona lo pida.</summary>
public static class Http
{
    public static HttpClient Create(TimeSpan timeout) { var c = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = timeout }; c.DefaultRequestHeaders.UserAgent.ParseAdd("UltimatePcOptimizer/1"); return c; }
}

/// <summary>Requisitos publicados en la ficha pública de Steam. Solo se envía el número del juego.</summary>
public sealed partial class SteamStore(HttpClient http)
{
    [GeneratedRegex(@"<li>(.*?)(?=<li>|</li>|</ul>|$)", RegexOptions.Singleline)] private static partial Regex Item();
    [GeneratedRegex(@"<[^>]+>")] private static partial Regex Tag();

    public async Task<GameRequirements?> RequirementsAsync(string appId, CancellationToken ct = default)
    {
        if (appId.Length is 0 or > 12 || !appId.All(char.IsAsciiDigit)) throw new ArgumentException("Identificador de Steam no válido.");
        using var j = JsonDocument.Parse(await http.GetStringAsync($"https://store.steampowered.com/api/appdetails?appids={appId}&l=spanish&filters=basic", ct));
        if (!j.RootElement.TryGetProperty(appId, out var e) || !e.GetProperty("success").GetBoolean() || !e.TryGetProperty("data", out var d) || d.ValueKind != JsonValueKind.Object) return null;
        // Steam devuelve una lista vacía, no un objeto, cuando no hay requisitos.
        if (!d.TryGetProperty("pc_requirements", out var r) || r.ValueKind != JsonValueKind.Object) return null;
        IReadOnlyList<(string, string)> P(string k) => r.TryGetProperty(k, out var v) ? Parse(v.GetString() ?? "") : [];
        var min = P("minimum"); var rec = P("recommended"); return min.Count + rec.Count == 0 ? null : new(d.GetProperty("name").GetString() ?? appId, min, rec, $"https://store.steampowered.com/app/{appId}");
    }
    public static IReadOnlyList<(string, string)> Parse(string html) => Item().Matches(html).Select(m => WebUtility.HtmlDecode(Tag().Replace(m.Groups[1].Value, "")).Replace("\u00AD", "").Replace("\u00A0", " ").Trim())
        .Select(t => t.Split(':', 2)).Where(p => p.Length == 2 && p[0].Length is > 0 and < 40 && p[1].Trim().Length > 0).Select(p => (p[0].Trim().TrimEnd('*').Trim(), p[1].Trim())).ToList();
}

using System.Globalization;
using System.Text.RegularExpressions;
using Upo.Core;

namespace Upo.Optimization;

/// <summary>Compara el juego con este equipo. Orienta; nunca predice FPS.</summary>
public static partial class GameAdvisor
{
    [GeneratedRegex(@"(\d+(?:[.,]\d+)?)\s*(GB|MB|TB)", RegexOptions.IgnoreCase)] private static partial Regex Size();
    public static double? Gb(string? text) => text is not null && Size().Match(text) is { Success: true } m ? double.Parse(m.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture) * (m.Groups[2].Value.ToUpperInvariant() switch { "MB" => 1 / 1024.0, "TB" => 1024, _ => 1 }) : null;
    private static string? Find(IReadOnlyList<(string Label, string Value)> l, params string[] names) => l.FirstOrDefault(x => names.Any(n => x.Label.Contains(n, StringComparison.OrdinalIgnoreCase))).Value;

    public static IReadOnlyList<GameAdvice> Advise(GameDetails d, AuditReport report, GameRequirements? req)
    {
        var l = new List<GameAdvice>(); void A(AdviceKind k, string t, string x) => l.Add(new(k, t, x));
        var profile = HardwareProfile.From(report); var ram = report.Number("mem.installed") ?? report.Number("mem.total"); var free = report.Number("mem.available");
        var gpu = report.Data.Get<GpuInfo>()?.OrderBy(g => g.IsIntegratedHeuristic).ThenByDescending(g => g.DedicatedBytes).FirstOrDefault(); var vram = gpu is null || gpu.IsIntegratedHeuristic ? (double?)null : gpu.DedicatedBytes / 1073741824.0;
        var hdd = d.Disk?.StartsWith("HDD", StringComparison.Ordinal) == true;

        // ---- Limitaciones demostrables ----
        if (req is not null && ram is { } r)
        {
            if (Gb(Find(req.Minimum, "Memor")) is { } min && r + 0.6 < min) A(AdviceKind.Limit, $"Falta memoria: pide {min:0.#} GB y tienes {r:0.#} GB", "Está por debajo del mínimo publicado. Puede no abrirse o ir a tirones; ningún ajuste de Windows lo compensa.");
            else if (Gb(Find(req.Recommended, "Memor")) is { } rec && r + 0.6 < rec) A(AdviceKind.Limit, $"Memoria por debajo de lo recomendado: {rec:0.#} GB", $"Tienes {r:0.#} GB. Cumple el mínimo; cierra navegadores y otros programas antes de jugar.");
            if (string.Join(" ", req.Minimum.Select(x => x.Value)).Contains("SSD", StringComparison.OrdinalIgnoreCase) && hdd) A(AdviceKind.Limit, "La tienda menciona un SSD en los requisitos mínimos", "Este juego está en un disco mecánico. Moverlo a un SSD es lo primero que conviene hacer.");
        }
        if (hdd && !l.Any(x => x.Title.Contains("SSD"))) A(AdviceKind.Limit, "El juego está en un disco mecánico", "Las cargas serán más largas y puede haber tirones al leer escenarios. Moverlo a un SSD ayuda más que cambiar gráficos.");
        if (free is < 4 && ram is not null) A(AdviceKind.Limit, $"Solo había {free:0.#} GB de memoria libre durante el análisis", "Cierra programas antes de jugar.");
        if (profile.IsConstrained && profile.Limits.Count > 0) A(AdviceKind.Info, "Lo que más limita este equipo", string.Join("; ", profile.Limits) + ".");

        // ---- Resolución y calidad: punto de partida según el hardware ----
        if (gpu is not null)
        {
            var res = gpu.IsIntegratedHeuristic ? "1280 × 720" : vram < 3.5 ? "1600 × 900 o 1920 × 1080 con escalado" : vram < 11.5 ? "1920 × 1080" : "2560 × 1440";
            A(AdviceKind.Info, "Resolución para empezar: " + res, $"Punto de partida orientativo para {gpu.Name}. Mide los FPS y ajusta: depende mucho del juego.");
            if (vram is { } v) A(v < 5.5 ? AdviceKind.Reduce : AdviceKind.Keep, v < 5.5 ? "Texturas: bajas o medias" : v < 9.5 ? "Texturas: altas suele ser viable" : "Texturas: puedes mantenerlas altas", $"Tienes {v:0.#} GB de memoria de vídeo. Las texturas consumen memoria, no potencia: si no cabe, aparecen tirones.");
            else A(AdviceKind.Reduce, "Texturas: bajas", "Los gráficos integrados usan la memoria RAM del sistema.");
        }
        var current = d.Settings.ToDictionary(s => s.Key, s => s.Value, StringComparer.OrdinalIgnoreCase);
        var levels = new[] { "Baja", "Media", "Alta", "Épica", "Cinemática" };
        var heavy = new (string Key, string Name)[] { ("sg.ShadowQuality", "Sombras"), ("sg.GlobalIlluminationQuality", "Iluminación global"), ("sg.ReflectionQuality", "Reflejos"), ("sg.EffectsQuality", "Efectos"), ("sg.PostProcessQuality", "Posprocesado") };
        var target = profile.Tier switch { Tier.UltraLow or Tier.Low => 0, Tier.Medium => 2, _ => 3 };
        var known = heavy.Where(h => int.TryParse(current.GetValueOrDefault(h.Key), out _)).ToList();
        foreach (var h in known) { var v = Math.Clamp(int.Parse(current[h.Key]), 0, 4); if (v > target) A(AdviceKind.Reduce, $"{h.Name}: de {levels[v].ToLowerInvariant()} a {levels[target].ToLowerInvariant()}", "Leído de la configuración actual del juego. Es de lo que más carga la GPU. Puedes aplicarlo con el botón «Aplicar gráficos»."); }
        if (known.Count == 0) A(AdviceKind.Reduce, "Si faltan FPS, baja primero sombras, iluminación global, reflejos y niebla volumétrica", "Suelen ser lo que más carga la GPU. " + (d.SettingsFile is null ? "La aplicación no conoce el formato de este juego: cámbialo en su menú." : "Puedes aplicarlo con el botón «Aplicar gráficos»."));
        A(AdviceKind.Keep, "Puedes mantener el filtrado anisotrópico", "Su coste suele ser bajo en gráficas dedicadas.");

        // ---- Tecnologías presentes en los archivos ----
        var nv = gpu?.VendorId == 0x10DE;
        foreach (var t in d.Technologies.Where(t => t.Contains("escalado") || t.Contains("generación") || t.Contains("FSR")))
        {
            var dlss = t.Contains("DLSS"); if (dlss && !nv) { A(AdviceKind.Info, t, "El juego la incluye, pero requiere una gráfica NVIDIA RTX."); continue; }
            A(AdviceKind.Technology, t, (dlss ? "Requiere una NVIDIA RTX. " : "") + (t.Contains("generación") ? "Añade fotogramas interpolados: mejora la fluidez, no la respuesta. Conviene partir de unos 60 FPS." : "Si el menú del juego la ofrece, prueba el modo Calidad: sube FPS a cambio de algo de nitidez."));
        }
        if (d.AntiCheat.Count > 0) A(AdviceKind.Info, "Usa " + string.Join(" y ", d.AntiCheat), "No modifiques sus archivos ni uses herramientas que se inyecten: podrían sancionar tu cuenta.");
        return l;
    }

    /// <summary>Requisito frente a equipo. Los nombres de CPU y GPU no se puntúan: no hay una comparación fiable sin medir.</summary>
    public static IReadOnlyList<(string Label, string Minimum, string Recommended, string Yours)> Table(AuditReport report, GameRequirements req)
    {
        var gpu = report.Data.Get<GpuInfo>()?.OrderBy(g => g.IsIntegratedHeuristic).ThenByDescending(g => g.DedicatedBytes).FirstOrDefault();
        (string, string[], string)[] rows = [("Sistema", ["SO", "OS", "Sistema"], $"{report.Text("os.name")} {report.Text("os.display")}"), ("Procesador", ["Procesador", "Processor"], report.Text("cpu.name")), ("Memoria", ["Memor"], report.Text("mem.installed")), ("Gráficos", ["Gráf", "Graphics"], gpu is null ? "No disponible" : $"{gpu.Name}, {gpu.DedicatedBytes / 1073741824.0:0.#} GB"), ("DirectX", ["DirectX"], gpu?.FeatureLevel ?? "No disponible"), ("Almacenamiento", ["Almacen", "Storage"], "Ya instalado")];
        return rows.Select(x => (x.Item1, Find(req.Minimum, x.Item2) ?? "—", Find(req.Recommended, x.Item2) ?? "—", x.Item3)).Where(x => x.Item2 != "—" || x.Item3 != "—").ToList();
    }
}

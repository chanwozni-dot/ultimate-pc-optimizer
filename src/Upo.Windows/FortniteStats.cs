using System.Globalization;
using System.Text.RegularExpressions;

namespace Upo.Windows;

/// <summary>Una partida medida por el propio Fortnite: fecha, FPS medios, fotogramas y tirones por minuto.</summary>
public sealed record FortniteMatch(DateTimeOffset At, double AvgFps, int Frames, double HitchesPerMinute, string File);

/// <summary>
/// Lee los FPS reales que Fortnite anota en su registro al terminar cada partida
/// (línea «LogFortPerformance: Display: Overall: N frames, X hitches/min, Y avg FPS»).
/// Solo lee archivos de texto del usuario; no toca el juego.
/// </summary>
public static partial class FortniteStats
{
    public static string DefaultLogsDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FortniteGame", "Saved", "Logs");

    [GeneratedRegex(@"LogFortPerformance: Display: Overall: (\d+) frames, ([\d.,]+) hitches/min, ([\d.,]+) avg FPS", RegexOptions.CultureInvariant)]
    private static partial Regex Overall();

    [GeneratedRegex(@"^\[(\d{4}\.\d{2}\.\d{2}-\d{2}\.\d{2}\.\d{2}):\d{3}\]", RegexOptions.CultureInvariant)]
    private static partial Regex Stamp();

    /// <summary>Partidas encontradas en los registros, de la más reciente a la más vieja.</summary>
    public static IReadOnlyList<FortniteMatch> History(string? logsDir = null, int max = 25)
    {
        var dir = logsDir ?? DefaultLogsDir;
        var matches = new List<FortniteMatch>();
        try
        {
            if (!Directory.Exists(dir)) return matches;
            foreach (var file in Directory.EnumerateFiles(dir, "FortniteGame*.log"))
            {
                string[] lines;
                try { lines = File.ReadAllLines(file); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
                foreach (var line in lines)
                {
                    var m = Overall().Match(line);
                    if (!m.Success) continue;
                    var s = Stamp().Match(line);
                    var at = s.Success && DateTime.TryParseExact(s.Groups[1].Value, "yyyy.MM.dd-HH.mm.ss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var utc)
                        ? new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToLocalTime()
                        : DateTimeOffset.MinValue;
                    if (!int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var frames)) continue;
                    if (!TryNumber(m.Groups[2].Value, out var hitches) || !TryNumber(m.Groups[3].Value, out var fps)) continue;
                    matches.Add(new(at, fps, frames, hitches, Path.GetFileName(file)));
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return matches.OrderByDescending(x => x.At).Take(max).ToList();
    }

    private static bool TryNumber(string text, out double value) =>
        double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
}

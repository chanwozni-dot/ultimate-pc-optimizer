using System.Globalization;

namespace Upo.FrameGen;

/// <summary>Opciones de línea de comandos de Upo.FrameGen.exe. Las usa la interfaz de Ultimate PC Optimizer y las pruebas.</summary>
public sealed record LaunchOptions(long Hwnd, string StatsPath, int Seconds = 0, int Multiplier = 2, string? WindowName = null, int ParentPid = 0, int Pid = 0)
{
    public const int DefaultMultiplier = 2;

    public static LaunchOptions Parse(string[] args)
    {
        long? hwnd = null; string? stats = null; var seconds = 0; var multiplier = DefaultMultiplier; string? name = null; var parent = 0; var pid = 0;
        for (var i = 0; i < args.Length; i++)
        {
            var a = args[i];
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"Falta el valor de {a}.");
            switch (a)
            {
                case "--hwnd": hwnd = ParseHandle(Next()); break;
                case "--stats": stats = Next(); break;
                case "--seconds": seconds = ParseInt(Next(), a, 0, 86400); break;
                case "--mult": multiplier = ParseInt(Next(), a, FramePacer.MinMultiplier, FramePacer.MaxMultiplier); break;
                case "--name": name = Next(); break;
                case "--parent": parent = ParseInt(Next(), a, 1, int.MaxValue); break;
                case "--pid": pid = ParseInt(Next(), a, 1, int.MaxValue); break;
                default: throw new ArgumentException($"Opción desconocida: {a}.");
            }
        }
        if (hwnd is null or 0) throw new ArgumentException("Falta --hwnd con la ventana que se quiere capturar.");
        if (string.IsNullOrWhiteSpace(stats)) throw new ArgumentException("Falta --stats con el archivo donde se escriben el estado y los FPS.");
        return new LaunchOptions(hwnd.Value, stats, seconds, multiplier, name, parent, pid);
    }

    /// <summary>Acepta 0x1234 o 1234 (hexadecimal con prefijo 0x, o decimal).</summary>
    public static long ParseHandle(string text)
    {
        var t = text.Trim();
        if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return long.TryParse(t[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex) ? hex : throw new ArgumentException($"Ventana inválida: {text}.");
        return long.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out var dec) ? dec : throw new ArgumentException($"Ventana inválida: {text}.");
    }

    private static int ParseInt(string text, string option, int min, int max) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && v >= min && v <= max
            ? v : throw new ArgumentException($"Valor inválido para {option}: {text} (entre {min} y {max}).");
}

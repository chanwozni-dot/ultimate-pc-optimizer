using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Upo.Core;

namespace Upo.Windows;

public enum GameConfigKind { Unreal, GtaV, RocketLeague }

/// <summary>
/// Opciones gráficas que el propio juego guarda en la carpeta del usuario; son las mismas de su menú. Nunca toca archivos del juego.
/// Solo cambia valores que ya existen. Dirección: ruta|sección|clave.
/// </summary>
public sealed partial class GameConfigHandler(string? localAppData = null, string? documents = null) : ISettingHandler
{
    private readonly string _local = localAppData ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), _docs = documents ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    public const string GtaPath = @"Rockstar Games\GTA V\settings.xml", RocketPath = @"My Games\Rocket League\TAGame\Config\TASystemSettings.ini";
    private static readonly string[] Unreal = ["ResolutionQuality", "ViewDistanceQuality", "AntiAliasingQuality", "ShadowQuality", "GlobalIlluminationQuality", "ReflectionQuality", "PostProcessQuality", "TextureQuality", "EffectsQuality", "FoliageQuality", "ShadingQuality", "LandscapeQuality"];
    private static readonly string[] Gta = ["Tessellation", "ShadowQuality", "ReflectionQuality", "ReflectionMSAA", "SSAO", "MSAA", "TextureQuality", "ParticleQuality", "WaterQuality", "GrassQuality", "ShaderQuality", "PostFX", "UltraShadows_Enabled", "Shadow_LongShadows", "CityDensity"];
    private static readonly string[] Rocket = ["DynamicShadows", "AmbientOcclusion", "DepthOfField", "Bloom", "bAllowLightShafts", "LensFlares", "MotionBlur", "bAllowHighQualityMaterials", "DetailMode"];
    // Valorant guarda sus ajustes en la cuenta y usa un antitrampas muy estricto; el editor y el lanzador no son juegos.
    [GeneratedRegex(@"^(?!VALORANT\\|UnrealEngine\\|EpicGamesLauncher\\)([^\\/:|]+)\\Saved\\Config\\(Windows|WindowsNoEditor|WindowsClient|WinGDK)\\GameUserSettings\.ini$", RegexOptions.IgnoreCase)] private static partial Regex UnrealPath();
    [GeneratedRegex(@"^(\d{1,4}(\.\d{1,6})?|true|false)$", RegexOptions.IgnoreCase)] private static partial Regex Value();

    public string Kind => "game-config";
    public GameConfigKind? KindOf(string path)
    {
        if (path.Contains("..") || path.Contains('/')) return null;
        if (path.Equals(Path.Combine(_docs, GtaPath), StringComparison.OrdinalIgnoreCase)) return GameConfigKind.GtaV;
        if (path.Equals(Path.Combine(_docs, RocketPath), StringComparison.OrdinalIgnoreCase)) return GameConfigKind.RocketLeague;
        return path.StartsWith(_local + "\\", StringComparison.OrdinalIgnoreCase) && UnrealPath().IsMatch(path[(_local.Length + 1)..]) ? GameConfigKind.Unreal : null;
    }
    public static string Address(GameConfigKind kind, string path, string key) => kind switch { GameConfigKind.Unreal => $"{path}|ScalabilityGroups|sg.{key}", GameConfigKind.GtaV => $"{path}|graphics|{key}", _ => $"{path}|SystemSettings|{key}" };
    public bool IsAllowed(string a) => a.Split('|') is [var path, _, var key] && KindOf(path) is { } k && (k switch { GameConfigKind.Unreal => Unreal, GameConfigKind.GtaV => Gta, _ => Rocket }).Contains(k == GameConfigKind.Unreal && key.StartsWith("sg.", StringComparison.Ordinal) ? key[3..] : key) && Address(k, path, k == GameConfigKind.Unreal ? key[3..] : key) == a;

    /// <summary>El juego sobrescribe su configuración al cerrarse: con él abierto, el cambio se perdería.</summary>
    public bool IsRunning(string path)
    {
        var name = KindOf(path) switch { GameConfigKind.GtaV => "GTA5", GameConfigKind.RocketLeague => "RocketLeague", GameConfigKind.Unreal => UnrealPath().Match(path[(_local.Length + 1)..]).Groups[1].Value, _ => "" };
        if (name.Length == 0) return false; var all = Process.GetProcesses();
        try { return all.Any(p => p.ProcessName.Equals(name, StringComparison.OrdinalIgnoreCase) || p.ProcessName.StartsWith(name + "-Win", StringComparison.OrdinalIgnoreCase) || p.ProcessName.StartsWith(name + "-WinGDK", StringComparison.OrdinalIgnoreCase)); } finally { foreach (var p in all) p.Dispose(); }
    }

    // Unreal guarda en UTF-16 cuando hay caracteres especiales. Sin marca se usa Latin1, que conserva cada byte.
    private static (string Text, Encoding Encoding) Load(string path)
    {
        if (new FileInfo(path) is { Length: > 4 << 20 }) throw new InvalidDataException("El archivo de configuración es demasiado grande.");
        var b = File.ReadAllBytes(path); Encoding e = b is [0xFF, 0xFE, ..] ? new UnicodeEncoding(false, true) : b is [0xEF, 0xBB, 0xBF, ..] ? new UTF8Encoding(true) : Encoding.Latin1; var skip = e.Preamble.Length;
        return (e.GetString(b, skip, b.Length - skip), e);
    }
    private static Group? Find(string text, string address)
    {
        var p = address.Split('|'); var xml = p[1] == "graphics"; var k = Regex.Escape(p[2]);
        var s = Regex.Match(text, xml ? @"<graphics>(.*?)</graphics>" : $@"^\[{Regex.Escape(p[1])}\][ \t]*\r?$(.*?)(?=^\[|\z)", RegexOptions.Singleline | RegexOptions.Multiline); if (!s.Success) return null;
        var body = s.Groups[1]; var m = new Regex(xml ? $@"<{k} value=""([^""]*)""" : $@"^{k}=([^\r\n]*)", RegexOptions.Multiline).Match(text, body.Index, body.Length); return m.Success ? m.Groups[1] : null;
    }
    private static string Normal(string v) => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d.ToString("0.######", CultureInfo.InvariantCulture) : v.Trim().ToLowerInvariant();

    public SettingValue Read(string a) { var path = a.Split('|')[0]; return File.Exists(path) && Find(Load(path).Text, a) is { } g ? SettingValue.Text(Normal(g.Value)) : SettingValue.Missing; }
    public void Write(string a, SettingValue v)
    {
        if (!IsAllowed(a) || v.Data is null || !Value().IsMatch(v.Data)) throw new InvalidOperationException("Destino o valor no permitido.");
        var path = a.Split('|')[0]; if (IsRunning(path)) throw new InvalidOperationException("Cierra el juego antes de cambiar su configuración.");
        var att = File.GetAttributes(path); if ((att & FileAttributes.ReadOnly) != 0) throw new InvalidOperationException("El archivo está marcado como solo lectura. No se cambia porque quizá lo bloqueaste a propósito."); if ((att & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("El archivo es un enlace a otra ubicación.");
        var (text, enc) = Load(path); var g = Find(text, a) ?? throw new InvalidOperationException("El juego ya no guarda esa opción.");
        // Se respeta el formato con que escribe cada juego: decimales y mayúsculas.
        var value = v.Data; if (g.Value.Contains('.') && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) value = d.ToString("F6", CultureInfo.InvariantCulture); else if (g.Value.StartsWith('T') || g.Value.StartsWith('F')) value = char.ToUpperInvariant(value[0]) + value[1..];
        var temp = path + ".upo.tmp";
        try { File.WriteAllBytes(temp, [.. enc.Preamble, .. enc.GetBytes(string.Concat(text.AsSpan(0, g.Index), value, text.AsSpan(g.Index + g.Length)))]); File.Replace(temp, path, null); } finally { File.Delete(temp); }
    }
}

using System.Globalization;
using Upo.Core;
using Upo.Windows;

namespace Upo.Optimization;

public enum GamePreset { Performance, Balanced, Quality }

/// <summary>Convierte un nivel gráfico en cambios concretos y reversibles sobre la configuración del juego.</summary>
public static class GamePresets
{
    public static string Name(GamePreset p) => p switch { GamePreset.Performance => "Máximo rendimiento", GamePreset.Balanced => "Equilibrado", _ => "Calidad" };
    public static GamePreset Recommended(AuditReport r) => HardwareProfile.From(r).Tier switch { Tier.UltraLow or Tier.Low => GamePreset.Performance, Tier.High => GamePreset.Quality, _ => GamePreset.Balanced };
    private static readonly Dictionary<string, string> Labels = new()
    {
        ["ResolutionQuality"] = "Escala de resolución", ["ViewDistanceQuality"] = "Distancia de visión", ["AntiAliasingQuality"] = "Suavizado", ["ShadowQuality"] = "Sombras", ["GlobalIlluminationQuality"] = "Iluminación global", ["ReflectionQuality"] = "Reflejos", ["PostProcessQuality"] = "Posprocesado", ["TextureQuality"] = "Texturas", ["EffectsQuality"] = "Efectos", ["FoliageQuality"] = "Vegetación", ["ShadingQuality"] = "Sombreado", ["LandscapeQuality"] = "Terreno",
        ["Tessellation"] = "Teselación", ["ReflectionMSAA"] = "Suavizado de reflejos", ["SSAO"] = "Oclusión ambiental", ["MSAA"] = "MSAA", ["ParticleQuality"] = "Partículas", ["WaterQuality"] = "Agua", ["GrassQuality"] = "Hierba", ["ShaderQuality"] = "Sombreadores", ["PostFX"] = "Posprocesado", ["UltraShadows_Enabled"] = "Sombras en alta resolución", ["Shadow_LongShadows"] = "Sombras largas", ["CityDensity"] = "Densidad de población",
        ["DynamicShadows"] = "Sombras dinámicas", ["AmbientOcclusion"] = "Oclusión ambiental", ["DepthOfField"] = "Profundidad de campo", ["Bloom"] = "Resplandor", ["bAllowLightShafts"] = "Rayos de luz", ["LensFlares"] = "Destellos", ["MotionBlur"] = "Desenfoque de movimiento", ["bAllowHighQualityMaterials"] = "Materiales de alta calidad", ["DetailMode"] = "Detalle del mundo"
    };

    private static (string Key, string Target)[] Targets(GameConfigKind kind, GamePreset p, AuditReport r)
    {
        var gpu = r.Data.Get<GpuInfo>()?.OrderBy(g => g.IsIntegratedHeuristic).ThenByDescending(g => g.DedicatedBytes).FirstOrDefault(); var shared = gpu?.IsIntegratedHeuristic == true; var gb = gpu is null || shared ? 0 : gpu.DedicatedBytes / 1073741824.0;
        string V(string low, string mid, string high) => p switch { GamePreset.Performance => low, GamePreset.Balanced => mid, _ => high };
        switch (kind)
        {
            case GameConfigKind.Unreal:
                // Bajar la resolución interna es lo que más alivia a unos gráficos integrados; el juego la reescala a la pantalla.
                var scale = p == GamePreset.Performance ? shared ? "60" : gb is > 0 and < 3.5 ? "70" : "100" : p == GamePreset.Balanced && shared ? "75" : "100";
                var textures = gpu is null ? V("0", "1", "2") : shared || gb < 3.5 ? "0" : gb < 5.5 ? "1" : gb < 9.5 ? "2" : "3";
                return [("ResolutionQuality", scale), ("TextureQuality", textures), ("ViewDistanceQuality", V("1", "2", "3")), ("AntiAliasingQuality", V("1", "2", "3")), .. new[] { "ShadowQuality", "GlobalIlluminationQuality", "ReflectionQuality", "PostProcessQuality", "EffectsQuality", "FoliageQuality", "ShadingQuality", "LandscapeQuality" }.Select(k => (k, V("0", "1", "3")))];
            case GameConfigKind.GtaV:
                return [("ShadowQuality", V("1", "2", "3")), ("TextureQuality", gpu is null ? V("0", "1", "1") : shared || gb < 2.5 ? "0" : gb < 3.5 ? "1" : "2"), .. new[] { "Tessellation", "ReflectionQuality", "SSAO", "ParticleQuality", "WaterQuality", "GrassQuality", "ShaderQuality", "PostFX" }.Select(k => (k, V("0", "1", k is "WaterQuality" or "ShaderQuality" ? "1" : "2"))), ("ReflectionMSAA", "0"), ("MSAA", "0"), ("UltraShadows_Enabled", "false"), ("Shadow_LongShadows", "false"), ("CityDensity", V("0.5", "0.8", "1"))];
            default:
                return [("DynamicShadows", V("false", "true", "true")), ("AmbientOcclusion", V("false", "false", "true")), ("DepthOfField", "false"), ("MotionBlur", "false"), ("Bloom", V("false", "true", "true")), ("bAllowLightShafts", V("false", "true", "true")), ("LensFlares", V("false", "false", "true")), ("bAllowHighQualityMaterials", V("false", "true", "true")), ("DetailMode", V("0", "1", "2"))];
        }
    }

    /// <summary>null si no se conoce el formato de este juego o todavía no creó su archivo.</summary>
    public static Core.Optimization? Build(GameDetails d, GamePreset preset, AuditReport report, GameConfigHandler handler)
    {
        if (d.SettingsFile is not { } file || handler.KindOf(file) is not { } kind) return null;
        var changes = new List<SettingChange>(); var before = new List<string>(); var after = new List<string>(); var known = 0;
        static double? Num(string s) => s == "true" ? 1 : s == "false" ? 0 : double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
        foreach (var (key, target) in Targets(kind, preset, report))
        {
            var a = GameConfigHandler.Address(kind, file, key); var now = handler.Read(a); if (now.Kind == ValueKind.Missing || Num(now.Data!) is not { } n) continue; known++;
            // En Unreal, escala 0 significa «la que decida el juego». Solo «Calidad» sube opciones: si alguien bajó una, se respeta.
            if (key == "ResolutionQuality" && n == 0) { if (target == "100") continue; n = 100; }
            var t = Num(target)!.Value; if (n == t || preset != GamePreset.Quality && n < t) continue;
            changes.Add(new(handler.Kind, a, now, SettingValue.Text(target))); before.Add($"{Labels[key]} {now.Data}"); after.Add($"{Labels[key]} {target}");
        }
        if (known == 0) return null;
        var id = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(file.ToUpperInvariant())))[..10].ToLowerInvariant();
        var def = new OptimizationDefinition
        {
            Id = $"game.graphics.{id}", Name = $"{d.Game.Name}: gráficos en «{Name(preset)}»", Category = Category.Videojuegos, Description = "Cambia las opciones gráficas que el juego guarda en tu carpeta de usuario.", Reason = "Son las opciones que más cargan la gráfica y el procesador.",
            Benefit = preset == GamePreset.Quality ? "Mejor imagen si el equipo tiene margen." : "Menos carga gráfica. Mide los FPS antes y después para saber cuánto ganas.", BenefitLevel = BenefitLevel.Significant, Risks = "Cambia el aspecto del juego. Si el juego sincroniza sus ajustes en la nube, puede restaurarlos.", Compatibility = "Unreal Engine, GTA V Legacy y Rocket League", Requirements = "Juego cerrado", Restart = RestartNeed.AppRestart,
            ApplyMethod = "Edita solo los valores existentes del archivo de configuración del usuario.", VerifyMethod = "Se vuelve a leer el archivo y se compara.", Documentation = "https://dev.epicgames.com/documentation/unreal-engine/scalability-reference-for-unreal-engine", Evidence = kind == GameConfigKind.Unreal ? Evidence.Official : Evidence.Community
        };
        return new(def, changes.Count == 0 ? FindingState.AlreadyOptimal : FindingState.Opportunity, string.Join(", ", before), string.Join(", ", after), changes.Count == 0 ? "Ya está en ese nivel o por debajo." : $"{changes.Count} opciones cambian.", changes);
    }
}

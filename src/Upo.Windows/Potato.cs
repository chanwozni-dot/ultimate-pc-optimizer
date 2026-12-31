using System.ComponentModel;
using System.Diagnostics;
using System.Security;
using System.Text.Json;
using Microsoft.Win32;

namespace Upo.Windows;

/// <summary>Un valor que el modo Potato escribe en la configuración del juego.</summary>
public sealed record PotatoChange(string Section, string Key, string Value, string Name);

/// <summary>Resultado de aplicar el modo Potato. Changed cuenta los valores que cambian; AlreadyOk, los que ya estaban así.</summary>
public sealed record PotatoApplyResult(string ConfigPath, string InstallPath, int Changed, int AlreadyOk, string BackupPath, IReadOnlyList<string> Notes);

/// <summary>Un valor del registro que se cambió y su valor anterior (null si no existía).</summary>
public sealed record RegistryBackup(string Key, string Name, string? OldValue);

/// <summary>Lo necesario para restaurar: fecha, archivo de configuración y copia exacta original. Extreme indica si se aplicó el perfil Potato extremo.</summary>
public sealed record PotatoState(DateTimeOffset At, string Game, string ConfigPath, string BackupPath, bool EngineApplied = false, bool EngineExisted = false, bool WinApplied = false, bool Extreme = false);

/// <summary>
/// Modo Potato para Fortnite: busca el juego, deja todos los ajustes gráficos en el mínimo y suma capas seguras de FPS.
/// Solo escribe valores que el propio Fortnite guarda (GameUserSettings.ini, Engine.ini), ajustes de Windows del usuario
/// para los ejecutables de Fortnite y la prioridad del proceso mientras juega. No toca archivos de la instalación ni binarios.
/// </summary>
public sealed class FortnitePotato(string configPath, string statePath, string backupPath, string? enginePath = null, string? engineBackupPath = null, string? winStatePath = null, bool system = true, bool checkGame = true)
{
    public const string GameName = "FortNite";
    private const string GameSection = "[/Script/FortniteGame.FortGameUserSettings]", ScaleSection = "[ScalabilityGroups]", EngineSection = "[SystemSettings]", PerformanceSection = "[PerformanceMode]";
    private const string CatalogId = "4fe75bbc5a674f4f9b356b5c90567da5";

    private static string DataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UltimatePcOptimizer");
    public static string DefaultConfigPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FortniteGame", "Saved", "Config", "WindowsClient", "GameUserSettings.ini");
    public static string DefaultEnginePath => Path.Combine(Path.GetDirectoryName(DefaultConfigPath)!, "Engine.ini");
    public static string DefaultStatePath => Path.Combine(DataDir, "potato-fortnite.json");
    public static string DefaultBackupPath => Path.Combine(DataDir, "potato", "Fortnite-GameUserSettings.ini.bak");
    public static string DefaultEngineBackupPath => Path.Combine(DataDir, "potato", "Fortnite-Engine.ini.bak");
    public static string DefaultWinStatePath => Path.Combine(DataDir, "potato-fortnite-windows.json");
    public static FortnitePotato CreateDefault() => new(DefaultConfigPath, DefaultStatePath, DefaultBackupPath, DefaultEnginePath, DefaultEngineBackupPath, DefaultWinStatePath, true);

    private string Engine => enginePath ?? DefaultEnginePath;
    private string EngineBackup => engineBackupPath ?? DefaultEngineBackupPath;
    private string WinState => winStatePath ?? DefaultWinStatePath;

    /// <summary>Todo lo que escribe el modo Potato. Solo valores enteros, booleanos y porcentajes: nada de nombres internos que puedan cambiar entre versiones.</summary>
    public static readonly IReadOnlyList<PotatoChange> Changes =
    [
        new(GameSection, "bShowGrass", "False", "Quitar el pasto del terreno"),
        new(GameSection, "bMotionBlur", "False", "Quitar el desenfoque de movimiento"),
        new(GameSection, "bAllowUIParallax", "False", "Quitar el paralaje de los menús"),
        new(GameSection, "bUseVSync", "False", "Sincronización vertical desactivada"),
        new(GameSection, "bUseDynamicResolution", "True", "Resolución dinámica activada"),
        new(GameSection, "bStopRenderingInBackground", "True", "No dibujar cuando el juego no está en primer plano"),
        new(GameSection, "bUseNanite", "False", "Nanite desactivado"),
        new(GameSection, "bEnableDLSSFrameGeneration", "False", "Generación de fotogramas desactivada"),
        new(GameSection, "b120FpsMode", "False", "Modo de 120 FPS desactivado"),
        new(GameSection, "DesiredGlobalIlluminationQuality", "0", "Iluminación global al mínimo"),
        new(GameSection, "DesiredReflectionQuality", "0", "Reflejos al mínimo"),
        new(GameSection, "PreNaniteGlobalIlluminationQuality", "0", "Iluminación global previa a Nanite al mínimo"),
        new(GameSection, "PreNaniteReflectionQuality", "0", "Reflejos previos a Nanite al mínimo"),
        new(GameSection, "PotentiallyUpscaledResolutionQuality", "50.000000", "Resolución 3D al 50 % cuando el juego escala la imagen"),
        new(GameSection, "NeverUpscaledResolutionQuality", "50.000000", "Resolución 3D al 50 % cuando el juego no escala la imagen"),
        new(GameSection, "FrameRateLimit", "0.000000", "Sin tope de FPS mientras juegas (el juego da todo lo que puede)"),
        new(GameSection, "FrontendFrameRateLimit", "60", "Límite de 60 FPS en los menús"),
        new(GameSection, "bAllowDownloadHighResMips", "False", "No descargar texturas de alta resolución (menos VRAM)"),
        new(GameSection, "bIsEnergySavingEnabledIdle", "True", "Ahorro de energía cuando estás quieto"),
        new(GameSection, "bIsEnergySavingEnabledFocusLoss", "True", "Ahorro de energía cuando el juego pierde el foco"),
        new(GameSection, "LowInputLatencyModeIsEnabled", "True", "Modo de baja latencia activado"),
        new(ScaleSection, "sg.ResolutionQuality", "50", "Resolución 3D al 50 %"),
        new(ScaleSection, "sg.ViewDistanceQuality", "0", "Distancia de dibujado al mínimo"),
        new(ScaleSection, "sg.AntiAliasingQuality", "0", "Antialiasing desactivado"),
        new(ScaleSection, "sg.ShadowQuality", "0", "Sombras al mínimo"),
        new(ScaleSection, "sg.GlobalIlluminationQuality", "0", "Iluminación global al mínimo"),
        new(ScaleSection, "sg.ReflectionQuality", "0", "Reflejos al mínimo"),
        new(ScaleSection, "sg.PostProcessQuality", "0", "Procesado de imagen al mínimo"),
        new(ScaleSection, "sg.TextureQuality", "0", "Texturas al mínimo"),
        new(ScaleSection, "sg.EffectsQuality", "0", "Efectos al mínimo"),
        new(ScaleSection, "sg.FoliageQuality", "0", "Vegetación al mínimo"),
        new(ScaleSection, "sg.ShadingQuality", "0", "Sombreado al mínimo"),
        new(ScaleSection, "sg.LandscapeQuality", "0", "Terreno al mínimo"),
    ];

    /// <summary>Valores extra que el motor lee de Engine.ini. Si una versión del juego ignora una clave, no pasa nada.</summary>
    public static readonly IReadOnlyList<PotatoChange> EngineChanges =
    [
        new(EngineSection, "r.AntiAliasingMethod", "0", "Antialiasing del motor desactivado"),
        new(EngineSection, "r.MotionBlurQuality", "0", "Desenfoque de movimiento extra desactivado"),
        new(EngineSection, "r.DepthOfFieldQuality", "0", "Desenfoque de fondo desactivado"),
        new(EngineSection, "r.BloomQuality", "0", "Brillo (bloom) desactivado"),
        new(EngineSection, "r.LensFlareQuality", "0", "Destellos de lente desactivados"),
        new(EngineSection, "r.SceneColorFringeQuality", "0", "Aberración de color desactivada"),
        new(EngineSection, "r.VolumetricFog", "0", "Niebla volumétrica desactivada"),
        new(EngineSection, "r.LightShaftQuality", "0", "Rayos de luz desactivados"),
        new(EngineSection, "r.SSR.Quality", "0", "Reflejos en pantalla desactivados"),
        new(EngineSection, "r.Shadow.Virtual.Enable", "0", "Sombras virtuales desactivadas"),
        new(EngineSection, "r.FastBlurThreshold", "0", "Desenfoque rápido desactivado"),
        new(EngineSection, "r.OneFrameThreadLag", "0", "Un fotograma menos de espera entre CPU y GPU"),
        new(EngineSection, "r.Streaming.LimitPoolSizeToVRAM", "1", "Memoria de texturas limitada a la VRAM"),
    ];

    /// <summary>Ajustes de motor que solo añade el perfil Potato extremo: follaje, LOD, sombras, niebla, streaming y DX12 apagado.</summary>
    private static readonly PotatoChange[] ExtremeEngineExtra =
    [
        new(EngineSection, "grass.DensityScale", "0", "Pasto a densidad cero"),
        new(EngineSection, "grass.Enable", "0", "Pasto desactivado"),
        new(EngineSection, "grass.MaxInstancesPerComponent", "0", "Sin instancias de pasto"),
        new(EngineSection, "grass.MaxAsyncTasks", "0", "Sin tareas de pasto en segundo plano"),
        new(EngineSection, "grass.DiscardDataOnLoad", "true", "Descartar los datos de pasto al cargar"),
        new(EngineSection, "grass.CullDistanceScale", "0.25", "Pasto descartado más cerca"),
        new(EngineSection, "foliage.DensityScale", "0", "Follaje a densidad cero"),
        new(EngineSection, "foliage.CullDistanceScale", "0.25", "Follaje descartado más cerca"),
        new(EngineSection, "foliage.DitheredLOD", "0", "LOD de follaje sin transición"),
        new(EngineSection, "foliage.CullAll", "1", "Follaje descartado a lo agresivo"),
        new(EngineSection, "r.ViewDistanceScale", "0.5", "Distancia de dibujado extra corta"),
        new(EngineSection, "r.StaticMeshLODDistanceScale", "2", "LOD estático antes"),
        new(EngineSection, "r.SkeletalMeshLODBias", "2", "LOD de personajes más bajo"),
        new(EngineSection, "r.DetailMode", "0", "Detalle al mínimo"),
        new(EngineSection, "r.MaterialQualityLevel", "0", "Materiales de baja calidad"),
        new(EngineSection, "r.ShadowQuality", "0", "Sombras desactivadas"),
        new(EngineSection, "r.Shadow.MaxResolution", "1", "Resolución de sombra mínima"),
        new(EngineSection, "r.Shadow.DistanceScale", "0.01", "Distancia de sombra mínima"),
        new(EngineSection, "r.Shadow.PerObject", "0", "Sombras por objeto desactivadas"),
        new(EngineSection, "r.Shadow.CSM.MaxCascades", "1", "Una sola cascada de sombras"),
        new(EngineSection, "r.DistanceFieldShadowing", "0", "Sombras de campo de distancia desactivadas"),
        new(EngineSection, "r.DistanceFieldAO", "0", "Oclusión ambiental de campo de distancia desactivada"),
        new(EngineSection, "r.ContactShadows", "0", "Sombras de contacto desactivadas"),
        new(EngineSection, "r.AmbientOcclusionLevels", "0", "Oclusión ambiental desactivada"),
        new(EngineSection, "r.LightFunctionQuality", "0", "Funciones de luz al mínimo"),
        new(EngineSection, "r.Fog", "0", "Niebla desactivada"),
        new(EngineSection, "r.VolumetricCloud", "0", "Nubes volumétricas desactivadas"),
        new(EngineSection, "r.HZBOcclusion", "0", "Oclusión HZB desactivada"),
        new(EngineSection, "r.EyeAdaptationQuality", "0", "Adaptación del ojo al mínimo"),
        new(EngineSection, "r.Tonemapper.Quality", "0", "Tonemapper al mínimo"),
        new(EngineSection, "r.Tonemapper.GrainQuantization", "0", "Grano del tonemapper desactivado"),
        new(EngineSection, "r.RefractionQuality", "0", "Refracción desactivada"),
        new(EngineSection, "r.MaxAnisotropy", "0", "Filtrado anisotrópico desactivado"),
        new(EngineSection, "r.EmitterSpawnRateScale", "0", "Emisores de partículas al mínimo"),
        new(EngineSection, "FX.MaxCPUParticlesPerEmitter", "0", "Partículas de CPU al mínimo"),
        new(EngineSection, "r.RenderTargetPoolMin", "400", "Pool de render targets al mínimo"),
        new(EngineSection, "r.Streaming.MipBias", "2", "Mips de textura más bajos"),
        new(EngineSection, "r.Streaming.PoolSize", "512", "Pool de streaming de texturas mínimo"),
        new(EngineSection, "r.SSGI.Enable", "0", "SSGI desactivado"),
        new(EngineSection, "r.Nanite", "0", "Nanite desactivado (DX12)"),
        new(EngineSection, "r.Nanite.ProjectEnabled", "0", "Proyecto sin Nanite (DX12)"),
        new(EngineSection, "r.RayTracing", "0", "Ray tracing desactivado (DX12)"),
        new(EngineSection, "r.Lumen.DiffuseIndirect.Allow", "0", "Lumen indirecto desactivado (DX12)"),
        new(EngineSection, "r.Lumen.Reflections.Allow", "0", "Lumen de reflejos desactivado (DX12)"),
    ];

    /// <summary>Todo lo que escribe el perfil Potato extremo en Engine.ini: lo de EngineChanges más ExtremeEngineExtra.</summary>
    public static readonly IReadOnlyList<PotatoChange> ExtremeEngineChanges = [.. EngineChanges, .. ExtremeEngineExtra];

    /// <summary>Perfil Potato extremo: el modo Potato normal más salida 1280x720, resolución 3D al 33 %, tope de 60 FPS, mallas Low y recortes extra. Pensado para equipos muy flojos que necesitan 60 FPS mínimos.</summary>
    public static readonly IReadOnlyList<PotatoChange> ExtremeChanges = BuildExtremeChanges();

    private static IReadOnlyList<PotatoChange> BuildExtremeChanges()
    {
        var list = Changes.Select(c => c.Key switch
        {
            "FrameRateLimit" => c with { Value = "60.000000", Name = "Tope de 60 FPS (objetivo de la resolución dinámica)" },
            "PotentiallyUpscaledResolutionQuality" => c with { Value = "33.000000", Name = "Resolución 3D al 33 % cuando el juego escala la imagen" },
            "NeverUpscaledResolutionQuality" => c with { Value = "33.000000", Name = "Resolución 3D al 33 % cuando el juego no escala la imagen" },
            "sg.ResolutionQuality" => c with { Value = "33", Name = "Resolución 3D al 33 %" },
            _ => c,
        }).ToList();
        list.AddRange(
        [
            new(GameSection, "ResolutionSizeX", "1280", "Resolución de salida: 1280 de ancho (720p)"),
            new(GameSection, "ResolutionSizeY", "720", "Resolución de salida: 720 de alto (720p)"),
            new(GameSection, "LastUserConfirmedResolutionSizeX", "1280", "Resolución confirmada: 1280 de ancho"),
            new(GameSection, "LastUserConfirmedResolutionSizeY", "720", "Resolución confirmada: 720 de alto"),
            new(GameSection, "DesiredScreenWidth", "1280", "Resolución deseada: 1280 de ancho"),
            new(GameSection, "DesiredScreenHeight", "720", "Resolución deseada: 720 de alto"),
            new(GameSection, "LastUserConfirmedDesiredScreenWidth", "1280", "Resolución deseada confirmada: 1280 de ancho"),
            new(GameSection, "LastUserConfirmedDesiredScreenHeight", "720", "Resolución deseada confirmada: 720 de alto"),
            new(GameSection, "FullscreenMode", "0", "Pantalla completa exclusiva"),
            new(GameSection, "LastConfirmedFullscreenMode", "0", "Pantalla completa exclusiva confirmada"),
            new(GameSection, "PreferredFullscreenMode", "0", "Pantalla completa exclusiva preferida"),
            new(GameSection, "bSmoothFrameRate", "False", "Quitar el suavizado de fotogramas"),
            new(GameSection, "bDisableMouseAcceleration", "True", "Quitar la aceleración del ratón"),
            new(GameSection, "bUseGPUCrashDebugging", "False", "Diagnóstico de errores de GPU desactivado"),
            new(GameSection, "bUseHDRDisplayOutput", "False", "Salida HDR desactivada"),
            new(GameSection, "CosmeticStreamingEnabled", "CodeSet_Disabled", "No transmitir cosméticos en segundo plano"),
            new(GameSection, "DisplayGamma", "2.200000", "Gamma estándar"),
            new(GameSection, "bLatencyTweak1", "True", "Latencia baja (NVIDIA Reflex) activada"),
            new(GameSection, "LatencyTweak2", "2", "NVIDIA Reflex en modo On + Boost"),
            new(PerformanceSection, "MeshQuality", "0", "Mallas al mínimo en Performance Mode"),
        ]);
        return list;
    }

    /// <summary>Nombres legibles de los ajustes de Windows que se aplican solo a los ejecutables de Fortnite.</summary>
    public static readonly IReadOnlyList<string> WindowsTweakNames =
    [
        "Optimizaciones de pantalla completa desactivadas para Fortnite",
        "Gráfica de alto rendimiento forzada para Fortnite (portátiles con dos gráficas)",
        "Presentación moderna (flip model) activada para Fortnite",
    ];

    // ---- Detección ----
    private static IEnumerable<string> Roots()
    {
        yield return Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
        foreach (var d in DriveInfo.GetDrives())
            if (d.DriveType == DriveType.Fixed && d.IsReady) yield return d.RootDirectory.FullName;
    }

    private static bool IsInstall(string dir) =>
        File.Exists(Path.Combine(dir, "FortniteGame", "Binaries", "Win64", "FortniteClient-Win64-Shipping.exe")) ||
        File.Exists(Path.Combine(dir, "FortniteGame", "Binaries", "Win64", "FortniteLauncher.exe"));

    /// <summary>Carpetas candidatas: manifiestos de Epic, lista de instalados de Epic y rutas habituales.</summary>
    private static List<string> Candidates()
    {
        var found = new List<string>();
        try
        {
            var manifests = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");
            if (Directory.Exists(manifests))
                foreach (var file in Directory.EnumerateFiles(manifests, "*.item"))
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(File.ReadAllText(file));
                        if (doc.RootElement.ValueKind != JsonValueKind.Object) continue;
                        string? location = null; var fortnite = false;
                        foreach (var p in doc.RootElement.EnumerateObject())
                        {
                            if (p.NameEquals("InstallLocation")) location = p.Value.GetString();
                            else if (p.NameEquals("AppName") && p.Value.GetString() == "Fortnite") fortnite = true;
                            else if (p.NameEquals("CatalogItemId") && p.Value.GetString() == CatalogId) fortnite = true;
                        }
                        if (fortnite && location is { Length: > 0 }) found.Add(location);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
                }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        try
        {
            var installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "UnrealEngineLauncher", "LauncherInstalled.dat");
            if (File.Exists(installed))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(installed));
                if (doc.RootElement.TryGetProperty("InstallationList", out var list) && list.ValueKind == JsonValueKind.Array)
                    foreach (var item in list.EnumerateArray())
                        if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("AppName", out var name) && name.GetString() == "Fortnite" && item.TryGetProperty("InstallLocation", out var loc) && loc.GetString() is { Length: > 0 } l)
                            found.Add(l);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        foreach (var root in Roots())
            foreach (var rel in new[] { "Fortnite", @"Epic Games\Fortnite", @"Games\Fortnite", @"Program Files\Epic Games\Fortnite" })
                found.Add(Path.Combine(root, rel));
        return found;
    }

    /// <summary>Carpeta de Fortnite si de verdad tiene los ejecutables del juego; null si no se encuentra.</summary>
    public static string? FindInstall()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in Candidates())
            try
            {
                if (Directory.Exists(c) && IsInstall(c) && seen.Add(Path.GetFullPath(c))) return c;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        return null;
    }

    private static readonly string[] GameProcesses = ["FortniteClient-Win64-Shipping", "FortniteClient-Win64-Shipping_EAC_EOS"];

    /// <summary>true si el juego está abierto. Con el juego abierto no se edita su configuración: al cerrarse la sobrescribiría.</summary>
    public static bool IsRunning()
    {
        foreach (var name in new[] { "FortniteClient-Win64-Shipping", "FortniteClient-Win64-Shipping_EAC_EOS", "FortniteLauncher", "FortniteBootstrapper" })
        {
            var list = Process.GetProcessesByName(name);
            try { if (list.Length > 0) return true; }
            finally { foreach (var p in list) p.Dispose(); }
        }
        return false;
    }

    // ---- Prioridad del juego mientras se juega ----
    /// <summary>Pone los procesos de Fortnite en prioridad alta si están en prioridad normal o baja. Devuelve cuántos cambiaron.</summary>
    public static int BoostGamePriority()
    {
        var n = 0;
        foreach (var name in GameProcesses)
        {
            var list = Process.GetProcessesByName(name);
            try
            {
                foreach (var p in list)
                    try
                    {
                        if (p.PriorityClass is ProcessPriorityClass.Normal or ProcessPriorityClass.BelowNormal or ProcessPriorityClass.AboveNormal)
                        { p.PriorityClass = ProcessPriorityClass.High; n++; }
                    }
                    catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException) { }
            }
            finally { foreach (var p in list) p.Dispose(); }
        }
        return n;
    }

    /// <summary>Devuelve los procesos de Fortnite a prioridad normal si siguen en prioridad alta.</summary>
    public static int ResetGamePriority()
    {
        var n = 0;
        foreach (var name in GameProcesses)
        {
            var list = Process.GetProcessesByName(name);
            try
            {
                foreach (var p in list)
                    try { if (p.PriorityClass == ProcessPriorityClass.High) { p.PriorityClass = ProcessPriorityClass.Normal; n++; } }
                    catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException) { }
            }
            finally { foreach (var p in list) p.Dispose(); }
        }
        return n;
    }

    // ---- Ajustes de Windows solo para Fortnite (HKCU, reversibles) ----
    private const string LayersKey = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";
    private const string GpuKey = @"Software\Microsoft\DirectX\UserGpuPreferences";
    private static readonly string[] GameExes = ["FortniteClient-Win64-Shipping.exe", "FortniteClient-Win64-Shipping_EAC_EOS.exe"];

    /// <summary>Rutas de los ejecutables del juego que reciben los ajustes de Windows.</summary>
    public static IReadOnlyList<string> GameExecutables(string install) =>
        Directory.Exists(install) ? GameExes.Select(n => Path.Combine(install, "FortniteGame", "Binaries", "Win64", n)).Where(File.Exists).ToList() : [];

    /// <summary>Texto de preferencia gráfica de Windows: gráfica potente (GpuPreference=2) y presentación moderna, conservando lo demás.</summary>
    public static string MergeGpuPreference(string? existing)
    {
        var parts = (existing ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim())
            .Where(p => p.Length > 0 && !p.StartsWith("GpuPreference=", StringComparison.OrdinalIgnoreCase) && !p.StartsWith("SwapEffectUpgradeEnable=", StringComparison.OrdinalIgnoreCase)).ToList();
        parts.Add("GpuPreference=2"); parts.Add("SwapEffectUpgradeEnable=1");
        return string.Join(";", parts) + ";";
    }

    private static List<RegistryBackup> ReadBackups(string path)
    {
        if (!File.Exists(path)) return [];
        try { return JsonSerializer.Deserialize<List<RegistryBackup>>(File.ReadAllText(path)) ?? []; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>Aplica los ajustes de Windows a los ejecutables de Fortnite. Guarda el valor anterior de cada uno antes de cambiarlo. Devuelve cuántos valores cambiaron.</summary>
    private static int ApplyWindowsTweaks(string install, string winStatePath)
    {
        var plan = new List<(string Sub, string Name, string Value)>();
        foreach (var exe in GameExecutables(install))
        {
            plan.Add((LayersKey, exe, "~ DISABLEDXMAXIMIZEDWINDOWEDMODE"));
            string? current = null;
            using (var read = Registry.CurrentUser.OpenSubKey(GpuKey, false)) current = read?.GetValue(exe) as string;
            plan.Add((GpuKey, exe, MergeGpuPreference(current)));
        }
        var backups = ReadBackups(winStatePath);
        var changed = 0;
        foreach (var (sub, name, value) in plan)
        {
            using var key = Registry.CurrentUser.CreateSubKey(sub, true);
            var old = key.GetValue(name) as string;
            if (old == value) continue;
            if (!backups.Any(b => b.Key == sub && b.Name == name)) backups.Add(new(sub, name, old));
            key.SetValue(name, value, RegistryValueKind.String);
            changed++;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(winStatePath)!);
        File.WriteAllText(winStatePath, JsonSerializer.Serialize(backups));
        return changed;
    }

    /// <summary>Deshace los ajustes de Windows: vuelve al valor anterior o borra el valor si antes no existía.</summary>
    private static int RestoreWindowsTweaks(string winStatePath)
    {
        var backups = ReadBackups(winStatePath);
        var undone = 0;
        foreach (var b in backups)
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(b.Key, true);
                if (key is null) continue;
                if (b.OldValue is null) key.DeleteValue(b.Name, false);
                else key.SetValue(b.Name, b.OldValue, RegistryValueKind.String);
                undone++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException) { }
        if (File.Exists(winStatePath)) File.Delete(winStatePath);
        return undone;
    }

    // ---- Estado ----
    public bool BackupExists => File.Exists(backupPath);
    public PotatoState? ReadState()
    {
        if (!File.Exists(statePath)) return null;
        try { return JsonSerializer.Deserialize<PotatoState>(File.ReadAllText(statePath)); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }
    /// <summary>true si hay copia original y constancia de que el modo se aplicó.</summary>
    public bool Applied => BackupExists && ReadState() is not null;

    // ---- Escritura de la configuración ----
    private static string? KeyOf(string line)
    {
        var t = line.TrimStart();
        if (t.Length == 0 || t[0] is ';' or '[') return null;
        var eq = t.IndexOf('=');
        return eq > 0 ? t[..eq].Trim() : null;
    }

    private static (string Text, int Changed, int AlreadyOk) RewriteWith(string text, IReadOnlyList<PotatoChange> changes)
    {
        var newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = text.Split(newline).ToList();
        var changed = 0; var already = 0;
        foreach (var group in changes.GroupBy(c => c.Section))
        {
            var header = group.Key;
            var start = lines.FindIndex(l => l.Trim().Equals(header, StringComparison.OrdinalIgnoreCase));
            if (start < 0)
            {
                // La sección no existe en este archivo: se añade al final.
                if (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
                lines.Add(header);
                foreach (var c in group) { lines.Add($"{c.Key}={c.Value}"); changed++; }
                continue;
            }
            var end = lines.Count;
            for (var i = start + 1; i < lines.Count; i++)
            {
                var t = lines[i].Trim();
                if (t.Length > 1 && t[0] == '[' && t[^1] == ']') { end = i; break; }
            }
            if (end == lines.Count && lines.Count > 0 && lines[^1].Length == 0) end = lines.Count - 1;
            foreach (var c in group)
            {
                var at = -1;
                for (var i = start + 1; i < end; i++)
                    if (string.Equals(KeyOf(lines[i]), c.Key, StringComparison.OrdinalIgnoreCase)) { at = i; break; }
                if (at < 0) { lines.Insert(end, $"{c.Key}={c.Value}"); end++; changed++; continue; }
                var eq = lines[at].IndexOf('=');
                var current = lines[at][(eq + 1)..].Trim();
                if (current == c.Value) { already++; continue; }
                lines[at] = $"{c.Key}={c.Value}";
                changed++;
            }
        }
        return (string.Join(newline, lines), changed, already);
    }

    /// <summary>Devuelve el texto con todos los valores de Changes puestos. Conserva el resto del archivo tal cual, con sus secciones y sus saltos de línea.</summary>
    public static (string Text, int Changed, int AlreadyOk) Rewrite(string text) => Rewrite(text, false);

    /// <summary>Lo mismo con el perfil elegido: Potato normal (false) o Potato extremo (true).</summary>
    public static (string Text, int Changed, int AlreadyOk) Rewrite(string text, bool extreme) => RewriteWith(text, extreme ? ExtremeChanges : Changes);

    /// <summary>Lo mismo para Engine.ini: pone los valores de EngineChanges en [SystemSettings] y conserva lo demás.</summary>
    public static (string Text, int Changed, int AlreadyOk) RewriteEngine(string text) => RewriteEngine(text, false);

    /// <summary>Lo mismo para Engine.ini con el perfil elegido: Potato normal (false) o Potato extremo (true).</summary>
    public static (string Text, int Changed, int AlreadyOk) RewriteEngine(string text, bool extreme) => RewriteWith(text, extreme ? ExtremeEngineChanges : EngineChanges);

    private static void WriteAtomic(string path, string text)
    {
        var attrs = File.GetAttributes(path);
        if ((attrs & FileAttributes.ReadOnly) != 0) File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
        var tmp = path + ".upo.tmp";
        File.WriteAllText(tmp, text, new System.Text.UTF8Encoding(false));
        File.Move(tmp, path, true);
    }

    /// <summary>Aplica el modo Potato o, con extreme=true, el perfil Potato extremo (720p, resolución 3D al 33 %, tope de 60 FPS y mallas Low). Si había el otro perfil aplicado, primero restaura la configuración original.</summary>
    public PotatoApplyResult Apply(bool extreme = false)
    {
        if (checkGame && IsRunning()) throw new InvalidOperationException("Fortnite está abierto. Ciérralo antes de aplicar el modo Potato: si sigue abierto, al cerrarse sobrescribe la configuración.");
        if (!File.Exists(configPath)) throw new FileNotFoundException("No existe la configuración de Fortnite. Abre el juego una vez, ciérralo y vuelve a probar.", configPath);
        var install = FindInstall() ?? "";
        var notes = new List<string>();
        var old = ReadState();
        if (old is not null && old.Extreme != extreme && File.Exists(backupPath))
        {
            // Cambio de perfil: se parte de la configuración original para no dejar claves del perfil anterior.
            Restore();
            notes.Add("Perfil anterior restaurado antes de aplicar el nuevo.");
            old = null;
        }
        var (text, changed, already) = Rewrite(File.ReadAllText(configPath), extreme);
        if (!File.Exists(backupPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(backupPath)!);
            File.Copy(configPath, backupPath, false);
            notes.Add("Copia exacta de la configuración original guardada.");
        }
        else notes.Add("Se conserva la copia original de la primera vez.");
        if (changed > 0)
        {
            WriteAtomic(configPath, text);
            notes.Add($"Juego: {changed} valores cambiados y {already} ya estaban al mínimo.");
        }
        else notes.Add($"Juego: los {already} valores ya estaban al mínimo; no hizo falta cambiar el archivo.");

        // Engine.ini: ajustes extra de gráficos del motor.
        var engineApplied = false; var engineExisted = false;
        Directory.CreateDirectory(Path.GetDirectoryName(Engine)!);
        if (old is { EngineApplied: true } o) engineExisted = o.EngineExisted;
        else
        {
            engineExisted = File.Exists(Engine);
            if (engineExisted && !File.Exists(EngineBackup)) File.Copy(Engine, EngineBackup, false);
            else if (!engineExisted && File.Exists(EngineBackup)) File.Delete(EngineBackup);
        }
        var (engineText, engineChanged, engineAlready) = RewriteEngine(File.Exists(Engine) ? File.ReadAllText(Engine) : "", extreme);
        if (engineChanged > 0) WriteAtomicOrCreate(Engine, engineText);
        engineApplied = true;
        notes.Add($"Motor (Engine.ini): {engineChanged} ajustes extra añadidos y {engineAlready} ya estaban.");

        // Ajustes de Windows solo para los ejecutables de Fortnite (HKCU).
        var winApplied = old?.WinApplied == true || File.Exists(WinState);
        if (system && install.Length > 0 && GameExecutables(install).Count > 0)
        {
            try
            {
                var n = ApplyWindowsTweaks(install, WinState);
                winApplied = File.Exists(WinState);
                notes.Add(n > 0 ? $"Windows: {n} ajustes aplicados solo a Fortnite (se pueden deshacer)." : "Windows: los ajustes para Fortnite ya estaban puestos.");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException)
            {
                notes.Add("Windows: no se pudieron aplicar los ajustes para Fortnite. " + e.Message);
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(statePath)!);
        File.WriteAllText(statePath, JsonSerializer.Serialize(new PotatoState(DateTimeOffset.Now, GameName, configPath, backupPath, engineApplied, engineExisted, winApplied, extreme)));
        return new(configPath, install, changed, already, backupPath, notes);
    }

    private static void WriteAtomicOrCreate(string path, string text)
    {
        if (File.Exists(path)) { WriteAtomic(path, text); return; }
        var tmp = path + ".upo.tmp";
        File.WriteAllText(tmp, text, new System.Text.UTF8Encoding(false));
        File.Move(tmp, path, true);
    }

    /// <summary>Devuelve la copia original sobre la configuración actual. Todo lo que hayas cambiado en el juego después de aplicar el modo Potato se pierde: vuelven tus ajustes de antes.</summary>
    public IReadOnlyList<string> Restore()
    {
        if (checkGame && IsRunning()) throw new InvalidOperationException("Fortnite está abierto. Ciérralo antes de restaurar la configuración.");
        var notes = new List<string>();
        var state = ReadState();
        if (File.Exists(backupPath))
        {
            if (File.Exists(configPath))
            {
                var attrs = File.GetAttributes(configPath);
                if ((attrs & FileAttributes.ReadOnly) != 0) File.SetAttributes(configPath, attrs & ~FileAttributes.ReadOnly);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
            File.Copy(backupPath, configPath, true);
            File.Delete(backupPath);
            notes.Add("Configuración original restaurada.");
        }
        else notes.Add("No hay copia guardada de la configuración: no se cambió nada.");
        if (state is { EngineApplied: true })
        {
            if (state.EngineExisted)
            {
                if (File.Exists(EngineBackup)) { File.Copy(EngineBackup, Engine, true); File.Delete(EngineBackup); notes.Add("Engine.ini original restaurado."); }
            }
            else if (File.Exists(Engine)) { File.Delete(Engine); notes.Add("Se quitó el Engine.ini que creó el modo Potato."); }
        }
        if ((state?.WinApplied == true || File.Exists(WinState)) && WinStateExisted())
        {
            try
            {
                var n = RestoreWindowsTweaks(WinState);
                if (n > 0) notes.Add($"Ajustes de Windows para Fortnite deshechos ({n}).");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException) { notes.Add("Windows: no se pudieron deshacer los ajustes. " + e.Message); }
        }
        if (File.Exists(statePath)) File.Delete(statePath);
        return notes;
    }

    private bool WinStateExisted() => File.Exists(WinState);
}

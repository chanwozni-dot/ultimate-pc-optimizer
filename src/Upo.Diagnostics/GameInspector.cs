using Upo.Core;

namespace Upo.Diagnostics;

/// <summary>Examina los archivos de un juego. Solo lectura: no abre ejecutables ni modifica su configuración.</summary>
public static class GameInspector
{
    private const int MaxFiles = 80_000;
    private static readonly (string File, string Name)[] Tech =
    [
        ("nvngx_dlss.dll", "NVIDIA DLSS (escalado)"), ("nvngx_dlssg.dll", "NVIDIA DLSS (generación de fotogramas)"), ("nvngx_dlssd.dll", "NVIDIA DLSS (reconstrucción de rayos)"), ("sl.interposer.dll", "NVIDIA Streamline"), ("libxess.dll", "Intel XeSS (escalado)"), ("libxess_fg.dll", "Intel XeSS (generación de fotogramas)"),
        ("amd_fidelityfx_dx12.dll", "AMD FSR 3 o posterior (DirectX 12)"), ("amd_fidelityfx_vk.dll", "AMD FSR 3 o posterior (Vulkan)"), ("amd_fidelityfx_loader_dx12.dll", "AMD FSR (DirectX 12)"), ("amd_fidelityfx_upscaler_dx12.dll", "AMD FSR (escalado)"), ("amd_fidelityfx_framegeneration_dx12.dll", "AMD FSR (generación de fotogramas)"), ("ffx_fsr2_api_x64.dll", "AMD FSR 2 (escalado)"), ("ffx_fsr2_api_dx12_x64.dll", "AMD FSR 2 (escalado)"),
        ("D3D12Core.dll", "DirectX 12"), ("dstorage.dll", "DirectStorage"), ("vulkan-1.dll", "Vulkan"),
    ];
    private static readonly Dictionary<string, string> Labels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ResolutionSizeX"] = "Ancho", ["ResolutionSizeY"] = "Alto", ["FrameRateLimit"] = "Límite de FPS", ["bUseVSync"] = "Sincronización vertical", ["bUseDynamicResolution"] = "Resolución dinámica", ["sg.ResolutionQuality"] = "Escala de resolución (%)", ["sg.ViewDistanceQuality"] = "Distancia de visión", ["sg.AntiAliasingQuality"] = "Suavizado", ["sg.ShadowQuality"] = "Sombras",
        ["sg.GlobalIlluminationQuality"] = "Iluminación global", ["sg.ReflectionQuality"] = "Reflejos", ["sg.PostProcessQuality"] = "Posprocesado", ["sg.TextureQuality"] = "Texturas", ["sg.EffectsQuality"] = "Efectos", ["sg.FoliageQuality"] = "Vegetación", ["sg.ShadingQuality"] = "Sombreado"
    };

    public static GameDetails Inspect(GameInfo g, IReadOnlyList<DiskInfo>? disks, CancellationToken ct = default, string? localAppData = null, string? documents = null)
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var ext = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var cheat = new SortedSet<string>(); var projects = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var n = 0; var partial = false;
        foreach (var f in Directory.EnumerateFiles(g.Folder, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 8, AttributesToSkip = FileAttributes.ReparsePoint }))
        {
            if (++n % 256 == 0) ct.ThrowIfCancellationRequested(); if (n > MaxFiles) { partial = true; break; }
            var name = Path.GetFileName(f); files.Add(name); ext.Add(Path.GetExtension(f));
            if (name.StartsWith("EasyAntiCheat", StringComparison.OrdinalIgnoreCase)) cheat.Add("Easy Anti-Cheat"); else if (name.StartsWith("BEService", StringComparison.OrdinalIgnoreCase) || name.StartsWith("BEClient", StringComparison.OrdinalIgnoreCase)) cheat.Add("BattlEye"); else if (name.StartsWith("EAAntiCheat", StringComparison.OrdinalIgnoreCase)) cheat.Add("EA AntiCheat");
            // Unreal: <Proyecto>\Binaries\Win64\*-Shipping.exe
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(f) is { } d && Path.GetFileName(Path.GetDirectoryName(d)) is "Binaries" && Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(d))) is { Length: > 0 } project && project != "Engine") projects.Add(project);
        }
        var engine = files.Contains("UnityPlayer.dll") ? "Unity" : projects.Count > 0 ? "Unreal Engine" : files.Contains("engine2.dll") ? "Source 2" : files.Contains("gameinfo.txt") ? "Source" : files.Contains("re_chunk_000.pak") ? "RE Engine" : files.Contains("REDprelauncher.exe") ? "REDengine" : files.Any(x => x.StartsWith("Engine.BuildInfo", StringComparison.OrdinalIgnoreCase)) ? "Frostbite" : files.Contains("data.win") ? "GameMaker" : ext.Contains(".rpf") ? "RAGE" : ext.Contains(".ba2") || ext.Contains(".bsa") ? "Creation Engine" : ext.Contains(".pck") ? "Godot" : null;
        var (path, settings) = engine == "Unreal Engine" ? Unreal(projects, localAppData ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)) : (null, []);
        // Estos dos guardan sus opciones en Documentos, con un formato propio conocido.
        var own = files.Contains("GTA5.exe") ? Upo.Windows.GameConfigHandler.GtaPath : files.Contains("RocketLeague.exe") ? Upo.Windows.GameConfigHandler.RocketPath : null;
        if (path is null && own is not null && Path.Combine(documents ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), own) is var o && File.Exists(o)) path = o;
        var letter = Path.GetPathRoot(g.Folder)?[..1]; var disk = letter is null ? null : disks?.FirstOrDefault(d => d.Letters.Any(l => l.StartsWith(letter, StringComparison.OrdinalIgnoreCase)));
        return new(g, engine, Tech.Where(t => files.Contains(t.File)).Select(t => t.Name).Distinct().ToList(), [.. cheat], settings, path, disk?.Media, partial);
    }

    private static (string?, IReadOnlyList<GameSetting>) Unreal(IEnumerable<string> projects, string local)
    {
        var file = projects.SelectMany(p => new[] { "Windows", "WindowsNoEditor", "WindowsClient", "WinGDK" }.Select(c => Path.Combine(local, p, "Saved", "Config", c, "GameUserSettings.ini"))).Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        return file is null ? (null, []) : (file, ParseIni(File.ReadLines(file)));
    }
    public static IReadOnlyList<GameSetting> ParseIni(IEnumerable<string> lines) => lines.Select(l => l.Split('=', 2)).Where(p => p.Length == 2 && Labels.ContainsKey(p[0].Trim())).DistinctBy(p => p[0].Trim()).Select(p => new GameSetting(p[0].Trim(), Labels[p[0].Trim()], p[1].Trim())).ToList();
}

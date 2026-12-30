using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace Upo.Windows;

/// <summary>Un valor que el modo Potato escribe en la configuración del juego.</summary>
public sealed record PotatoChange(string Section, string Key, string Value, string Name);

/// <summary>Resultado de aplicar el modo Potato. Changed cuenta los valores que cambian; AlreadyOk, los que ya estaban así.</summary>
public sealed record PotatoApplyResult(string ConfigPath, string InstallPath, int Changed, int AlreadyOk, string BackupPath, IReadOnlyList<string> Notes);

/// <summary>Lo necesario para restaurar: fecha, archivo de configuración y copia exacta original.</summary>
public sealed record PotatoState(DateTimeOffset At, string Game, string ConfigPath, string BackupPath);

/// <summary>
/// Modo Potato para Fortnite: busca el juego, deja todos los ajustes gráficos en el mínimo y guarda una copia exacta de la configuración original.
/// Solo escribe valores que el propio Fortnite guarda en su GameUserSettings.ini; no toca archivos de la instalación ni binarios.
/// </summary>
public sealed class FortnitePotato(string configPath, string statePath, string backupPath)
{
    public const string GameName = "FortNite";
    private const string GameSection = "[/Script/FortniteGame.FortGameUserSettings]", ScaleSection = "[ScalabilityGroups]";
    private const string CatalogId = "4fe75bbc5a674f4f9b356b5c90567da5";

    private static string DataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UltimatePcOptimizer");
    public static string DefaultConfigPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FortniteGame", "Saved", "Config", "WindowsClient", "GameUserSettings.ini");
    public static string DefaultStatePath => Path.Combine(DataDir, "potato-fortnite.json");
    public static string DefaultBackupPath => Path.Combine(DataDir, "potato", "Fortnite-GameUserSettings.ini.bak");
    public static FortnitePotato CreateDefault() => new(DefaultConfigPath, DefaultStatePath, DefaultBackupPath);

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
        new(GameSection, "FrameRateLimit", "60.000000", "Límite de 60 FPS mientras juegas"),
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

    /// <summary>Devuelve el texto con todos los valores de Changes puestos. Conserva el resto del archivo tal cual, con sus secciones y sus saltos de línea.</summary>
    public static (string Text, int Changed, int AlreadyOk) Rewrite(string text)
    {
        var newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = text.Split(newline).ToList();
        var changed = 0; var already = 0;
        foreach (var group in Changes.GroupBy(c => c.Section))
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

    public PotatoApplyResult Apply()
    {
        if (IsRunning()) throw new InvalidOperationException("Fortnite está abierto. Ciérralo antes de aplicar el modo Potato: si sigue abierto, al cerrarse sobrescribe la configuración.");
        if (!File.Exists(configPath)) throw new FileNotFoundException("No existe la configuración de Fortnite. Abre el juego una vez, ciérralo y vuelve a probar.", configPath);
        var install = FindInstall() ?? "";
        var (text, changed, already) = Rewrite(File.ReadAllText(configPath));
        var notes = new List<string>();
        if (!File.Exists(backupPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(backupPath)!);
            File.Copy(configPath, backupPath, false);
            notes.Add("Copia exacta de la configuración original guardada.");
        }
        else notes.Add("Se conserva la copia original de la primera vez.");
        if (changed > 0)
        {
            var attrs = File.GetAttributes(configPath);
            if ((attrs & FileAttributes.ReadOnly) != 0) { File.SetAttributes(configPath, attrs & ~FileAttributes.ReadOnly); notes.Add("Se quitó la marca de solo lectura para poder guardar."); }
            var tmp = configPath + ".upo.tmp";
            File.WriteAllText(tmp, text, new System.Text.UTF8Encoding(false));
            File.Move(tmp, configPath, true);
            notes.Add($"{changed} valores cambiados y {already} ya estaban al mínimo.");
        }
        else notes.Add($"Los {already} valores ya estaban al mínimo; no hizo falta cambiar el archivo.");
        Directory.CreateDirectory(Path.GetDirectoryName(statePath)!);
        File.WriteAllText(statePath, JsonSerializer.Serialize(new PotatoState(DateTimeOffset.Now, GameName, configPath, backupPath)));
        return new(configPath, install, changed, already, backupPath, notes);
    }

    /// <summary>Devuelve la copia original sobre la configuración actual. Todo lo que hayas cambiado en el juego después de aplicar el modo Potato se pierde: vuelven tus ajustes de antes.</summary>
    public IReadOnlyList<string> Restore()
    {
        if (IsRunning()) throw new InvalidOperationException("Fortnite está abierto. Ciérralo antes de restaurar la configuración.");
        var notes = new List<string>();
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
        else notes.Add("No hay copia guardada: no se cambió nada.");
        if (File.Exists(statePath)) File.Delete(statePath);
        return notes;
    }
}

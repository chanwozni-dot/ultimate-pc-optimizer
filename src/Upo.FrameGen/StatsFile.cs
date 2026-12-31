using System.Text.Json;

namespace Upo.FrameGen;

/// <summary>Lo que Upo.FrameGen.exe escribe cada medio segundo para que la interfaz muestre el estado y los FPS.</summary>
public sealed record FrameGenStats(string State, string? Message = null, double SrcFps = 0, double OutFps = 0, int Width = 0, int Height = 0, int Interpolated = 0, int Multiplier = 0, int Frames = 0)
{
    public const string Starting = "starting", Running = "running", Stopped = "stopped", Error = "error";

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    /// <summary>Se escribe en un temporal y se renombra: la interfaz nunca lee un archivo a medio escribir.</summary>
    public static void Write(string path, FrameGenStats stats)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(stats, Options));
        File.Move(tmp, path, true);
    }

    public static FrameGenStats? TryRead(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            return JsonSerializer.Deserialize<FrameGenStats>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}

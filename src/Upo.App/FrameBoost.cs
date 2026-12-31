using System.Diagnostics;
using System.Text.Json;

namespace Upo.App;

/// <summary>Estado que escribe Upo.FrameGen.exe cada medio segundo (mismos nombres de campo que FrameGenStats).</summary>
public sealed record FrameGenStatus(string State, string? Message = null, double SrcFps = 0, double OutFps = 0, int Width = 0, int Height = 0, int Interpolated = 0, int Multiplier = 0, int Frames = 0)
{
    public const string Starting = "starting", Running = "running", Stopped = "stopped", Error = "error";

    public static FrameGenStatus? TryRead(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            return JsonSerializer.Deserialize<FrameGenStatus>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// Lanza y vigila Upo.FrameGen.exe, el proceso externo que captura la ventana del juego con Windows Graphics Capture
/// y muestra encima los fotogramas interpolados. La interfaz solo lee el archivo de estado que el proceso reescribe.
/// </summary>
public sealed class FrameBoost
{
    private Process? _process;

    public string StatsPath { get; } = Path.Combine(Path.GetTempPath(), "UltimatePcOptimizer", $"framegen-{Environment.ProcessId}.json");
    public string ExePath => Path.Combine(AppContext.BaseDirectory, "Upo.FrameGen.exe");
    public FrameGenStatus? Status { get; private set; }
    public long Hwnd { get; private set; }
    public string? WindowName { get; private set; }
    public int Multiplier { get; private set; } = 2;
    public bool Running
    {
        get { try { return _process is { HasExited: false }; } catch (Exception) { return false; } }
    }

    public void Start(long hwnd, int pid, string windowName, int multiplier)
    {
        if (Running) return;
        var exe = ExePath;
        if (!File.Exists(exe)) throw new FileNotFoundException("No se encontró Upo.FrameGen.exe junto a la aplicación. Reinstala esta versión para recuperarlo.");
        try { if (File.Exists(StatsPath)) File.Delete(StatsPath); } catch (Exception) { }
        Hwnd = hwnd; WindowName = windowName; Multiplier = Math.Clamp(multiplier, 2, 4);
        Status = new FrameGenStatus(FrameGenStatus.Starting) { Multiplier = Multiplier };
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = AppContext.BaseDirectory };
        psi.ArgumentList.Add("--hwnd"); psi.ArgumentList.Add("0x" + hwnd.ToString("X"));
        psi.ArgumentList.Add("--stats"); psi.ArgumentList.Add(StatsPath);
        psi.ArgumentList.Add("--mult"); psi.ArgumentList.Add(Multiplier.ToString(System.Globalization.CultureInfo.InvariantCulture));
        psi.ArgumentList.Add("--parent"); psi.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (pid > 0) { psi.ArgumentList.Add("--pid"); psi.ArgumentList.Add(pid.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
        if (!string.IsNullOrWhiteSpace(windowName)) { psi.ArgumentList.Add("--name"); psi.ArgumentList.Add(windowName); }
        _process = Process.Start(psi) ?? throw new InvalidOperationException("No se pudo iniciar el generador de fotogramas.");
    }

    /// <summary>Lee el último estado escrito por el proceso. Se llama cada 400 ms desde la interfaz.</summary>
    public void Refresh()
    {
        if (Running)
        {
            var current = FrameGenStatus.TryRead(StatsPath);
            if (current is not null) Status = current;
            return;
        }
        // El proceso terminó por su cuenta (ventana cerrada, tiempo de prueba, error o Ctrl+Alt+F12).
        var last = FrameGenStatus.TryRead(StatsPath);
        var hadProcess = _process is not null;
        if (_process is not null) { try { _process.Dispose(); } catch (Exception) { } _process = null; }
        if (last is not null) { Status = last; return; }
        if (Status is { State: FrameGenStatus.Starting or FrameGenStatus.Running } st)
            Status = st with { State = FrameGenStatus.Stopped, OutFps = 0, Message = hadProcess ? "El generador se cerró antes de empezar." : st.Message };
    }

    /// <summary>Marca un fallo de arranque en la propia interfaz (por ejemplo, si falta el ejecutable).</summary>
    public void Fail(string message) => Status = new FrameGenStatus(FrameGenStatus.Error, message) { Multiplier = Multiplier };

    /// <summary>Detiene el proceso si sigue vivo y deja el estado en «detenido».</summary>
    public void Stop()
    {
        var p = _process;
        if (p is not null)
        {
            try { if (!p.HasExited) { p.Kill(entireProcessTree: true); p.WaitForExit(2000); } } catch (Exception) { }
            try { p.Dispose(); } catch (Exception) { }
            _process = null;
        }
        var file = FrameGenStatus.TryRead(StatsPath);
        if (file is { State: FrameGenStatus.Error }) { Status = file; return; }
        if (Status is { } s && (file is null || file.State is FrameGenStatus.Running or FrameGenStatus.Starting))
            Status = s with { State = FrameGenStatus.Stopped, Message = s.Frames > 0 ? "Detenido." : s.Message, OutFps = 0 };
        else if (file is not null) Status = file with { OutFps = 0 };
        else Status ??= new FrameGenStatus(FrameGenStatus.Stopped, "Detenido.") { Multiplier = Multiplier };
    }
}

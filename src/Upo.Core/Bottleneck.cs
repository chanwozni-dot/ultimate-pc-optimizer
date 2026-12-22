namespace Upo.Core;

/// <summary>Una lectura del equipo. GameThread: false si hay un juego y no deja leer sus hilos. null = Windows o el controlador no publican ese dato.</summary>
public sealed record HardwareSample(double Cpu, double TopCore, double? CpuGhz, double? CpuLimit, double? Gpu, double? GpuMhz, double? GpuMaxMhz, double? GpuTemp, double? GpuPower, double? FanRpm, double? VramGb, double? VramTotalGb, double RamFreeGb, double RamTotalGb, string? GpuLimited = null, bool? GameThread = null);
public enum Limit { Unknown, NoLoad, Gpu, Cpu, Memory, Vram, Headroom }
public sealed record BottleneckResult(Limit Limit, string Title, string Detail, IReadOnlyList<string> ForFps, IReadOnlyList<string> ForQuality, IReadOnlyList<string> Warnings);

/// <summary>Interpreta lo medido con el juego abierto. Los umbrales son prácticos, no oficiales.</summary>
public static class Bottleneck
{
    public static double Median(IEnumerable<double> v) { var l = v.Order().ToList(); return l.Count == 0 ? double.NaN : l[l.Count / 2]; }
    private static double? M(IReadOnlyList<HardwareSample> s, Func<HardwareSample, double?> f) => Median(s.Select(f).OfType<double>()) is var m && double.IsNaN(m) ? null : m;

    public static BottleneckResult Judge(IReadOnlyList<HardwareSample> s)
    {
        if (s.Count < 5) return new(Limit.Unknown, "Faltan datos", "Hacen falta al menos cinco lecturas.", [], [], []);
        var gpu = M(s, x => x.Gpu); var core = M(s, x => x.TopCore)!.Value; var cpu = M(s, x => x.Cpu)!.Value; var free = s.Select(x => x.RamFreeGb).Order().ElementAt(s.Count / 5); var ram = s[0].RamTotalGb; var temp = s.Max(x => x.GpuTemp);
        var vram = M(s, x => x.VramTotalGb > 0 ? 100 * x.VramGb / x.VramTotalGb : null); var limit = M(s, x => x.CpuLimit); var clock = M(s, x => x.GpuMaxMhz > 0 ? 100 * x.GpuMhz / x.GpuMaxMhz : null);
        var warn = new List<string>();
        if (temp >= 90) warn.Add($"La gráfica llegó a {temp:0} °C. Limpia el polvo y revisa la ventilación: con ese calor puede bajar su velocidad.");
        if (limit < 95) warn.Add($"Windows o la placa limitan el procesador al {limit:0} %. Suele ser por temperatura, energía o batería.");
        // Un límite de energía aislado es normal: solo se avisa si se mantiene, y siempre que sea por calor o por la fuente.
        var held = s.Where(x => x.GpuLimited is not null).GroupBy(x => x.GpuLimited).OrderByDescending(g => g.Count()).FirstOrDefault();
        if (held is not null && held.Count() * 4 >= s.Count) warn.Add($"El controlador dice que a la gráfica la frena {held.Key}." + (held.Key == "su límite de energía" ? " Es habitual a plena carga." : " Revisa la ventilación y los cables de alimentación."));
        if (gpu is null) return new(Limit.Unknown, "El controlador no publica el uso de la gráfica", "Sin ese dato no se puede saber qué limita. Actualiza el controlador gráfico.", [], [], warn);
        var seen = $"Gráfica al {gpu:0} %, procesador al {cpu:0} % y su hilo más cargado al {core:0} %.";
        if (gpu < 25 && core < 60) return new(Limit.NoLoad, "No se detectó un juego trabajando", seen + " Abre el juego, entra en una partida y repite.", [], [], warn);
        if (free < Math.Clamp(ram * 0.06, 0.8, 1.5)) return new(Limit.Memory, "Falta RAM", $"{seen} Quedaron unos {free:0.0} GB libres.",
            ["Cierra programas desde Máximo rendimiento.", "Baja las texturas.", "Si pasa siempre, amplía la RAM."], [], warn);
        if (vram >= 95 && s[0].VramTotalGb > 2) return new(Limit.Vram, "La memoria de la gráfica está llena", $"{seen} Memoria de vídeo al {vram:0} %.",
            ["Baja las texturas un nivel: es lo que más memoria libera.", "Baja la resolución o usa FSR, DLSS o XeSS."], ["Si liberas memoria, puedes mantener el filtrado anisotrópico."], warn);
        if (gpu >= 93) return new(Limit.Gpu, "Limita la gráfica", seen + " Es lo normal en un juego exigente.",
            ["Activa FSR, DLSS o XeSS en Calidad: suele ser lo que más FPS da por lo que se pierde.", "Baja sombras, iluminación global, reflejos y niebla volumétrica.", "Baja la resolución si aún faltan FPS."],
            ["Mantén las texturas altas si la memoria de vídeo no está llena: casi no restan FPS.", "Mantén el filtrado anisotrópico en 8x o 16x.", "Si te sobran FPS, usa DLAA o FSR en calidad nativa."], warn);
        if (core >= 85) return new(Limit.Cpu, "Limita el procesador", $"{seen} A la gráfica le sobra trabajo por hacer.",
            ["Baja multitudes, distancia de visión, físicas y trazado de rayos.", "Cierra programas de fondo desde Máximo rendimiento.", "Bajar la resolución no ayudará."],
            ["Sube la resolución, las texturas y el suavizado: a la gráfica le sobra margen.", "Apaga el escalado o ponlo en Calidad."], warn);
        if (s.Count(x => x.GameThread == false) * 2 > s.Count) return new(Limit.Unknown, "No se puede asegurar qué limita", seen + " El juego no deja leer sus hilos, así que puede limitar el procesador sin que se vea. Abre la aplicación como administrador y repite; algunos sistemas antitrampas lo impiden siempre.", [], [], warn);
        return new(Limit.Headroom, "Al equipo le sobra margen", seen + (clock < 60 ? $" La gráfica va al {clock:0} % de su velocidad porque no necesita más." : "") + " Suele haber un límite de FPS o sincronización vertical.",
            ["Quita el límite de FPS o la sincronización vertical si quieres más.", "Comprueba que la pantalla use su frecuencia máxima."],
            ["Sube la calidad gráfica un nivel y vuelve a medir.", "Sube la resolución de renderizado por encima del 100 %."], warn);
    }
}

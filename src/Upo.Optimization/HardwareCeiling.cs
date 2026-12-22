using Upo.Core;

namespace Upo.Optimization;

/// <summary>Lo que ningún programa puede cambiar desde Windows y más pesa al jugar. Ordenado por importancia.</summary>
public static class HardwareCeiling
{
    public static GpuInfo? Main(AuditReport r) => r.Data.Get<GpuInfo>()?.OrderBy(g => g.IsIntegratedHeuristic).ThenByDescending(g => g.DedicatedBytes).FirstOrDefault();
    public static IReadOnlyList<(string Title, string Detail)> Of(AuditReport r)
    {
        var l = new List<(string, string)>(); var sticks = r.Data.Get<MemoryStick>() ?? []; var gpu = Main(r); var shared = gpu?.IsIntegratedHeuristic == true; var ram = r.Number("mem.installed") ?? r.Number("mem.total");
        if (shared && sticks.Count == 1) l.Add(("Tienes un solo módulo de RAM", "Los gráficos integrados usan la RAM como memoria de vídeo, y con un módulo trabajan a la mitad de ancho de banda. Añadir otro igual suele ser la mejora más grande y barata."));
        if (sticks.Where(s => s.Configured > 0 && s.Configured < s.Declared * 0.95).Select(s => (s.Configured, s.Declared)).FirstOrDefault() is { Declared: > 0 } slow) l.Add(("La RAM va por debajo de su velocidad", $"Funciona a {slow.Configured} MT/s y declara {slow.Declared} MT/s. Activa el perfil XMP o EXPO en la BIOS{(shared ? ": con gráficos integrados se nota mucho" : "")}."));
        if (shared && gpu!.DedicatedBytes < 1900L << 20 && ram >= 15) l.Add(("Los gráficos integrados tienen poca memoria reservada", $"Ahora son {gpu.DedicatedBytes / 1048576.0:0} MB. En la BIOS, sube «UMA Frame Buffer Size» a 2 o 4 GB: algunos juegos no arrancan bien con menos."));
        if (ram is < 12) l.Add(("La RAM es el límite", $"Con {ram:0.#} GB{(shared ? ", compartidos con la gráfica," : "")} muchos juegos actuales van a tirones. El modo libera lo que puede, pero 16 GB es otro nivel."));
        if (shared) l.Add(("Usa el escalado del controlador", "Si la aplicación de AMD o Intel ofrece escalado a pantalla completa (por ejemplo, Radeon Super Resolution), actívalo: la imagen a baja resolución se verá más nítida."));
        return l;
    }
}

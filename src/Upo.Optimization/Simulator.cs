using Upo.Core;

namespace Upo.Optimization;

/// <summary>Equipo supuesto o real. null = dato desconocido, que nunca se rellena.</summary>
public sealed record SimPc(string Cpu, int? Cores, int? Threads, string Gpu, bool Integrated, double? Ram, int? Sticks, int? RamSpeed, int? RamRated, double? GpuGb, bool? Ssd, double? Fps1080Low, bool Laptop = false)
{
    /// <summary>Lo que queda para Windows y el juego: los gráficos integrados se quedan con su parte.</summary>
    public double? Usable => Ram is { } r ? r - (Integrated ? GpuGb ?? 0 : 0) : null;
}
public enum Fit { Ok, Short, Unknown }
public sealed record SimRow(string Part, string Yours, string Minimum, string Recommended, Fit Fit, string Note);
/// <summary>Estimación a partir de mediciones publicadas; Measured solo es true cuando la cifra está publicada tal cual.</summary>
public sealed record SimStep(string Name, double Fps, bool Measured, string Basis);
public enum Who { Aplicacion, Modo, Tu, Bios, Pieza, Juego }
public enum Weight { Alto, Medio, Bajo }
/// <param name="Catalog">Prefijo de las fichas del catálogo que lo aplican.</param>
public sealed record Solution(string Id, Category Area, Who Who, Weight Weight, string Title, string Why, string How, string? Source = null, string? Catalog = null);

/// <summary>Cyberpunk 2077 frente a un equipo. Requisitos: ficha de Steam (1091500), leída el 22/12/2026.</summary>
public static class Simulator
{
    public const string SteamUrl = "https://store.steampowered.com/app/1091500/", Vega = "https://technical.city/en/gpu/Radeon-Vega-7", R760 = "https://technical.city/en/gpu/Radeon-760M",
        Channels = "https://www.tomshardware.com/reviews/amd-ryzen-7-5700g-review/3", Fsr = "https://www.thefpsreview.com/2024/02/19/amd-ryzen-8700g-8600g-apu-gaming-performance-in-17-games-vs-5700g/4";
    public const double MinRam = 12, RecRam = 16, DualGain = 1.82, FsrGain = 1.37;

    public static readonly IReadOnlyList<(string Name, SimPc Pc)> Presets =
    [
        ("Ryzen 5 5600G (Vega 7)", new("Ryzen 5 5600G", 6, 12, "Radeon Vega 7 (integrada)", true, 8, 1, 2666, 3200, 0.5, true, 18)),
        ("Ryzen 5 8600G (Radeon 760M)", new("Ryzen 5 8600G", 6, 12, "Radeon 760M (integrada)", true, 16, 1, 4800, 5200, 0.5, true, 30)),
        ("Ryzen 5 3400G (Vega 11)", new("Ryzen 5 3400G", 4, 8, "Radeon Vega 11 (integrada)", true, 8, 1, 2400, 2933, 0.5, true, null)),
    ];

    public static SimPc From(AuditReport r)
    {
        var g = HardwareCeiling.Main(r); var cpu = r.Fact("cpu.name")?.Value as string ?? "Procesador desconocido"; var s = r.Data.Get<MemoryStick>(); var slow = s?.Where(x => x.Configured > 0 && x.Declared > 0).OrderBy(x => x.Configured).FirstOrDefault(); var media = r.Fact("disk.system.media")?.Value as string;
        double? fps = g?.IsIntegratedHeuristic != true ? null : cpu.Contains("5600G", StringComparison.OrdinalIgnoreCase) ? 18 : cpu.Contains("8600G", StringComparison.OrdinalIgnoreCase) ? 30 : null;
        return new(cpu.Trim(), (int?)r.Number("cpu.cores"), (int?)r.Number("cpu.threads"), g?.Name ?? "Gráfica desconocida", g?.IsIntegratedHeuristic == true, r.Number("mem.installed") ?? r.Number("mem.total"), s is { Count: > 0 } ? s.Count : null, (int?)slow?.Configured, (int?)slow?.Declared, g is null ? null : g.DedicatedBytes / 1073741824.0,
            media == "SSD" ? true : media?.StartsWith("HDD") == true ? false : null, fps, r.Flag("board.battery") == true);
    }

    public static IReadOnlyList<SimRow> Compare(SimPc p)
    {
        var u = p.Usable; var l = new List<SimRow>
        {
            new("Procesador", $"{p.Cpu}{(p.Cores is null ? "" : $" ({p.Cores} núcleos, {p.Threads} hilos)")}", "Core i7-6700 o Ryzen 5 1600", "Core i7-12700 o Ryzen 7 7800X3D", p.Cores is null ? Fit.Unknown : p.Cores >= 6 || p.Cores >= 4 && p.Threads >= 8 && !p.Integrated ? Fit.Ok : Fit.Short,
                p.Cores is null ? "No se conocen sus núcleos." : p.Cores >= 6 ? "Tiene al menos los 6 núcleos del Ryzen 5 1600. Es una comparación de núcleos, no una medición." : "Tiene menos núcleos que el Ryzen 5 1600. En zonas con mucha gente puede quedarse corto."),
            new("RAM", p.Ram is null ? "Desconocida" : p.Integrated ? $"{p.Ram:0.#} GB, {u:0.#} GB tras lo reservado para la gráfica" : $"{p.Ram:0.#} GB", "12 GB", "16 GB", u is null ? Fit.Unknown : p.Ram < MinRam - 0.6 || u < MinRam - 0.6 ? Fit.Short : Fit.Ok,
                u is null ? "" : u < MinRam - 0.6 ? $"Faltan unos {MinRam - u:0.#} GB para el mínimo. Windows usará el disco como memoria y habrá tirones." : p.Integrated ? "Cumple, pero la gráfica tomará prestada más RAM mientras juegas. El mínimo supone una placa con memoria propia." : "Cumple."),
            new("Gráfica", p.Gpu + (p.GpuGb is { } v ? $", {v:0.#} GB propios" : ""), "GTX 1060 6 GB, RX 580 8 GB o Arc A380", "RTX 2060 SUPER, RX 5700 XT o Arc A770", p.Integrated ? Fit.Short : p.GpuGb is null ? Fit.Unknown : p.GpuGb < 5.5 ? Fit.Short : Fit.Unknown,
                p.Integrated ? "Por debajo del mínimo publicado: es lo que más limita." : p.GpuGb < 5.5 ? "Tiene menos memoria que las gráficas del mínimo." : "Tiene memoria suficiente. Su potencia no se puntúa sin medirla."),
            new("Disco", p.Ssd switch { true => "SSD", false => "Disco mecánico", _ => "Desconocido" }, "SSD, 70 GB libres", "SSD, 70 GB libres", p.Ssd switch { true => Fit.Ok, false => Fit.Short, _ => Fit.Unknown }, p.Ssd == false ? "El juego exige un SSD." : ""),
        };
        return l;
    }

    /// <summary>
    /// Modelo mínimo: tiempo por fotograma = parte fija + parte proporcional a los píxeles. Se ajusta con una sola medición publicada
    /// (8600G, calidad baja: +37 % con FSR Calidad, que dibuja 4/9 de los píxeles). Por eso todo salvo el dato de partida es estimación.
    /// </summary>
    public static double Scale(double pixels) { var b = (1 - 1 / FsrGain) / (1 - 4 / 9.0); return 1 / (1 - b + b * pixels); }

    public static IReadOnlyList<SimStep> Ladder(SimPc p)
    {
        if (p.Fps1080Low is not { } f) return [];
        var l = new List<SimStep>(); var one = p.Sticks == 1;
        if (one) l.Add(new("Como está: 1080p, calidad baja, un módulo de RAM", f / DualGain, false, "Medición con dos módulos, dividida por la diferencia que midió Tom's Hardware en un 5700G a 1080p (82 %)."));
        l.Add(new(one ? "Con dos módulos de RAM" : "1080p, calidad baja", f, true, "Cifra publicada por Technical City para estos gráficos. Se supone que usa doble canal."));
        l.Add(new("1080p con FSR en Calidad", f * FsrGain, false, "Aumento del 37 % que midió The FPS Review con un 8600G en este juego."));
        l.Add(new("720p con FSR en Calidad", f * Scale(4 / 9.0 * 4 / 9.0), false, "Extrapolado por número de píxeles."));
        l.Add(new("720p con FSR en Rendimiento", f * Scale(4 / 9.0 / 4), false, "Extrapolado por número de píxeles. La imagen queda muy borrosa."));
        return l;
    }
    public static string Verdict(SimPc p)
    {
        var l = Ladder(p); if (l.Count == 0) return p.Integrated ? "No hay una medición publicada y fiable de Cyberpunk 2077 con estos gráficos, así que no se estiman FPS." : "Con placa dedicada no se estiman FPS: mídelos en la sección Medir.";
        var ok = l.FirstOrDefault(s => Math.Round(s.Fps) >= 30); var ram = p.Usable < MinRam - 0.6 ? " Además falta RAM: habrá tirones aunque la media sea buena." : "";
        return (ok is null ? $"Ni en el mejor caso llega a 30 FPS de media: se queda en unos {l.Max(s => s.Fps):0}." : $"Llega a unos 30 FPS de media en este paso: «{ok.Name}». Es la media, así que habrá momentos por debajo.") + ram;
    }

    public static IReadOnlyList<Solution> Solutions(SimPc p)
    {
        var l = new List<Solution>(); var tight = p.Usable is < 15; var small = p.Usable is < MinRam - 0.6;
        void A(string id, Category a, Who w, Weight k, string t, string why, string how, string? src = null, string? cat = null) => l.Add(new(id, a, w, k, t, why, how, src, cat));
        const string opt = "Márcalo en Optimizaciones.", mode = "Actívalo en Máximo rendimiento.", learn = "https://learn.microsoft.com/";

        // ---- Piezas y BIOS: lo único con una mejora medida en gráficos integrados ----
        if (p.Integrated && p.Sticks == 1) A("hw.dual", Category.Memoria, Who.Pieza, Weight.Alto, "Poner un segundo módulo de RAM igual", "Los gráficos integrados usan la RAM como memoria de vídeo. En un 5700G, dos módulos dieron un 74 % más a 720p y un 82 % más a 1080p.", "Compra uno igual al que tienes y colócalos en las ranuras que indique el manual de la placa.", Channels);
        if (!p.Integrated && p.Sticks == 1) A("hw.dual", Category.Memoria, Who.Pieza, Weight.Medio, "Poner un segundo módulo de RAM igual", "Con uno solo, el procesador lee la memoria por un único canal.", "Compra uno igual y usa las ranuras que indique el manual de la placa.", "https://www.techspot.com/article/3066-single-stick-vs-dual-channel-ram/");
        if (p.RamSpeed is { } s && p.RamRated is { } d && s < d * 0.95) A("bios.xmp", Category.Memoria, Who.Bios, Weight.Alto, $"Activar XMP o EXPO: de {s} a {d} MT/s", "La RAM trabaja por debajo de su velocidad." + (p.Integrated ? " Con gráficos integrados, eso también frena a la gráfica." : ""), "En la BIOS, activa el perfil XMP, DOCP o EXPO. Si el equipo falla, vuelve al valor anterior.");
        if (p.Usable < MinRam - 0.6) A("hw.ram", Category.Memoria, Who.Pieza, Weight.Alto, "Llegar a 16 GB de RAM", "El juego pide 12 GB como mínimo, y con gráficos integrados una parte se la queda la gráfica.", "Si añades el segundo módulo, elige uno que sume 16 GB.", SteamUrl);
        if (p.Integrated && p.GpuGb is < 1.9 && p.Ram >= 15) A("bios.uma", Category.Gpu, Who.Bios, Weight.Medio, "Reservar 2 GB para la gráfica", "Algunos juegos miran la memoria reservada y bajan texturas o fallan si es muy poca.", "En la BIOS, sube «UMA Frame Buffer Size» a 2 GB. Con más, quitas RAM al juego.");
        if (p.Integrated && p.GpuGb is < 1.9 && p.Ram < 15) A("bios.uma-keep", Category.Gpu, Who.Bios, Weight.Medio, "No reservar más memoria para la gráfica", "Con tan poca RAM, lo que reserves se lo quitas a Windows y al juego. La gráfica ya toma prestada la que necesita.", "En la BIOS, deja «UMA Frame Buffer Size» en Auto o 512 MB.");
        if (p.Ssd == false) A("hw.ssd", Category.Almacenamiento, Who.Pieza, Weight.Alto, "Pasar Windows y el juego a un SSD", "El juego exige un SSD. En un disco mecánico habrá tirones al recorrer la ciudad.", "Instala un SSD con al menos 100 GB libres para el juego y la paginación.", SteamUrl);
        A("bios.update", Category.Windows, Who.Bios, Weight.Bajo, "Actualizar la BIOS si hay mejoras de memoria", "En Ryzen, las versiones nuevas suelen admitir mejor la RAM rápida.", "Solo desde la web del fabricante de la placa y sin cortes de luz. Si todo va bien, no es urgente.");
        A("hw.cool", Category.Cpu, Who.Tu, Weight.Medio, "Limpiar el disipador y comprobar la temperatura", p.Integrated ? "Procesador y gráfica comparten disipador y energía: si se calienta, bajan los dos." : "Si se calienta, el procesador baja su velocidad.", "Quita el polvo con el equipo apagado y mira la temperatura jugando.");
        if (p.Laptop) A("hw.plug", Category.Windows, Who.Tu, Weight.Alto, "Jugar con el cargador conectado", "Con batería, el equipo limita procesador y gráfica.", "Conecta el cargador original antes de abrir el juego.");

        // ---- Modo máximo rendimiento ----
        if (p.Integrated) A("mode.res", Category.Gpu, Who.Modo, Weight.Alto, "Bajar toda la pantalla a 1280 × 720 mientras juegas", "Se dibujan un 56 % menos de píxeles que a 1080p.", mode + " Al cerrar el juego vuelve a la resolución anterior.", Fsr);
        A("mode.close", Category.Memoria, Who.Modo, tight ? Weight.Alto : Weight.Medio, "Cerrar los programas que no uses", "Es la forma más directa de recuperar RAM.", mode + " La lista muestra cuánta usa cada uno.");
        A("mode.trim", Category.Memoria, Who.Modo, tight ? Weight.Medio : Weight.Bajo, "Quitar a los programas de fondo la RAM que no usan", "Windows la deja libre para el juego. Si vuelven a necesitarla, la recuperan.", mode, learn + "windows/win32/api/psapi/nf-psapi-emptyworkingset");
        A("mode.ecoqos", Category.Cpu, Who.Modo, Weight.Medio, "Frenar los programas de fondo", "Windows los ejecuta en modo eficiente y deja el procesador para el juego.", mode, learn + "windows/win32/procthread/quality-of-service");
        A("mode.priority", Category.Cpu, Who.Modo, Weight.Bajo, "Dar prioridad al juego", "Cuando el procesador está lleno, el juego pasa antes que lo demás.", mode, learn + "windows/win32/procthread/scheduling-priorities");
        A("mode.power", Category.Cpu, Who.Modo, Weight.Medio, p.Integrated ? "Energía equilibrada con preferencia por el rendimiento" : "Plan de energía de alto rendimiento", p.Integrated ? "Procesador y gráfica comparten la energía: forzar el procesador al 100 % se la quita a la gráfica." : "Evita que el procesador baje de frecuencia entre fotogramas.", mode, learn + "windows/win32/power/power-policy-settings");

        // ---- Catálogo: se aplica, se verifica y se deshace desde la aplicación ----
        foreach (var x in LeanSettings.All) A(x.Id, x.Category, Who.Aplicacion, tight && !x.Costly ? Weight.Medio : Weight.Bajo, x.Name, x.Reason + " " + x.Benefit, opt + " Lo que pierdes: " + x.Loss, x.Doc, x.Id);
        A("cat.startup", Category.Memoria, Who.Aplicacion, tight ? Weight.Alto : Weight.Medio, "Quitar programas del inicio de Windows", "Cada uno ocupa RAM desde que enciendes el equipo.", opt + " Eliges uno por uno.", learn + "windows/win32/setupapi/run-and-runonce-registry-keys", "startup.");
        A("cat.tasks", Category.Procesos, Who.Aplicacion, Weight.Medio, "Quitar tareas de terceros al iniciar sesión", "Hay programas que arrancan así y no aparecen en la lista de inicio.", opt + " Se protegen la seguridad y los controladores.", learn + "windows/win32/taskschd/task-scheduler-start-page", "task.logon.");
        A("cat.orphan", Category.Procesos, Who.Aplicacion, Weight.Bajo, "Quitar tareas de programas que ya no existen", "Windows intenta abrirlos una y otra vez.", opt, learn + "windows/win32/taskschd/task-scheduler-start-page", "task.orphan.");
        A("cat.visual", Category.Gpu, Who.Aplicacion, p.Integrated ? Weight.Medio : Weight.Bajo, "Quitar animaciones y sombras de Windows", "El escritorio usa la misma gráfica que el juego. Se nota en el escritorio más que a pantalla completa.", opt, learn + "windows/win32/api/winuser/nf-winuser-systemparametersinfow", "windows.visual.");
        A("cat.gamemode", Category.Videojuegos, Who.Aplicacion, Weight.Medio, "Tener activo el Modo de juego", "Windows evita instalar controladores y avisar de reinicios mientras juegas.", opt, "https://learn.microsoft.com/windows/apps/develop/settings/settings-windows-11", "gaming.mode.");
        A("cat.saver", Category.Windows, Who.Aplicacion, Weight.Alto, "Salir del plan Economizador", "Ese plan limita el procesador.", opt, learn + "windows/win32/power/power-policy-settings", "windows.power.balanced");
        A("cat.cpumax", Category.Cpu, Who.Aplicacion, Weight.Alto, "Permitir el 100 % del procesador", "Si el plan de energía lo limita, no alcanza su velocidad máxima.", opt, learn + "windows-hardware/customize/power-settings/options-for-perf-state-engine-maxperformance", "windows.power.cpu-max");
        A("cat.exec", Category.Memoria, Who.Aplicacion, Weight.Medio, "Deshacer el «truco» que fija el núcleo en la RAM", "Algunos optimizadores lo activan y reservan RAM para siempre.", opt, null, "restore.cfg.paging-executive");
        A("cat.cache", Category.Memoria, Who.Aplicacion, Weight.Medio, "Deshacer la caché de servidor", "Es un ajuste para servidores que quita RAM a los programas.", opt, null, "restore.cfg.large-cache");
        A("cat.prio", Category.Cpu, Who.Aplicacion, Weight.Medio, "Dar el procesador al programa que usas, no a los servicios", "Hay un ajuste de Windows que hace lo contrario.", opt, null, "restore.cfg.priority");
        A("cat.throttle", Category.Procesos, Who.Aplicacion, Weight.Bajo, "Recuperar el ahorro en segundo plano", "Si alguien lo desactivó, los programas de fondo gastan más procesador.", opt, learn + "windows/win32/procthread/quality-of-service", "restore.cfg.power-throttling");
        A("cat.prefetch", Category.Almacenamiento, Who.Aplicacion, Weight.Bajo, "Recuperar la precarga de Windows", "Sin ella, los programas tardan más en abrirse.", opt, null, "restore.cfg.prefetch");

        // ---- Windows y programas: lo haces tú ----
        A("win.driver", Category.Gpu, Who.Tu, Weight.Alto, "Actualizar el controlador gráfico", "Los controladores nuevos corrigen fallos y rendimiento de juegos concretos.", "Descárgalo solo de la web de AMD, Intel o NVIDIA.");
        if (p.Integrated) A("win.upscale", Category.Gpu, Who.Tu, Weight.Medio, "Activar el escalado del controlador", "La imagen a baja resolución se ve más nítida en toda la pantalla.", "En la aplicación de AMD, activa Radeon Super Resolution. No lo sumes al FSR del juego: elige uno.");
        A("win.pagefile", Category.Memoria, Who.Tu, small ? Weight.Alto : Weight.Medio, "Dejar que Windows administre la paginación", "Sin ella, el juego puede cerrarse al llenarse la RAM.", "En Memoria virtual, marca «Administrar automáticamente». Debe estar en el SSD.", learn + "troubleshoot/windows-client/performance/introduction-to-the-page-file");
        A("win.space", Category.Almacenamiento, Who.Tu, small ? Weight.Medio : Weight.Bajo, "Mantener libre al menos el 15 % del SSD", "Windows necesita sitio para la paginación, y un SSD lleno escribe más lento.", "Configuración > Sistema > Almacenamiento.");
        A("win.reboot", Category.Memoria, Who.Tu, Weight.Medio, "Reiniciar antes de jugar", "Devuelve la RAM que algún programa haya dejado ocupada.", "Usa «Reiniciar». «Apagar» conserva parte del sistema con el inicio rápido.");
        A("win.overlays", Category.Gpu, Who.Tu, Weight.Medio, "Quitar las capas de Discord, Steam y el controlador", "Dibujan encima del juego y ocupan RAM.", "Desactiva la superposición en los ajustes de cada programa.");
        A("win.discord", Category.Gpu, Who.Tu, Weight.Bajo, "Apagar la aceleración gráfica de Discord", "Compite con el juego por la misma gráfica.", "Discord > Ajustes > Avanzado. Si la llamada va peor, vuelve a activarla.");
        A("win.steam", Category.Memoria, Who.Tu, Weight.Bajo, "Activar el modo de bajo rendimiento de Steam", "La biblioteca de Steam es una página web que gasta RAM y gráfica.", "Steam > Parámetros > Biblioteca.");
        A("win.downloads", Category.Red, Who.Tu, Weight.Bajo, "No descargar mientras juegas", "Descomprimir descargas ocupa procesador y disco.", "Steam > Parámetros > Descargas. Haz lo mismo en las demás tiendas.");
        A("win.sync", Category.Almacenamiento, Who.Tu, Weight.Bajo, "Pausar OneDrive u otra nube", "Sincronizar lee el disco y usa procesador.", "En el icono de OneDrive, elige «Pausar sincronización».");
        A("win.extensions", Category.Memoria, Who.Tu, tight ? Weight.Medio : Weight.Bajo, "Quitar extensiones del navegador que no uses", "Muchas extensiones mantienen su propio proceso.", "Mira lo que gasta cada una en el administrador de tareas del navegador (Mayús + Esc).");
        A("win.monitor", Category.Gpu, Who.Tu, p.Integrated ? Weight.Medio : Weight.Bajo, "Apagar la segunda pantalla", "La gráfica dibuja las dos.", "Pulsa Windows + P y elige «Solo pantalla de PC».");
        A("win.scan", Category.Seguridad, Who.Tu, Weight.Bajo, "Mover el análisis del antivirus a otra hora", "Un análisis completo usa mucho disco y procesador. La protección sigue activa siempre.", "Cambia la hora del análisis programado. No desactives el antivirus.");
        A("win.uninstall", Category.Aplicaciones, Who.Tu, Weight.Bajo, "Desinstalar programas que no uses", "Algunos dejan servicios siempre en marcha.", "Configuración > Aplicaciones. Decide uno por uno.");

        // ---- Menú del juego: opcional, la aplicación no lo toca ----
        const string menu = "En el menú de gráficos del juego.";
        A("game.fsr", Category.Videojuegos, Who.Juego, Weight.Alto, "Usar FSR", "Dio un 37 % más de FPS a un 8600G en calidad baja.", menu + " Empieza por Calidad y baja a Rendimiento si hace falta.", Fsr);
        A("game.preset", Category.Videojuegos, Who.Juego, Weight.Alto, "Usar el ajuste de calidad Bajo", p.Fps1080Low is 18 ? "Con Vega 7 a 1080p se publican 18 FPS en Bajo y 14 en Medio." : p.Fps1080Low is 30 ? "Con la 760M a 1080p se publican 30 FPS en Bajo y 24 en Medio." : "Es el punto de partida para una gráfica por debajo del mínimo.", menu, p.Fps1080Low is 18 ? Vega : p.Fps1080Low is 30 ? R760 : null);
        A("game.textures", Category.Memoria, Who.Juego, tight ? Weight.Alto : Weight.Medio, "Texturas en Bajo", "Es lo que más memoria gráfica ocupa. En una integrada, esa memoria es tu RAM.", "Se cambia en el menú principal, sin partida cargada.");
        A("game.crowd", Category.Cpu, Who.Juego, Weight.Medio, "Densidad de multitud en Bajo", "Cada peatón es trabajo para el procesador.", "En el menú de juego, apartado de rendimiento.");
        A("game.rt", Category.Videojuegos, Who.Juego, Weight.Alto, "Trazado de rayos apagado", "Una gráfica por debajo del mínimo no puede con él.", menu);
        A("game.cap", Category.Videojuegos, Who.Juego, Weight.Medio, "Limitar a 30 FPS", "Un ritmo fijo se siente mejor que subir y bajar. No aumenta los FPS.", "En el menú de vídeo, activa el límite de FPS.");
        return l.OrderBy(x => x.Weight).ThenBy(x => x.Who).ToList();
    }
    public static string Name(Weight w) => w switch { Weight.Alto => "alta", Weight.Medio => "media", _ => "baja" };
    public static string Name(Who w) => w switch { Who.Aplicacion => "Lo aplica la aplicación", Who.Modo => "Modo máximo rendimiento", Who.Tu => "Lo haces tú en Windows", Who.Bios => "Lo haces tú en la BIOS", Who.Pieza => "Cambio de pieza", _ => "Menú del juego (opcional)" };
}

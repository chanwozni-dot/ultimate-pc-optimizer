using System.Globalization;
using Upo.Core;

namespace Upo.Optimization.Rules;

/// <summary>Hardware, memoria, gráficos, almacenamiento, red y estado de Windows.</summary>
public static class SystemRules
{
    internal static double Gb(long b) => b / 1073741824.0;
    internal static string Mb(long b) => $"{b / 1048576:N0} MB";
    private static Rule R(string id, string name, Category c, string sources, string condition, Action<RuleContext> run) => new(new(id, name, c, sources, condition), run);
    private static DiskInfo? DiskOf(RuleContext c, string path) => c.Need<DiskInfo>().FirstOrDefault(d => path.Length > 1 && d.Letters.Contains(path[..2], StringComparer.OrdinalIgnoreCase));

    public static IEnumerable<Rule> All()
    {
        // ---- Memoria ----
        yield return R("mem.pressure", "RAM ocupada × procesos que la usan", Category.Memoria, "GlobalMemoryStatusEx, procesos", "La memoria en uso alcanza el 80 %", c =>
        {
            var load = c.Num("mem.load"); var top = c.Need<ProcessGroup>().Take(5).ToList(); if (load < 80) return;
            c.Say(load >= 90 ? FindingState.Problem : FindingState.Improvable, $"La RAM está al {load:0} %", "Los que más usan: " + string.Join("; ", top.Select(g => $"{g.Name} ({Mb(g.WorkingSetBytes)})")) + ". Las cifras incluyen memoria compartida.", "Cierra los que no necesites antes de jugar. La aplicación no finaliza procesos.");
        });
        yield return R("mem.pagefile-disk", "Archivo de paginación × tipo de disco", Category.Memoria, "Win32_PageFileUsage, MSFT_PhysicalDisk", "La paginación está en un HDD y existe un SSD", c =>
        {
            foreach (var f in c.Need<PageFile>()) if (DiskOf(c, f.Path) is { } d && d.Media.StartsWith("HDD") && c.Need<DiskInfo>().Any(x => x.Media == "SSD" && x.Letters.Count > 0))
                c.Say(FindingState.Improvable, "La memoria virtual está en un disco mecánico", $"{f.Path} está en {d.Name}. Cuando falta RAM, el equipo se vuelve mucho más lento.", c.Report.Data.Get<VolumeInfo>()?.Where(v => DiskOf(c, v.Letter)?.Media == "SSD").Any(v => v.Free > v.Total * 0.15) == true ? "En Memoria virtual, deja que Windows la administre en el SSD." : "El SSD casi no tiene sitio: libera espacio antes de pasarla allí.", key: f.Path);
        });
        yield return R("mem.reserved", "RAM instalada × utilizable", Category.Memoria, "SMBIOS, GlobalMemoryStatusEx, DXGI", "Windows no puede usar más de 1,5 GB instalados", c =>
        {
            var lost = c.Num("mem.installed") - c.Num("mem.total"); if (lost <= 1.5) return; var igpu = c.Need<GpuInfo>().Any(g => g.IsIntegratedHeuristic) && lost <= c.Num("mem.installed") * 0.25;
            c.Say(igpu ? FindingState.DoNotModify : FindingState.Improvable, $"{lost:0.0} GB de RAM están reservados", igpu ? "Es normal: los gráficos integrados reservan parte de la RAM." : "Es más de lo que explicarían unos gráficos integrados, si los hay.", igpu ? null : "Comprueba que «Cantidad máxima de memoria» no esté marcada en msconfig y que los módulos hagan buen contacto.");
        });
        yield return R("mem.mixed", "Módulos de RAM distintos", Category.Memoria, "SMBIOS", "Los módulos difieren en capacidad o velocidad declarada", c =>
        {
            var m = c.Need<MemoryStick>(); c.Require(m.Count > 1, "Hay menos de dos módulos.");
            if (m.Select(x => (x.Bytes, x.Declared)).Distinct().Count() > 1) c.Say(FindingState.Improvable, "Los módulos de RAM no son iguales", string.Join("; ", m.Select(x => $"{x.Slot}: {Gb(x.Bytes):0} GB a {x.Declared} MT/s")) + ". Todos trabajan a la velocidad del más lento y parte puede quedar en un solo canal.", "Si amplías, usa módulos de un mismo kit.");
        });
        yield return R("mem.nonpaged", "Posible fuga en un controlador", Category.Memoria, "GetPerformanceInfo", "La memoria no paginada supera 2 GB", c =>
        {
            if (c.Num("mem.nonpaged") is > 2 and var n) c.Say(FindingState.Problem, $"El núcleo retiene {n:0.0} GB que no se pueden liberar", "Suele indicar una fuga en un controlador, a menudo de red o antivirus.", "Reinicia y vuelve a analizar. Si crece con las horas, actualiza los controladores.");
        });
        yield return R("proc.handles", "Procesos con recursos sin liberar", Category.Procesos, "API de procesos", "Un proceso mantiene más de 50.000 identificadores", c =>
        {
            foreach (var p in c.Need<ProcessInfo>().Where(p => p.Handles > 50_000)) c.Say(FindingState.Improvable, $"{p.Name} acumula {p.Handles:N0} identificadores", "Puede ser una fuga: con el tiempo ralentiza el equipo.", "Reinicia ese programa y actualízalo.", key: p.Name + p.Pid);
        });
        // ---- Procesador ----
        yield return R("cpu.hog", "Uso de CPU × aplicación", Category.Cpu, "Tiempos de proceso (3 s)", "Un programa usa más del 15 % de toda la CPU", c =>
        {
            foreach (var g in c.Need<ProcessGroup>().Where(g => g.CpuPercent > 15 && !g.Name.StartsWith("upo-audit") && g.Name is not ("WmiPrvSE" or "UltimatePcOptimizer")))
                c.Say(FindingState.Improvable, $"{g.Name} usa el {g.CpuPercent:0} % de la CPU", $"Medido durante 3 s{(g.Publisher is null ? "" : $", editor {g.Publisher}")}. Puede ser un pico puntual.", "Haz el análisis especializado para confirmar si se mantiene.", key: g.Name);
        });
        yield return R("cpu.sustained", "Consumo sostenido × aplicación", Category.Cpu, "Medición sostenida", "Un programa mantiene más del 10 % de CPU durante toda la medición", c =>
        {
            foreach (var g in c.Need<SustainedLoad>().Where(g => g.Cpu > 10 && g.Name is not ("upo-audit" or "UltimatePcOptimizer"))) { c.Replaces("cpu.hog:" + g.Name); c.Say(FindingState.Problem, $"{g.Name} mantiene un {g.Cpu:0} % de CPU", $"Media de {c.Report.Text("sample.seconds")}{(g.Company is null ? "" : $", editor {g.Company}")}.", "Si no lo estás usando, ciérralo o revisa por qué trabaja en segundo plano.", key: g.Name); }
        });
        yield return R("mem.growth", "Programas cuya memoria no deja de crecer", Category.Memoria, "Memoria privada durante la medición de 5 min", "Un proceso crece en todas las lecturas y gana más de 100 MB", c =>
        {
            foreach (var g in c.Need<MemoryGrowth>().Where(g => g.To - g.From > 100L << 20 && g.Name is not ("upo-audit" or "UltimatePcOptimizer")).DistinctBy(g => g.Name)) c.Say(FindingState.Improvable, $"{g.Name} ganó {Mb(g.To - g.From)} en {g.Seconds / 60} minutos", $"Pasó de {Mb(g.From)} a {Mb(g.To)} sin bajar nunca. Puede ser una fuga o que esté trabajando.", "Reinicia ese programa. Si vuelve a crecer, actualízalo.", key: g.Name);
        });
        yield return R("mem.paging", "Falta de RAM × lecturas del disco", Category.Memoria, "Contador PageReads, medición sostenida", "Más de 50 lecturas por segundo con menos del 15 % de RAM libre", c =>
        {
            var reads = c.Num("sample.reads"); var low = c.Num("sample.ram.min"); if (reads > 50 && low < c.Num("mem.total") * 0.15) c.Say(FindingState.Problem, "Windows usa el disco porque falta RAM", $"{reads:0} lecturas por segundo de mediana, con un mínimo de {low:0.0} GB libres.", "Cierra programas antes de jugar. Si pasa a menudo, necesitas más RAM.");
        });
        yield return R("cpu.dpc", "Controladores que ocupan el procesador", Category.Cpu, "Contadores DPC e interrupciones, medición sostenida", "Superan el 15 % de la CPU de mediana", c =>
        {
            if (c.Num("sample.dpc") is > 15 and var v) c.Say(FindingState.Problem, $"Los controladores usan el {v:0} % del procesador", "Suele causar tirones y cortes de sonido.", "Actualiza los controladores de red, sonido y gráfica desde la web del fabricante.");
        });
        yield return new(new("cpu.max-capped", "CPU limitada por el plan de energía", Category.Cpu, "PowerReadACValueIndex", "El máximo de CPU con corriente es menor que 100 %") { Risk = RiskLevel.Medium, Benefit = "La CPU puede usar toda su frecuencia", Apply = "PowerWriteACValueIndex", Verify = "Relectura del valor", Revert = "Restaura el porcentaje original" }, c =>
        {
            var max = c.Num("power.cpu.max"); if (c.Report.Fact("power.scheme.guid")?.Value is not string g) throw new MissingDataException("Plan activo desconocido.");
            var def = new OptimizationDefinition { Id = "windows.power.cpu-max", Name = "Permitir el 100 % de la CPU con corriente", Category = Category.Cpu, Description = "Cambia el estado máximo del procesador en el plan activo.", Reason = "Un máximo menor que 100 % impide alcanzar la frecuencia turbo.", Benefit = "Más rendimiento de CPU cuando un juego la necesita.", BenefitLevel = BenefitLevel.Significant,
                Risks = "Más calor y ruido. Hay quien lo limita a propósito para bajar la temperatura.", Risk = RiskLevel.Medium, Compatibility = "Windows 10 y 11", ApplyMethod = "PowerWriteACValueIndex sobre el plan activo.", Documentation = "https://learn.microsoft.com/windows-hardware/customize/power-settings/options-for-perf-state-engine-maxperformance" };
            c.Offer(max >= 100 ? new(def, FindingState.AlreadyOptimal, "100 %", "100 %", "La CPU no está limitada.", []) : new(def, FindingState.Problem, $"{max:0} %", "100 %", "El plan activo limita la CPU. No viene marcado por si lo hiciste para reducir calor.", [new("cpu-max", g, SettingValue.DWord((int)max), SettingValue.DWord(100))], false));
        });
        yield return R("power.saver", "Ahorro de energía con el equipo enchufado", Category.Windows, "GetSystemPowerStatus", "El ahorro está activo con corriente", c => { if (c.Flag("power.saver") && c.Flag("power.ac")) c.Say(FindingState.Improvable, "El ahorro de energía está activo aunque hay corriente", "Limita la actividad en segundo plano y el brillo.", "Desactívalo en Configuración > Sistema > Energía."); });
        yield return R("power.laptop-high", "Plan de energía × batería", Category.Windows, "PowerGetActiveScheme, batería", "Un portátil usa un plan de máximo rendimiento", c =>
        {
            c.Require(c.Flag("board.battery"), "El equipo no tiene batería."); if (c.Report.Fact("power.scheme.guid")?.Value is not string g) throw new MissingDataException("Plan activo desconocido.");
            if (g is "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c" or "e9a42b02-d5df-448d-aa00-03f14749eb61") c.Say(FindingState.Improvable, "El portátil usa un plan de alto rendimiento", "Con batería reduce la autonomía y puede calentar más, lo que baja la frecuencia en sesiones largas.", "Usa Equilibrado cuando no juegues enchufado.");
        });
        // ---- Gráficos ----
        yield return R("gpu.driver-age", "Antigüedad del controlador gráfico", Category.Gpu, "Win32_VideoController", "El controlador tiene más de 18 meses", c =>
        {
            foreach (var g in c.Need<GpuInfo>()) if (DateTime.TryParseExact(g.DriverDate, "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d < DateTime.Now.AddMonths(-18))
                c.Say(FindingState.Improvable, $"El controlador de {g.Name} es de {d:MM/yyyy}", $"Versión {g.Driver}. Los juegos recientes pueden necesitar correcciones posteriores. En GPU antiguas puede ser la última que existe.", "Consulta la página oficial del fabricante de la GPU.", key: g.Name);
        });
        yield return R("gpu.reset-driver", "Reinicios de GPU × controlador", Category.Gpu, "Eventos Display 4101, Win32_VideoController", "Windows reinició el controlador gráfico en 30 días", c =>
        {
            var n = c.Num("events.display"); var g = c.Need<GpuInfo>(); if (n < 1) return; c.Replaces("events.display");
            c.Say(FindingState.Problem, $"El controlador gráfico dejó de responder {n:0} veces en 30 días", string.Join("; ", g.Select(x => $"{x.Name}, controlador {x.Driver} ({x.DriverDate})")) + ". Produce congelaciones y cierres de juegos.", "Reinstala el controlador oficial y quita el overclock de la GPU.");
        });
        yield return R("gpu.features", "GPU × funciones gráficas de los juegos", Category.Videojuegos, "D3D12CreateDevice, manifiestos de juegos", "Ninguna GPU admite Direct3D 12 nivel 12_0 y hay juegos", c =>
        {
            c.Require(c.Need<GameInfo>().Count > 0, "No se detectaron juegos."); var g = c.Need<GpuInfo>().Where(x => x.FeatureLevel is not null).ToList(); if (g.Count == 0) throw new MissingDataException("Nivel de Direct3D desconocido.");
            if (g.All(x => x.FeatureLevel!.StartsWith("11"))) c.Say(FindingState.Incompatible, "Algunos juegos modernos no funcionarán con esta GPU", $"Nivel máximo: {g[0].FeatureLevel}. Muchos juegos recientes exigen 12_0 o superior; ningún ajuste lo cambia.");
        });
        yield return R("gpu.vram-games", "VRAM × juegos instalados", Category.Videojuegos, "DXGI, manifiestos de juegos", "La GPU principal tiene menos de 4 GB y hay juegos", c =>
        {
            c.Require(c.Need<GameInfo>().Count > 0, "No se detectaron juegos."); var g = c.Need<GpuInfo>().MaxBy(x => x.DedicatedBytes) ?? throw new MissingDataException("Sin GPU física.");
            if (Gb(g.DedicatedBytes) < 3.9) c.Say(FindingState.Opportunity, $"{g.Name} tiene {Gb(g.DedicatedBytes):0.#} GB de VRAM", "Si un juego la supera, usa la RAM y aparecen tirones.", "Baja primero la calidad de texturas y la resolución de sombras.");
        });
        // ---- Almacenamiento ----
        yield return R("disk.games-hdd", "Juegos × tipo de disco × espacio", Category.Videojuegos, "Manifiestos, MSFT_PhysicalDisk, espacio libre", "Hay juegos en un HDD y existe un SSD", c =>
        {
            var hdd = c.Need<GameInfo>().Where(g => DiskOf(c, g.Folder)?.Media.StartsWith("HDD") == true).ToList(); var ssd = c.Need<VolumeInfo>().Where(v => DiskOf(c, v.Letter)?.Media == "SSD").MaxBy(v => v.Free);
            c.Require(c.Need<GameInfo>().Count > 0, "No se detectaron juegos."); if (hdd.Count == 0 || ssd is null) return;
            var room = ssd.Free - (long)(ssd.Total * 0.15); var fit = hdd.Where(g => g.SizeBytes is { } s && s < room).OrderByDescending(g => g.SizeBytes).ToList();
            c.Say(FindingState.Opportunity, $"{hdd.Count} juegos están en un disco mecánico", fit.Count > 0 ? $"Caben en {ssd.Letter} sin bajar del 15 % libre (de uno en uno): " + string.Join(", ", fit.Take(8).Select(g => $"{g.Name} ({Gb(g.SizeBytes!.Value):0} GB)")) + "." : $"Ninguno cabe en {ssd.Letter} manteniendo un 15 % libre: solo hay {Gb(ssd.Free):0} GB.",
                fit.Count > 0 ? "Muévelos desde el propio lanzador. Mejora los tiempos de carga, no los FPS medios." : "Libera espacio en el SSD antes de mover juegos.");
        });
        yield return R("disk.system-full", "Espacio del SSD de Windows × contenido movible", Category.Almacenamiento, "Espacio libre, manifiestos de juegos", "La unidad de Windows tiene menos del 15 % libre", c =>
        {
            var sys = Path.GetPathRoot(Environment.SystemDirectory)![..2]; var v = c.Need<VolumeInfo>().FirstOrDefault(x => x.Letter.Equals(sys, StringComparison.OrdinalIgnoreCase)) ?? throw new MissingDataException("Unidad del sistema no leída."); var pct = 100.0 * v.Free / v.Total; if (pct >= 15) return;
            var games = (c.Report.Data.Get<GameInfo>() ?? []).Where(g => g.Folder.StartsWith(sys, StringComparison.OrdinalIgnoreCase) && g.SizeBytes > 1L << 30).OrderByDescending(g => g.SizeBytes).Take(5).ToList(); var other = c.Need<VolumeInfo>().Where(x => x != v).MaxBy(x => x.Free); c.Replaces($"vol.{sys}.low");
            c.Say(pct < 10 ? FindingState.Problem : FindingState.Improvable, $"Quedan {Gb(v.Free):0} GB en {sys} ({pct:0} %)", "Windows necesita espacio para actualizaciones, paginación y temporales, y un SSD casi lleno escribe más lento." + (c.Report.Number("disk.temp") is > 1 and var t ? $" Hay {t:0.0} GB de temporales del usuario." : "") + (games.Count > 0 ? " Juegos grandes aquí: " + string.Join(", ", games.Select(g => $"{g.Name} ({Gb(g.SizeBytes!.Value):0} GB)")) + "." : ""),
                "Usa Configuración > Almacenamiento." + (other is not null ? $" En {other.Letter} hay {Gb(other.Free):0} GB libres para archivos grandes." : ""));
        });
        yield return R("disk.busy", "Disco saturado en reposo", Category.Almacenamiento, "Contador PhysicalDisk, medición sostenida", "La ocupación mediana supera el 60 %", c => { foreach (var d in c.Need<DiskLoad>().Where(d => d.BusyPercent > 60)) c.Say(FindingState.Problem, $"El disco {d.Disk} está ocupado al {d.BusyPercent:0} %", "Mediana de la medición, sin carga generada por el análisis.", "Mira en el Monitor de recursos qué proceso lee o escribe.", key: d.Disk); });
        yield return R("disk.wear", "Desgaste y errores de los discos", Category.Almacenamiento, "MSFT_StorageReliabilityCounter", "Desgaste ≥ 80 % o errores no corregidos", c =>
        {
            foreach (var g in c.Deep(@"root\Microsoft\Windows\Storage:MSFT_StorageReliabilityCounter").GroupBy(o => o.Instance))
            {
                long V(string p) => long.TryParse(g.FirstOrDefault(o => o.Property == p)?.Value, out var n) ? n : 0; var bad = V("ReadErrorsUncorrected") + V("WriteErrorsUncorrected");
                if (V("Wear") >= 80 || bad > 0) c.Say(FindingState.Problem, "Un disco muestra desgaste o errores", $"Desgaste {V("Wear")} %, {bad} errores no corregidos.", "Haz una copia de seguridad cuanto antes.", key: g.Key);
            }
        });
        // ---- Red ----
        yield return R("net.slow-link", "Cable de red a baja velocidad", Category.Red, "GetAdaptersAddresses", "Ethernet enlaza a 100 Mbps o menos", c =>
        {
            var l = c.Need<NetLink>().Where(x => x.Ethernet).ToList(); c.Require(l.Count > 0, "No hay conexión por cable activa.");
            foreach (var n in l.Where(n => n.Mbps is > 0 and <= 100)) c.Say(FindingState.Improvable, $"{n.Name} enlaza a {n.Mbps} Mbps", "Limita las descargas. Suele deberse a un cable dañado o a un router antiguo.", "Prueba un cable Cat 5e o superior y otro puerto.", key: n.Name);
        });
        // ---- Windows ----
        yield return R("win.stability", "Apagados × pantallazos × errores de hardware", Category.Windows, "Eventos Kernel-Power, WER, WHEA y disco", "Hay 2 o más apagados inesperados en 30 días", c =>
        {
            var (off, bsod, whea, disk) = (c.Num("events.power"), c.Num("events.bugcheck"), c.Num("events.whea"), c.Num("events.disk")); if (off < 2) return; c.Replaces("events.power");
            var why = whea > 0 ? $"También hay {whea:0} errores de hardware: apunta a CPU, RAM o placa." : bsod > 0 ? $"También hay {bsod:0} pantallazos azules: apunta a un controlador o a la RAM." : disk > 0 ? $"También hay {disk:0} errores de disco." : "No hay pantallazos azules ni errores de hardware o disco registrados. Encaja con cortes de luz, apagar con el botón, la fuente de alimentación o bloqueos totales, pero no permite saber cuál.";
            c.Say(FindingState.Problem, $"El equipo se apagó sin cerrar Windows {off:0} veces en 30 días", why, whea > 0 || bsod > 0 ? "Vuelve a valores de fábrica en la UEFI y prueba la RAM." : "Si no fuiste tú, comprueba la fuente, el enchufe y las temperaturas bajo carga.");
        });
        yield return R("win.reliability", "Índice de estabilidad de Windows", Category.Windows, "Win32_ReliabilityStabilityMetrics", "El índice actual es menor que 5 sobre 10", c =>
        {
            var last = c.Deep(@"root\cimv2:Win32_ReliabilityStabilityMetrics").Where(o => o.Property == "SystemStabilityIndex").MaxBy(o => o.Instance, StringComparer.Ordinal); if (!double.TryParse(last?.Value, CultureInfo.InvariantCulture, out var i)) throw new MissingDataException("Windows no publica el índice."); c.Explain($"Índice actual: {i:0.0} de 10.");
            if (i < 5) c.Say(FindingState.Problem, $"Windows puntúa la estabilidad con {i:0.0} de 10", "El Monitor de confiabilidad baja la nota con cada fallo de programas, controladores o apagados.", "Ejecuta «perfmon /rel» para ver qué falló cada día.");
        });
        yield return R("sec.unprotected", "Antivirus × servicio de Defender", Category.Seguridad, "Centro de seguridad, Win32_Service", "El antivirus no protege y Defender está detenido", c =>
        {
            var av = c.Report.Fact("sec.av")?.Value as string ?? throw new MissingDataException("Estado del antivirus desconocido."); if (av == "Correcto") return; var def = c.Need<ServiceInfo>().FirstOrDefault(s => s.Name.Equals("WinDefend", StringComparison.OrdinalIgnoreCase)); if (def?.State == "Running") return; c.Replaces("sec.av.state");
            c.Say(FindingState.Problem, "Es posible que el equipo no tenga antivirus activo", $"Estado según Windows: {av}. Registrados: {c.Report.Text("sec.av.products")}. El servicio de Microsoft Defender está detenido.", "Abre tu antivirus y reactiva la protección, o desinstálalo para que Defender tome el relevo.");
        });
        yield return R("sec.multiple-av", "Antivirus duplicados", Category.Seguridad, "SecurityCenter2", "Hay dos o más antivirus de terceros", c =>
        {
            var l = (c.Report.Fact("sec.av.products")?.Value as string ?? throw new MissingDataException("Lista de antivirus no disponible.")).Split(", ", StringSplitOptions.RemoveEmptyEntries).Where(x => !x.Contains("Defender")).ToList();
            if (l.Count > 1) c.Say(FindingState.Problem, "Hay varios antivirus registrados", string.Join(", ", l) + ". Dos a la vez se estorban y ralentizan cada archivo que abres.", "Conserva uno y desinstala el otro.");
        });
        yield return R("sec.ifeo", "Programas secuestrados por un depurador", Category.Seguridad, "Image File Execution Options", "Un programa tiene un depurador asociado", c => { foreach (var d in c.Need<IfeoDebugger>()) c.Say(FindingState.Problem, $"Al abrir {d.Image} se ejecuta otro programa", $"Comando: {d.Command}. Lo usan herramientas legítimas como Process Explorer, pero también malware y bloqueadores.", "Si no reconoces el programa, analiza el equipo.", key: d.Image); });
        yield return R("game.compat", "Modos de compatibilidad × juegos", Category.Videojuegos, "AppCompatFlags, manifiestos", "Un juego tiene un modo de compatibilidad de Windows antiguo", c =>
        {
            var games = c.Need<GameInfo>(); foreach (var l in c.Need<CompatLayer>().Where(l => games.Any(g => l.Executable.StartsWith(g.Folder, StringComparison.OrdinalIgnoreCase)) && new[] { "WIN7", "WIN8", "VISTA", "WINXP", "WIN98", "WIN95" }.Any(l.Layers.Contains)))
                c.Say(FindingState.Improvable, $"{Path.GetFileName(l.Executable)} usa un modo de compatibilidad", $"Ajuste: {l.Layers}. Puede desactivar funciones gráficas modernas.", "Quítalo en Propiedades > Compatibilidad si el juego funciona sin él.", key: l.Executable);
        });
        foreach (var k in ConfigChecks.All)
            yield return R(k.Id, k.Title, k.Category, "Registro " + k.Address, "El valor difiere del comportamiento recomendado", c => { var v = c.Need<ConfigValue>().FirstOrDefault(x => x.Id == k.Id) ?? throw new MissingDataException("El valor no se pudo leer."); Config(c, k, v.Value); });
    }

    /// <summary>Si existe un valor predeterminado seguro se ofrece volver a él; si no, solo se informa.</summary>
    private static void Config(RuleContext c, ConfigCheck k, object? value)
    {
        var bad = value is not null && k.Bad(value); if (k.Default is null) { if (bad) c.Say(k.State, k.Title, $"{k.Detail} Valor actual: {value}.", k.Action, k.Doc); return; }
        var shown = k.Default.Data ?? "Sin definir (predeterminado)"; var admin = k.Address.StartsWith("HKLM"); var name = k.Address[(k.Address.IndexOf('|') + 1)..];
        var def = new OptimizationDefinition { Id = "restore." + k.Id, Name = $"Volver al valor de Windows en {name}", Category = k.Category, Description = $"{k.Title}. {k.Detail}", Reason = "Alguien o algún programa cambió este valor.", Benefit = "Recupera el comportamiento normal de Windows. No se promete más rendimiento.", Risks = "Si lo cambiaste a propósito, perderás ese ajuste.",
            Compatibility = "Windows 10 y 11", RequiresAdmin = admin, Requirements = admin ? "Administrador" : "Ninguno", Restart = admin ? RestartNeed.Reboot : RestartNeed.SignOut, ApplyMethod = "Registro: " + k.Address, Evidence = k.Doc is null ? Evidence.Community : Evidence.Official, Documentation = k.Doc ?? "Microsoft no mantiene una página vigente sobre este valor." };
        if (!bad) { c.Offer(new(def, FindingState.AlreadyOptimal, value?.ToString() ?? "Predeterminado", "Sin cambios", "No está alterado de forma perjudicial.", [])); return; }
        c.Offer(new(def, k.State, value!.ToString()!, shown, $"{k.Title}. No viene marcado por si fue decisión tuya.", [new("registry", k.Address, c.Handlers.Get("registry", k.Address).Read(k.Address), k.Default)], false));
    }
}

using Microsoft.Win32;
using Upo.Core;
using Upo.Windows;

namespace Upo.Diagnostics.Modules;

public sealed class CpuModule : IScanModule
{
    public string Id => "cpu"; public string Name => "Procesador"; public Category Category => Category.Cpu;
    public void Scan(ModuleResult r, AuditData data, CancellationToken ct)
    {
        r.Try("Características del procesador", () =>
        {
            const string s = "CIM Win32_Processor";
            var all = Wmi.Query("SELECT * FROM Win32_Processor", ct: ct);
            var c = all[0];
            r.Add("cpu.name", "Modelo", c.Str("Name"), s);
            r.Add("cpu.arch", "Arquitectura del sistema", System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString(), ".NET Runtime");
            r.Add("cpu.cores", "Núcleos físicos", all.Sum(x => x.Num("NumberOfCores") ?? 0), s);
            r.Add("cpu.threads", "Hilos", all.Sum(x => x.Num("NumberOfLogicalProcessors") ?? 0), s);
            r.Add("cpu.mhz", "Frecuencia base declarada", c.Num("MaxClockSpeed"), s, "MHz");
            r.Add("cpu.l2", "Caché L2", c.Num("L2CacheSize"), s, "KB");
            r.Add("cpu.l3", "Caché L3", c.Num("L3CacheSize"), s, "KB");
            r.Add("cpu.virt", "Virtualización habilitada en firmware", c.GetValueOrDefault("VirtualizationFirmwareEnabled"), s);
        });
        r.Try("Uso del procesador", () =>
        {
            var sampler = new Native.CpuSampler();
            var samples = new List<double>();
            for (var i = 0; i < 5; i++) { ct.WaitHandle.WaitOne(1000); ct.ThrowIfCancellationRequested(); samples.Add(sampler.Next()); }
            r.Add("cpu.usage", "Uso medio durante 5 s", samples.Average(), "GetSystemTimes", "%");
            if (samples.Min() > 50) r.Report("cpu.busy", FindingState.Problem, "El procesador está ocupado con el equipo en reposo relativo",
                $"El uso no bajó del {samples.Min():0} % durante la muestra. Revisa los procesos con más consumo.");
        });
        r.Try("Rendimiento efectivo del procesador", () =>
        {
            var p = Wmi.Query("SELECT PercentProcessorPerformance FROM Win32_PerfFormattedData_Counters_ProcessorInformation WHERE Name='_Total'", ct: ct);
            r.Add("cpu.performance", "Rendimiento respecto a la frecuencia base", p.FirstOrDefault()?.Num("PercentProcessorPerformance"), "Contador ProcessorInformation", "%");
        });
    }
}

public sealed class MemoryModule : IScanModule
{
    public string Id => "memory"; public string Name => "Memoria RAM y virtual"; public Category Category => Category.Memoria;
    public void Scan(ModuleResult r, AuditData data, CancellationToken ct)
    {
        r.Try("Estado de la memoria", () =>
        {
            var m = Native.Memory(); var p = Native.Performance(); var page = (double)p.PageSize;
            double Gb(double b) => Math.Round(b / 1073741824.0, 1);
            r.Add("mem.total", "RAM utilizable", Gb(m.TotalPhys), "GlobalMemoryStatusEx", "GB");
            r.Add("mem.available", "RAM disponible", Gb(m.AvailPhys), "GlobalMemoryStatusEx", "GB");
            r.Add("mem.load", "Memoria en uso", (int)m.Load, "GlobalMemoryStatusEx", "%");
            r.Add("mem.commit", "Memoria comprometida", Gb(p.CommitTotal * page), "GetPerformanceInfo", "GB");
            r.Add("mem.commitlimit", "Límite de compromiso", Gb(p.CommitLimit * page), "GetPerformanceInfo", "GB");
            r.Add("mem.cache", "Caché del sistema", Gb(p.SystemCache * page), "GetPerformanceInfo", "GB");
            r.Add("mem.nonpaged", "Memoria no paginada del núcleo", Gb(p.KernelNonpaged * page), "GetPerformanceInfo", "GB");
            var commit = 100.0 * p.CommitTotal / p.CommitLimit;
            if (commit > 85) r.Report("mem.commit-pressure", FindingState.Problem, "Presión alta de memoria comprometida",
                $"Se usa el {commit:0} % del límite. Al alcanzarlo, las aplicaciones pueden cerrarse.", "Cierra aplicaciones pesadas y comprueba que Windows administra el archivo de paginación.",
                "https://learn.microsoft.com/troubleshoot/windows-client/performance/introduction-to-the-page-file");
            r.Report("mem.no-cleaner", FindingState.DoNotModify, "No vaciar la caché de memoria", "La memoria en espera se libera sola cuando hace falta. Vaciarla obliga a releer el disco.");
        });
        r.Try("Módulos de memoria", () =>
        {
            const string s = "CIM Win32_PhysicalMemory (SMBIOS)";
            var mods = Wmi.Query("SELECT Capacity,Speed,ConfiguredClockSpeed,DeviceLocator,PartNumber FROM Win32_PhysicalMemory", ct: ct);
            if (mods.Count == 0) { r.Gap("Módulos de memoria", "El firmware no informa los módulos."); return; }
            r.Add("mem.installed", "RAM instalada", Files.Gb(mods.Sum(x => x.Num("Capacity") ?? 0)), s, "GB");
            r.Add("mem.modules", "Módulos instalados", mods.Count, s);
            data.Set<MemoryStick>(mods.Select(m => new MemoryStick(m.Str("DeviceLocator"), m.Num("Capacity") ?? 0, m.Num("ConfiguredClockSpeed") ?? 0, m.Num("Speed") ?? 0)).ToList());
            foreach (var (m, i) in mods.Select((m, i) => (m, i)))
                r.Add($"mem.module{i}", $"Módulo {m.Str("DeviceLocator")}", $"{Files.Gb(m.Num("Capacity") ?? 0)} GB, configurado a {m.Num("ConfiguredClockSpeed")} MT/s, declarado {m.Num("Speed")} MT/s", s);
            if (mods.FirstOrDefault(m => m.Num("ConfiguredClockSpeed") is > 0 and var c && m.Num("Speed") is { } max && c < max * 0.95) is { } slow)
                r.Report("mem.speed", FindingState.Improvable, "La RAM funciona por debajo de la velocidad declarada", $"Está a {slow.Num("ConfiguredClockSpeed")} MT/s y el módulo declara {slow.Num("Speed")} MT/s.",
                    "Revisa el perfil XMP/EXPO en la UEFI. Solo es seguro si placa y CPU admiten esa velocidad.");
            if (mods.Count == 1) r.Report("mem.single", FindingState.Improvable, "Hay un único módulo de RAM",
                "Probablemente funciona en un solo canal, lo que limita sobre todo a los gráficos integrados.", "Si la placa tiene una ranura libre, un segundo módulo compatible puede activar el doble canal.");
        });
        r.Try("Archivo de paginación", () =>
        {
            var auto = Wmi.Query("SELECT AutomaticManagedPagefile FROM Win32_ComputerSystem", ct: ct).FirstOrDefault()?.GetValueOrDefault("AutomaticManagedPagefile") as bool?;
            var files = Wmi.Query("SELECT Name,AllocatedBaseSize,CurrentUsage FROM Win32_PageFileUsage", ct: ct);
            data.Set<PageFile>(files.Select(f => new PageFile(f.Str("Name"), f.Num("AllocatedBaseSize") ?? 0)).ToList());
            r.Add("mem.pagefile.auto", "Paginación administrada por Windows", auto, "CIM Win32_ComputerSystem");
            r.Add("mem.pagefile.size", "Tamaño de paginación", files.Sum(f => f.Num("AllocatedBaseSize") ?? 0), "CIM Win32_PageFileUsage", "MB");
            if (files.Count == 0) r.Report("mem.pagefile.none", FindingState.Problem, "No hay archivo de paginación activo", "Reduce el límite de memoria e impide volcados de errores.",
                "Actívalo en Opciones de rendimiento > Memoria virtual.", "https://learn.microsoft.com/troubleshoot/windows-client/performance/introduction-to-the-page-file");
            else if (auto == true) r.Report("mem.pagefile.ok", FindingState.AlreadyOptimal, "Archivo de paginación administrado por Windows", "Es la configuración recomendada para la mayoría de equipos.");
        });
    }
}

public sealed class GpuModule : IScanModule
{
    public string Id => "gpu"; public string Name => "Gráficos"; public Category Category => Category.Gpu;
    public void Scan(ModuleResult r, AuditData data, CancellationToken ct)
    {
        List<Dictionary<string, object?>> drivers = [];
        r.Try("Controlador gráfico", () => drivers = Wmi.Query("SELECT Name,DriverVersion,DriverDate FROM Win32_VideoController", ct: ct));
        r.Try("Adaptadores gráficos", () =>
        {
            var gpus = Dxgi.Enumerate().Where(a => !a.Software).DistinctBy(a => (a.Name, a.DeviceId, a.Dedicated)).Select(a =>
            {
                var d = drivers.FirstOrDefault(x => x.Str("Name") == a.Name);
                // Direct3D dice si comparte la RAM. Si no responde, se estima por fabricante y memoria propia.
                var integrated = a.Unified ?? (a.Dedicated < 2L << 30 && (a.VendorId is 0x8086 or 0x1002 || a.Dedicated < 512L << 20));
                var date = d?.Str("DriverDate");
                return new GpuInfo(a.Name, a.Dedicated, a.Shared, a.VendorId, integrated, a.FeatureLevel, d?.Str("DriverVersion"), date?.Length >= 8 ? $"{date[6..8]}/{date[4..6]}/{date[..4]}" : null);
            }).ToList();
            data.Set<GpuInfo>(gpus);
            r.Add("gpu.count", "Adaptadores físicos", gpus.Count, "DXGI");
            foreach (var (g, i) in gpus.Select((g, i) => (g, i)))
            {
                var p = $"gpu{i}.";
                r.Add(p + "name", "GPU", g.Name, "DXGI");
                r.Add(p + "vram", "VRAM dedicada", Files.Gb(g.DedicatedBytes), "DXGI", "GB");
                r.Add(p + "shared", "Memoria compartida máxima", Files.Gb(g.SharedBytes), "DXGI", "GB");
                r.Add(p + "type", "Tipo", g.IsIntegratedHeuristic ? "Integrada" : "Dedicada", "Direct3D 11, o estimación por fabricante y VRAM");
                r.Add(p + "fl", "Nivel Direct3D 12", g.FeatureLevel, "D3D12CreateDevice (comprobación)");
                r.Add(p + "driver", "Controlador", g.Driver is null ? null : $"{g.Driver} ({g.DriverDate})", "CIM Win32_VideoController");
            }
            if (gpus.Count == 0) r.Report("gpu.none", FindingState.Problem, "Windows no expone ninguna GPU física", "Solo hay un adaptador básico. Puede faltar el controlador del fabricante.", "Instala el controlador oficial de la GPU.");
        });
        r.Try("NVIDIA", () =>
        {
            using var s = GpuSensor.Open(); if (s is null || s.Gpu.VendorId != Nvml.Vendor) return; const string src = "NVML (NVIDIA)";
            var x = s.Read(); r.Add("nvidia.clock.max", "Frecuencia máxima de la gráfica", x.MaxMhz, src, "MHz"); r.Add("nvidia.temp", "Temperatura de la gráfica", x.Temperature, src, "°C"); r.Add("nvidia.limited", "Qué frena a la gráfica ahora", x.Limited ?? "Nada", src);
            if (s.Link is not { } l) { r.Gap("Conexión PCIe de NVIDIA", "El controlador no la informa."); return; }
            r.Add("nvidia.pcie", "Conexión PCI Express", $"x{l.Width} de x{l.MaxWidth}, generación {l.Generation} de {l.MaxGeneration}", src);
            if (l.Width < l.MaxWidth) r.Report("nvidia.pcie.width", FindingState.Improvable, "La gráfica usa menos líneas PCI Express de las que admite", $"Trabaja a x{l.Width} y admite x{l.MaxWidth}.", "En un PC de escritorio, comprueba que está en la ranura principal y bien encajada. En portátiles y algunas placas es normal.");
        });
        r.Try("Uso de GPU", () =>
        {
            var e = Wmi.Query("SELECT Name,UtilizationPercentage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine", ct: ct);
            if (e.Count == 0) { r.Gap("Uso de GPU", "El controlador no publica contadores de GPU."); return; }
            r.Add("gpu.usage", "Uso del motor 3D (instantáneo)", Math.Min(100, e.Where(x => x.Str("Name").EndsWith("engtype_3D", StringComparison.OrdinalIgnoreCase)).Sum(x => x.Num("UtilizationPercentage") ?? 0)), "Contador GPU Engine", "%");
        });
        r.Add("gpu.vulkan", "Cargador Vulkan instalado", File.Exists(Path.Combine(Environment.SystemDirectory, "vulkan-1.dll")), "Archivo del sistema (no valida la versión compatible)");
    }
}

public sealed class DisplayModule : IScanModule
{
    public string Id => "display"; public string Name => "Monitores"; public Category Category => Category.Hardware;
    public void Scan(ModuleResult r, AuditData data, CancellationToken ct) => r.Try("Monitores", () =>
    {
        var all = Native.Displays(); data.Set<DisplayInfo>(all.Select(d => new DisplayInfo(d.Device, d.Width, d.Height, d.Hz, d.MaxHz)).ToList());
        foreach (var (d, i) in all.Select((d, i) => (d, i)))
        {
            r.Add($"display{i}", $"Pantalla {i + 1}", $"{d.Width}×{d.Height} a {d.Hz} Hz (máximo a esta resolución: {d.MaxHz} Hz)", "EnumDisplaySettings");
        }
        foreach (var (s, i) in Dxgi.Screens().Select((s, i) => (s, i))) { r.Add($"screen{i}.bits", $"Color de la pantalla {i + 1}", (int)s.Bits, "IDXGIOutput6", "bits por canal"); r.Add($"screen{i}.hdr", $"HDR activo en la pantalla {i + 1}", s.Hdr, "IDXGIOutput6"); }
        if (r.Facts.Count == 0) r.Gap("Monitores", "No hay pantallas activas en esta sesión.");
    });
}

public sealed class StorageModule : IScanModule
{
    public string Id => "storage"; public string Name => "Almacenamiento"; public Category Category => Category.Almacenamiento;
    public void Scan(ModuleResult r, AuditData data, CancellationToken ct)
    {
        const string ns = @"root\Microsoft\Windows\Storage";
        r.Try("Discos físicos", () =>
        {
            var letters = new Dictionary<string, List<string>>();
            r.Try("Relación entre discos y unidades", () =>
            {
                foreach (var p in Wmi.Query("SELECT DiskNumber,DriveLetter FROM MSFT_Partition", ns, ct: ct))
                    if (p.GetValueOrDefault("DriveLetter") is char c && c != '\0') (letters.TryGetValue(p.Str("DiskNumber"), out var l) ? l : letters[p.Str("DiskNumber")] = []).Add($"{c}:");
            });
            var disks = Wmi.Query("SELECT * FROM MSFT_PhysicalDisk", ns, ct: ct).Select(d => new DiskInfo(d.Str("FriendlyName"),
                d.Num("MediaType") switch { 3 => "HDD", 4 => "SSD", 5 => "SCM", _ => int.TryParse(d.Str("DeviceId"), out var n) ? Probes.HasSeekPenalty(n) switch { true => "HDD", false => "SSD", null => Probes.SupportsTrim(n) == false ? "HDD (probable)" : "No especificado" } : "No especificado" },
                d.Num("BusType") switch { 3 => "ATA", 7 => "USB", 8 => "RAID", 10 => "SAS", 11 => "SATA", 17 => "NVMe", var b => $"Bus {b}" },
                d.Num("Size") ?? 0, d.Num("HealthStatus") switch { 0 => "Correcto", 1 => "Advertencia", 2 => "Defectuoso", _ => "Desconocido" }, letters.GetValueOrDefault(d.Str("DeviceId")) ?? [])).ToList();
            data.Set<DiskInfo>(disks);
            foreach (var (d, i) in disks.Select((d, i) => (d, i)))
            {
                r.Add($"disk{i}", d.Name, $"{d.Media} {d.Bus}, {Files.Gb(d.SizeBytes)} GB, salud: {d.Health}, unidades: {(d.Letters.Count == 0 ? "ninguna" : string.Join(" ", d.Letters))}", "CIM MSFT_PhysicalDisk e IOCTL de almacenamiento");
                if (d.Health is "Advertencia" or "Defectuoso") r.Report($"disk{i}.health", FindingState.Problem, $"Windows informa un problema de salud en {d.Name}", $"Estado: {d.Health}.", "Haz una copia de seguridad cuanto antes.");
            }
            var sys = Path.GetPathRoot(Environment.SystemDirectory)![..2];
            if (disks.FirstOrDefault(d => d.Letters.Contains(sys)) is { } sd)
            {
                r.Add("disk.system.media", "Tipo de disco del sistema", sd.Media, "CIM MSFT_PhysicalDisk");
                if (sd.Media.StartsWith("HDD")) r.Report("disk.system.hdd", FindingState.Improvable, "Windows está en un disco mecánico", "Es un limitante claro de inicio y carga que ningún ajuste de software compensa.", "Migrar Windows a un SSD es la mejora más efectiva para este punto.");
            }
        });
        r.Try("Espacio libre", () =>
        {
            var volumes = new List<VolumeInfo>(); data.Set<VolumeInfo>(volumes);
            foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
            {
                var pct = 100.0 * d.AvailableFreeSpace / d.TotalSize; var l = d.Name[..2];
                volumes.Add(new(l, d.TotalSize, d.AvailableFreeSpace));
                r.Add($"vol.{l}", $"Unidad {l[0]}", $"{Files.Gb(d.AvailableFreeSpace)} GB libres de {Files.Gb(d.TotalSize)} GB ({pct:0} %), {d.DriveFormat}", "GetDiskFreeSpaceEx");
                if (pct < 10) r.Report($"vol.{l}.low", FindingState.Problem, $"Queda poco espacio en {l}", $"Solo hay {Files.Gb(d.AvailableFreeSpace)} GB libres ({pct:0} %).", "Revisa Configuración > Almacenamiento. La aplicación no borra archivos.");
            }
        });
        r.Try("TRIM", () =>
        {
            var v = Reg.Int(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\FileSystem", "DisableDeleteNotification") ?? 0;
            r.Add("disk.trim", "TRIM activo (NTFS)", v == 0, "Registro FileSystem");
            if (v != 0) r.Report("disk.trim.off", FindingState.Problem, "TRIM está desactivado", "Los SSD pueden perder rendimiento de escritura.", "Un administrador puede activarlo con: fsutil behavior set DisableDeleteNotify 0", "https://learn.microsoft.com/windows-server/administration/windows-commands/fsutil-behavior");
            else r.Report("disk.trim.ok", FindingState.AlreadyOptimal, "TRIM está activo", "Es la configuración correcta para los SSD.");
        });
        r.Try("Archivos temporales", () =>
        {
            long total = 0; var n = 0; var opt = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var f in new DirectoryInfo(Path.GetTempPath()).EnumerateFiles("*", opt))
            {
                ct.ThrowIfCancellationRequested();
                try { total += f.Length; } catch (IOException) { continue; }
                if (++n >= 200_000) { r.Gap("Archivos temporales", "Recuento limitado a 200.000 archivos."); break; }
            }
            r.Add("disk.temp", "Temporales del usuario", Files.Gb(total), "Recorrido de la carpeta TEMP", "GB");
            if (total > 2L << 30) r.Report("disk.temp.big", FindingState.Improvable, "Hay muchos archivos temporales", $"Ocupan {Files.Gb(total)} GB. Afecta al espacio, no a los FPS.", "Límpialos desde Configuración > Almacenamiento > Archivos temporales. No se automatiza porque borrar es irreversible.");
        });
        r.Try("Actividad de disco", () =>
        {
            var p = Wmi.Query("SELECT AvgDisksecPerRead,AvgDisksecPerWrite,CurrentDiskQueueLength,PercentIdleTime FROM Win32_PerfFormattedData_PerfDisk_PhysicalDisk WHERE Name='_Total'", ct: ct).First();
            r.Add("disk.idle", "Tiempo inactivo (instantáneo)", p.Num("PercentIdleTime"), "Contador PhysicalDisk", "%");
            r.Add("disk.queue", "Cola actual", p.Num("CurrentDiskQueueLength"), "Contador PhysicalDisk");
        });
    }
}

public sealed class BoardModule : IScanModule
{
    public string Id => "board"; public string Name => "Placa base y firmware"; public Category Category => Category.Hardware;
    public void Scan(ModuleResult r, AuditData data, CancellationToken ct)
    {
        r.Try("Placa base", () => { var b = Wmi.Query("SELECT Manufacturer,Product FROM Win32_BaseBoard", ct: ct).First(); r.Add("board.name", "Placa base", $"{b.Str("Manufacturer")} {b.Str("Product")}", "CIM Win32_BaseBoard"); });
        r.Try("BIOS/UEFI", () => { var b = Wmi.Query("SELECT Manufacturer,SMBIOSBIOSVersion,ReleaseDate FROM Win32_BIOS", ct: ct).First(); var d = b.Str("ReleaseDate"); r.Add("board.bios", "Versión de firmware", $"{b.Str("Manufacturer")} {b.Str("SMBIOSBIOSVersion")}{(d.Length >= 8 ? $" ({d[6..8]}/{d[4..6]}/{d[..4]})" : "")}", "CIM Win32_BIOS"); });
        r.Try("Modo de firmware", () => r.Add("board.firmware", "Modo de arranque", Native.Firmware(), "GetFirmwareType"));
        r.Try("Batería", () => r.Add("board.battery", "Tiene batería", (Native.Power().BatteryFlag & 128) == 0, "GetSystemPowerStatus"));
    }
}

public sealed class ThermalModule : IScanModule
{
    public string Id => "thermal"; public string Name => "Temperaturas"; public Category Category => Category.Hardware;
    public void Scan(ModuleResult r, AuditData data, CancellationToken ct)
    {
        r.Try("Zonas térmicas ACPI", () =>
        {
            var z = Wmi.Query("SELECT Name,Temperature FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation", ct: ct).Where(x => x.Num("Temperature") > 273).ToList();
            if (z.Count == 0) r.Gap("Zonas térmicas ACPI", "El firmware no publica temperaturas a Windows.");
            foreach (var t in z) r.Add("thermal." + t.Str("Name"), $"Zona {t.Str("Name")}", (long)(t.Num("Temperature")! - 273), "Contador ThermalZone (zona del firmware, no necesariamente la CPU)", "°C");
        });
        r.Gap("Temperatura exacta de CPU y GPU", "Windows no ofrece una API general; exige un controlador de núcleo o el SDK del fabricante, no incluidos.");
    }
}

public sealed class DriversModule : IScanModule
{
    public string Id => "drivers"; public string Name => "Controladores y dispositivos"; public Category Category => Category.Hardware;
    public TimeSpan Timeout => TimeSpan.FromSeconds(120);
    public void Scan(ModuleResult r, AuditData data, CancellationToken ct)
    {
        r.Try("Dispositivos con error", () =>
        {
            var bad = Wmi.Query("SELECT Name,ConfigManagerErrorCode FROM Win32_PnPEntity WHERE ConfigManagerErrorCode<>0", timeoutSeconds: 50, ct: ct);
            r.Add("drivers.problem", "Dispositivos con problema", bad.Count, "CIM Win32_PnPEntity");
            foreach (var (b, i) in bad.Select((b, i) => (b, i)))
            {
                var code = b.Num("ConfigManagerErrorCode");
                r.Report($"drivers.problem{i}", code == 22 ? FindingState.DoNotModify : FindingState.Problem, $"{(b.Str("Name") is { Length: > 0 } n ? n : "Dispositivo desconocido")}: código {code}",
                    code == 22 ? "Está desactivado, probablemente a propósito." : "Windows informa un error en este dispositivo.", code == 22 ? null : "Consulta el Administrador de dispositivos e instala el controlador del fabricante.",
                    "https://support.microsoft.com/windows/error-codes-in-device-manager-in-windows-524e9e89-4dee-8883-0afa-6bca0456324e");
            }
        });
        r.Try("Inventario de controladores", () =>
        {
            var d = Wmi.Query("SELECT DeviceName,DriverProviderName,IsSigned FROM Win32_PnPSignedDriver", timeoutSeconds: 60, ct: ct).Where(x => x.Str("DeviceName") != "").ToList();
            r.Add("drivers.total", "Controladores instalados", d.Count, "CIM Win32_PnPSignedDriver");
            r.Add("drivers.thirdparty", "De terceros", d.Count(x => x.Str("DriverProviderName") is { Length: > 0 } p && !p.Contains("Microsoft")), "CIM Win32_PnPSignedDriver");
            r.Add("drivers.unsigned", "Sin firma", d.Count(x => x.GetValueOrDefault("IsSigned") is false), "CIM Win32_PnPSignedDriver");
        });
    }
}

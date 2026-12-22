using Upo.Core;

namespace Upo.Optimization.Providers;

/// <summary>Lo que Windows permite ajustar en procesador y gráfica sin overclock. Solo afecta con corriente.</summary>
public sealed class CpuGpuProvider : IOptimizationProvider
{
    public string Name => "Procesador y gráfica";
    public const string Prefix = "hw.";
    private const string Power = "https://learn.microsoft.com/windows/win32/power/power-policy-settings";
    private const string Docs = "https://learn.microsoft.com/windows-hardware/customize/power-settings/", Hags = @"HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers|HwSchMode";
    private static readonly Guid Saver = new("a1841308-3541-4fab-bc81-f71556f20b4a"), Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e"), Best = new("ded574b5-45a0-4f42-8737-46345c09c238");

    private static OptimizationDefinition D(string id, string name, Category c, string reason, string benefit, string risks, string how, string doc, BenefitLevel level = BenefitLevel.Minor, RiskLevel risk = RiskLevel.Low, bool admin = false, RestartNeed restart = RestartNeed.None, Evidence evidence = Evidence.Official) => new()
    {
        Id = Prefix + id, Name = name, Category = c, Description = "Ajuste de Windows. No es overclock: no cambia voltajes ni supera los límites del fabricante.", Reason = reason, Benefit = benefit + (c == Category.Cpu ? " Compruébalo con la prueba de CPU y GPU." : ""), BenefitLevel = level, Risks = risks, Risk = risk,
        Compatibility = "Windows 10 y 11", RequiresAdmin = admin, Requirements = admin ? "Administrador" : "Ninguno", Restart = restart, ApplyMethod = how, Documentation = doc, Evidence = evidence, Hardware = id is "pcie-link" or "cpu-unpark" or "cpu-preference" ? "Placa dedicada" : "Todos"
    };

    public IEnumerable<Core.Optimization> Evaluate(AuditReport a, SettingHandlers handlers)
    {
        var gpu = HardwareCeiling.Main(a); var shared = gpu?.IsIntegratedHeuristic == true; var cores = a.Number("cpu.cores"); var laptop = a.Flag("board.battery") == true;
        const string heat = "Más consumo, calor y ruido con corriente.";
        if (a.Fact("power.scheme.guid")?.Value is string s && Guid.TryParse(s, out var scheme))
        {
            Core.Optimization? Tune(PowerTuning t, OptimizationDefinition d, int want, Func<int, bool> good, Func<int, string> show, string? keep, string why, bool chosen = false)
            {
                if (a.Number(PowerTunings.Fact(t)) is not { } n) return null; var now = (int)n; var address = $"{scheme}|{t.Alias}";
                return good(now) ? new(d, FindingState.AlreadyOptimal, show(now), show(now), "Ya está bien ajustado.", []) : (keep ?? (scheme == Saver ? "El plan activo es el de ahorro. Cámbialo primero a Equilibrado y vuelve a analizar." : null)) is { } no ? new(d, FindingState.DoNotModify, show(now), "Sin cambios", no, [])
                    : new(d, FindingState.Opportunity, show(now), show(want), why, [new("power-ac", address, SettingValue.DWord(now), SettingValue.DWord(want))], chosen);
            }
            var together = shared ? "Procesador y gráfica integrada comparten la energía: forzar uno se la quita al otro." : null; string Pct(int n) => n + " %";
            Core.Optimization?[] all =
            [
                Tune(PowerTunings.Boost, D("cpu-boost", "Permitir el turbo del procesador", Category.Cpu, "El turbo está apagado en el plan de energía.", "El procesador puede superar su frecuencia base.", heat, "PowerWriteACValueIndex, PERFBOOSTMODE.", Docs + "options-for-perf-state-engine-perfboostmode", BenefitLevel.Significant, RiskLevel.Medium), 2, n => n != 0, n => n == 0 ? "Apagado" : n == 2 ? "Agresivo" : $"Encendido (modo {n})", null, "Es lo que más frecuencia recupera. No viene marcado por si lo apagaste para bajar la temperatura."),
                Tune(PowerTunings.Cooling, D("cooling", "Subir el ventilador antes de frenar el procesador", Category.Cpu, "Con refrigeración pasiva, Windows baja la velocidad antes de usar más ventilador.", "Mantiene la frecuencia durante más tiempo.", "Más ruido cuando se calienta.", "PowerWriteACValueIndex, SYSCOOLPOL.", "https://learn.microsoft.com/windows/win32/power/power-policy-settings", BenefitLevel.Moderate), 1, n => n == 1, n => n == 1 ? "Activa" : "Pasiva", null, "La refrigeración está en modo pasivo.", true),
                Tune(PowerTunings.Unparked, D("cpu-unpark", "No dormir núcleos con corriente", Category.Cpu, "Despertar un núcleo dormido tarda un instante.", "Puede reducir microtirones. No sube la velocidad máxima.", heat, "PowerWriteACValueIndex, CPMINCORES.", Docs + "options-for-core-parking-cpmincores", risk: RiskLevel.Medium), 100, n => n >= 100, Pct,
                    together ?? (cores is null ? "Faltan los núcleos del procesador para decidir." : cores > 8 ? "Con más de 8 núcleos, algunos procesadores duermen un grupo a propósito para que el juego vaya mejor." : null), "Mantiene todos los núcleos disponibles."),
                Tune(PowerTunings.PciLink, D("pcie-link", "Quitar el ahorro del enlace de la gráfica", Category.Gpu, "PCI Express duerme el enlace cuando está quieto y tarda en despertarlo.", "Puede reducir latencia y microtirones. No suele subir los FPS medios.", "Algo más de consumo en reposo.", "PowerWriteACValueIndex, ASPM.", Docs + "pci-express-settings-link-state-power-management"), 0, n => n == 0, n => n switch { 0 => "Apagado", 1 => "Ahorro moderado", _ => "Ahorro máximo" },
                    gpu is null ? "Falta información de la gráfica." : shared ? "La gráfica integrada no usa ese enlace." : null, "Con placa dedicada conviene tenerlo despierto."),
                Tune(PowerTunings.Usb, D("usb-suspend", "No dormir los dispositivos USB", Category.Hardware, "Windows apaga los USB que cree inactivos.", "Evita que ratón, mando o tarjeta de sonido tarden en responder.", "Algo más de consumo con corriente.", "PowerWriteACValueIndex, ahorro selectivo USB.", Power), 0, n => n == 0, n => n == 0 ? "Apagado" : "Encendido", null, "Útil si algún USB se corta o tarda en responder."),
                Tune(PowerTunings.Disk, D("disk-idle", "No apagar los discos mecánicos", Category.Almacenamiento, "Un disco parado tarda segundos en volver a girar.", "Evita pausas al abrir archivos de un disco mecánico. Con SSD no se nota.", "El disco mecánico gasta y suena algo más.", "PowerWriteACValueIndex, apagado de disco.", Power), 0, n => n == 0, n => n == 0 ? "Nunca" : $"A los {n / 60} min", null, "Solo ayuda si tienes discos mecánicos."),
                Tune(PowerTunings.Wifi, D("wifi-power", "Wi-Fi a máximo rendimiento", Category.Red, "El adaptador baja su actividad para ahorrar.", "Puede dar menos retraso y cortes jugando por Wi-Fi.", "Algo más de consumo con corriente.", "PowerWriteACValueIndex, modo de ahorro inalámbrico.", Power), 0, n => n == 0, n => n switch { 0 => "Máximo rendimiento", 1 => "Ahorro bajo", 2 => "Ahorro medio", _ => "Ahorro máximo" }, null, "No influye si usas cable."),
                scheme == Balanced ? Mode(a, handlers, laptop, heat) : Tune(PowerTunings.Preference, D("cpu-preference", "Preferir rendimiento a ahorro en el procesador", Category.Cpu, "Este valor dice al procesador cuánto priorizar el ahorro.", "Sube antes de frecuencia cuando hace falta.", heat, "PowerWriteACValueIndex, PERFEPP.", Docs + "options-for-perf-state-engine-perfenergypreference"), 0, n => n <= 10, n => $"{n} de 100 hacia el ahorro", together, "Reduce la espera hasta la frecuencia alta.")
            ];
            foreach (var o in all.OfType<Core.Optimization>()) yield return o;
        }
        foreach (var d in a.Data.Get<DisplayInfo>() ?? [])
        {
            if (d.Hz <= 1) continue; var def = D("refresh." + d.Device.TrimStart('\\', '.').ToLowerInvariant(), $"Usar los {d.MaxHz} Hz de la pantalla {d.Device.Replace(@"\\.\DISPLAY", "")}", Category.Gpu, "La pantalla admite más imágenes por segundo de las que muestra.", "Movimiento más fluido y menor latencia. No sube los FPS del juego: permite verlos.",
                "Si la pantalla se ve negra, espera 15 segundos: la aplicación vuelve atrás. " + (laptop ? "Gasta más batería." : "Gasta algo más de energía."), "ChangeDisplaySettingsEx, después de probar el modo.", "https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-changedisplaysettingsexw", BenefitLevel.Significant, RiskLevel.Medium);
            yield return d.MaxHz - d.Hz > 1 ? new(def, FindingState.Opportunity, $"{d.Hz} Hz", $"{d.MaxHz} Hz", $"A {d.Width} × {d.Height} puede ir a {d.MaxHz} Hz.", [new("display-hz", d.Device, SettingValue.DWord(d.Hz), SettingValue.DWord(d.MaxHz))], false)
                : new(def, FindingState.AlreadyOptimal, $"{d.Hz} Hz", $"{d.Hz} Hz", "Ya usa la mayor frecuencia a esta resolución.", []);
        }
        if (Enumerable.Range(0, 16).Any(i => a.Flag($"screen{i}.hdr") == true) && Environment.OSVersion.Version.Build >= 22000)
        {
            const string token = "DirectXUserGlobalSettings|AutoHDREnable"; var v = handlers.Get("directx", token).Read(token);
            var def = D("auto-hdr", "Activar HDR automático en los juegos", Category.Gpu, "Hay una pantalla con HDR activo.", "Mejor imagen: más rango de brillo y color en juegos DirectX 11 y 12 sin HDR propio. No sube los FPS.", "Gasta algo de gráfica y puede cambiar el aspecto del juego.", "El mismo ajuste de Configuración > Pantalla > HDR.", "https://devblogs.microsoft.com/directx/auto-hdr-preview-for-pc-available-today/", evidence: Evidence.Community);
            yield return v.Data == "1" ? new(def, FindingState.AlreadyOptimal, "Activado", "Activado", "Ya está activado.", []) : new(def, FindingState.Opportunity, v.Kind == ValueKind.Missing ? "Sin configurar" : "Desactivado", "Activado", "Es una mejora de calidad, no de velocidad.", [new("directx", token, v, SettingValue.Text("1"))], false);
        }
        if (a.Flag("gaming.hags.supported") is { } can)
        {
            var on = a.Flag("gaming.hags.enabled") == true; var def = D("gpu-scheduling", "Activar la programación de GPU acelerada por hardware", Category.Gpu, "La gráfica organiza su propio trabajo en lugar del procesador.", "Puede bajar la latencia y es necesaria para la generación de fotogramas de DLSS. El efecto varía: en algunos juegos no cambia o empeora.",
                "Algún controlador da problemas. Si notas fallos, deshazlo.", "Registro: " + Hags, "https://devblogs.microsoft.com/directx/hardware-accelerated-gpu-scheduling/", risk: RiskLevel.Medium, admin: true, restart: RestartNeed.Reboot, evidence: Evidence.Community);
            if (!can) yield return new(def, FindingState.Incompatible, "No compatible", "Sin cambios", "La gráfica o su controlador no la admiten.", []);
            else if (on) yield return new(def, FindingState.AlreadyOptimal, "Activada", "Activada", "Ya está en uso.", []);
            else { var v = handlers.Get("registry", Hags).Read(Hags); yield return v.AsInt == 2 ? new(def, FindingState.DoNotModify, "Pendiente", "Sin cambios", "Ya está pedida: falta reiniciar o el controlador la rechaza.", []) : new(def, FindingState.Improvable, "Desactivada", "Activada", "Mide antes y después para decidir si te conviene.", [new("registry", Hags, v, SettingValue.DWord(2))], false); }
        }
    }

    private static OptimizationDefinition ModeCard(string heat) => D("power-mode", "Modo de energía: Máximo rendimiento", Category.Cpu, "El plan Equilibrado tiene un control propio para inclinarlo hacia el rendimiento.", "El procesador sube antes de frecuencia, sin forzarlo siempre al máximo.", heat, "El mismo control de Configuración > Sistema > Energía.", "https://learn.microsoft.com/windows-hardware/customize/desktop/customize-power-slider", BenefitLevel.Moderate, evidence: Evidence.Community);
    /// <summary>Con el plan Equilibrado manda el «Modo de energía» de Configuración, así que se ajusta ese.</summary>
    private static Core.Optimization? Mode(AuditReport a, SettingHandlers handlers, bool laptop, string heat)
    {
        if (a.Flag("power.ac") != true) return new(ModeCard(heat), FindingState.DoNotModify, "Con batería", "Sin cambios", "El equipo usa la batería. Conéctalo a la corriente y vuelve a analizar.", []);
        SettingValue v; try { v = handlers.Get("power-mode", "active").Read("active"); } catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or EntryPointNotFoundException) { return null; }
        var def = ModeCard(heat);
        var now = Guid.TryParse(v.Data, out var g) && g == Best ? "Máximo rendimiento" : g == Guid.Empty ? "Equilibrado" : "Mejor eficiencia";
        if (g == Best) return new(def, FindingState.AlreadyOptimal, now, now, "Ya está en Máximo rendimiento.", []);
        return new(def, FindingState.Opportunity, now, "Máximo rendimiento", "También sirve con gráficos integrados: reparte la energía según la carga.", [new("power-mode", "active", v, SettingValue.Guid(Best))], !laptop);
    }
}

using Upo.Core;

namespace Upo.Optimization.Providers;

file static class Docs
{
    public const string Spi = "https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-systemparametersinfow";
    public const string Settings = "https://learn.microsoft.com/windows/apps/develop/settings/settings-common";
}

/// <summary>Efectos visuales: solo se proponen si el hardware está limitado.</summary>
public sealed class VisualEffectsProvider : IOptimizationProvider
{
    public string Name => "Efectos visuales";
    private static readonly (string Key, string Name, string Loss)[] Effects =
    [
        ("ClientAreaAnimation", "Desactivar animaciones de controles y ventanas", "La interfaz cambia sin transición."),
        ("MinimizeAnimation", "Desactivar animación al minimizar y maximizar", "Las ventanas aparecen y desaparecen al instante."),
        ("MenuAnimation", "Desactivar animación de menús", "Los menús se abren sin transición."),
        ("ComboBoxAnimation", "Desactivar animación de listas desplegables", "Las listas se abren sin deslizarse."),
        ("ListBoxSmoothScrolling", "Desactivar desplazamiento suave en listas", "Las listas clásicas se desplazan a saltos."),
        ("SelectionFade", "Desactivar desvanecido de selección", "El elemento elegido no se desvanece."),
        ("ToolTipAnimation", "Desactivar animación de sugerencias", "Las sugerencias aparecen de golpe."),
        ("CursorShadow", "Quitar sombra del puntero", "El puntero se distingue algo menos."),
        ("DropShadow", "Quitar sombra de ventanas", "Las ventanas superpuestas se separan peor a la vista."),
        ("DragFullWindows", "Arrastrar ventanas solo con el contorno", "No se ve el contenido al mover una ventana."),
    ];

    public IEnumerable<Core.Optimization> Evaluate(AuditReport a, SettingHandlers handlers)
    {
        var p = HardwareProfile.From(a);
        foreach (var (key, name, loss) in Effects)
            if (a.Flag("visual." + key) is { } on)
                yield return Build("windows.visual." + key, name, loss, "visual", key, on, SettingValue.Bool(false), handlers, p, Docs.Spi, "SystemParametersInfo con persistencia en el perfil de usuario.");
        if (a.Flag("visual.transparency") is { } t)
            yield return Build("windows.visual.Transparency", "Desactivar transparencias de Windows", "Barra de tareas y menús se ven opacos.", "registry",
                @"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize|EnableTransparency", t, SettingValue.DWord(0), handlers, p, Docs.Settings, "Valor EnableTransparency del usuario.");
    }

    private static Core.Optimization Build(string id, string name, string loss, string handler, string address, bool on, SettingValue desired, SettingHandlers handlers, HardwareProfile p, string doc, string apply)
    {
        var def = new OptimizationDefinition
        {
            Id = id, Name = name, Category = Category.Windows, Description = "Reduce un efecto decorativo de Windows.",
            Reason = "En equipos limitados, cada efecto compite por CPU, GPU y memoria con las aplicaciones.",
            Benefit = "Escritorio algo más ágil. No aumenta los FPS de un juego a pantalla completa de forma demostrable.",
            Risks = loss, Compatibility = "Windows 10 y 11", ApplyMethod = apply, Documentation = doc, Hardware = "Perfiles Ultra bajo y Bajo"
        };
        if (!on) return new(def, FindingState.AlreadyOptimal, "Desactivado", "Desactivado", "Ya está desactivado.", []);
        SettingChange change = new(handler, address, handlers.Get(handler, address).Read(address), desired);
        if (p.Tier == Tier.Unknown) return new(def, FindingState.DoNotModify, "Activado", "Sin cambios", "Falta información de hardware para justificar el cambio.", []);
        if (!p.IsConstrained) return new(def, FindingState.Improvable, "Activado", "Desactivado", $"Opcional. Con el perfil {p.Name} apenas se nota y pierdes calidad visual.", [change], false);
        return new(def, FindingState.Opportunity, "Activado", "Desactivado", $"Perfil {p.Name}: conviene liberar estos recursos.", [change]);
    }
}

public sealed class PowerProvider : IOptimizationProvider
{
    public string Name => "Energía";
    private static readonly Guid Saver = new("a1841308-3541-4fab-bc81-f71556f20b4a"), Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    public IEnumerable<Core.Optimization> Evaluate(AuditReport a, SettingHandlers handlers)
    {
        if (a.Fact("power.scheme.guid")?.Value is not string s || !Guid.TryParse(s, out var active)) yield break;
        var def = new OptimizationDefinition
        {
            Id = "windows.power.balanced", Name = "Cambiar de Economizador a Equilibrado", Category = Category.Windows,
            Description = "Selecciona el plan de energía Equilibrado de Windows.", Reason = "El plan Economizador limita la CPU para reducir consumo.",
            Benefit = "La CPU puede subir de frecuencia cuando un juego lo necesita.", BenefitLevel = BenefitLevel.Significant,
            Risks = "Más consumo, calor y ruido; menos autonomía en portátiles.", Compatibility = "Equipos con el plan Economizador activo y el plan Equilibrado instalado",
            ApplyMethod = "PowerSetActiveScheme.", Documentation = "https://learn.microsoft.com/windows/win32/power/power-policy-settings"
        };
        var name = a.Text("power.scheme");
        if (active == Balanced) yield return new(def, FindingState.AlreadyOptimal, name, name, "Equilibrado es el plan recomendado: sube la frecuencia bajo carga.", []);
        else if (active != Saver) yield return new(def, FindingState.DoNotModify, name, "Sin cambios", "El plan activo no es el Economizador. No hay motivo para sustituirlo.", []);
        else if (a.Flag("power.balanced.available") != true) yield return new(def, FindingState.Incompatible, name, "Sin cambios", "El plan Equilibrado no está disponible.", []);
        else yield return new(def, FindingState.Problem, name, "Equilibrado", "El plan actual puede limitar el rendimiento.", [new("power-scheme", "active", SettingValue.Guid(active), SettingValue.Guid(Balanced))]);
    }
}

public sealed class GamingProvider : IOptimizationProvider
{
    public string Name => "Configuración de juegos";
    private const string Mode = @"HKCU\Software\Microsoft\GameBar|AutoGameModeEnabled";
    private const string DirectX = "DirectXUserGlobalSettings|SwapEffectUpgradeEnable";

    public IEnumerable<Core.Optimization> Evaluate(AuditReport a, SettingHandlers handlers)
    {
        if (a.Fact("gaming.mode") is not null)
        {
            var v = handlers.Get("registry", Mode).Read(Mode);
            var def = new OptimizationDefinition
            {
                Id = "gaming.mode.enable", Name = "Activar el Modo de juego", Category = Category.Videojuegos, Description = "Reactiva el Modo de juego de Windows.",
                Reason = "Está desactivado de forma explícita.", Benefit = "Windows prioriza el juego y evita ciertas tareas de actualización mientras juegas. El efecto varía según el juego.",
                Risks = "Tareas en segundo plano, como grabar o transmitir, pueden recibir menos recursos.", Compatibility = "Windows 10 y 11", ApplyMethod = "Valor AutoGameModeEnabled del usuario.",
                Restart = RestartNeed.AppRestart, Documentation = "https://learn.microsoft.com/windows/apps/develop/settings/settings-windows-11"
            };
            yield return v.AsInt == 0
                ? new(def, FindingState.Opportunity, "Desactivado", "Activado", "Conviene recuperar el comportamiento predeterminado de Windows.", [new("registry", Mode, v, SettingValue.DWord(1))])
                : new(def, FindingState.AlreadyOptimal, a.Text("gaming.mode"), "Activado", "No hace falta cambiarlo.", []);
        }
        if (a.Fact("gaming.directx") is not null)
        {
            var v = handlers.Get("directx", DirectX).Read(DirectX);
            var def = new OptimizationDefinition
            {
                Id = "gaming.windowed.enable", Name = "Activar optimizaciones para juegos en ventana", Category = Category.Videojuegos, Description = "Permite el modelo de presentación moderno en juegos DirectX 10 y 11.",
                Reason = "Reduce la latencia de juegos en ventana o ventana sin bordes.", Benefit = "Menor latencia en juegos compatibles. No implica más FPS.", BenefitLevel = BenefitLevel.Moderate,
                Risks = "Algún juego antiguo puede mostrar fallos visuales.", Risk = RiskLevel.Medium, Compatibility = "Windows 11 (compilación 22000 o posterior), juegos DirectX 10/11 en ventana", ApplyMethod = "Añade SwapEffectUpgradeEnable=1 conservando los demás ajustes DirectX.",
                Restart = RestartNeed.AppRestart, Evidence = Evidence.Community, Documentation = "https://support.microsoft.com/windows/hardware/display-graphics/optimizations-for-windowed-games-in-windows-11"
            };
            if (Environment.OSVersion.Version.Build < 22000) yield return new(def, FindingState.Incompatible, "No disponible", "Sin cambios", "Requiere Windows 11.", []);
            else if (v.Data == "1") yield return new(def, FindingState.AlreadyOptimal, "Activado", "Activado", "Ya está activado.", []);
            else yield return new(def, FindingState.Improvable, v.Data == "0" ? "Desactivado" : "Sin definir", "Activado", "Función oficial; el valor de registro no está documentado por Microsoft.",
                [new("directx", DirectX, v, SettingValue.Text("1"))], false);
        }
    }
}

/// <summary>Una ficha por juego, solo en equipos con varias GPU.</summary>
public sealed class GamePreferenceProvider : IOptimizationProvider
{
    public string Name => "GPU por juego";
    public IEnumerable<Core.Optimization> Evaluate(AuditReport a, SettingHandlers handlers)
    {
        if (a.Data.Get<GpuInfo>() is not { } g || !g.Any(x => x.IsIntegratedHeuristic) || !g.Any(x => !x.IsIntegratedHeuristic)) yield break;
        foreach (var game in (a.Data.Get<GameInfo>() ?? []).Where(x => x.Executable is not null).DistinctBy(x => x.Executable, StringComparer.OrdinalIgnoreCase))
        {
            var addr = game.Executable + "|GpuPreference"; var v = handlers.Get("directx", addr).Read(addr);
            var def = new OptimizationDefinition
            {
                Id = "gaming.gpu." + game.Executable!.ToLowerInvariant(), Name = $"Usar la GPU dedicada en {game.Name}", Category = Category.Gpu, Description = "Asigna la preferencia de alto rendimiento a este juego.",
                Reason = "El equipo tiene gráficos integrados y dedicados; Windows podría elegir los integrados.", Benefit = "Evita que el juego se ejecute en la GPU lenta.", BenefitLevel = BenefitLevel.Significant,
                Risks = "Más consumo de batería.", Compatibility = "Equipos con GPU integrada y dedicada", ApplyMethod = "Preferencia de GPU por ejecutable del usuario.", Restart = RestartNeed.AppRestart, Evidence = Evidence.Community,
                Documentation = "https://learn.microsoft.com/windows/win32/api/dxgi1_6/ne-dxgi1_6-dxgi_gpu_preference", Hardware = "Gráficos híbridos"
            };
            yield return v.Data switch
            {
                "2" => new(def, FindingState.AlreadyOptimal, "Alto rendimiento", "Alto rendimiento", "Ya usa la GPU dedicada.", []),
                "1" => new(def, FindingState.DoNotModify, "Ahorro de energía", "Sin cambios", "Elegiste ahorro de energía para este juego; se respeta.", []),
                _ => new(def, FindingState.Opportunity, "Decide Windows", "Alto rendimiento", "Asegura el uso de la GPU dedicada.", [new("directx", addr, v, SettingValue.Text("2"))], false)
            };
        }
    }
}

public sealed class StartupProvider : IOptimizationProvider
{
    public string Name => "Aplicaciones de inicio";
    // Solo nombre exacto del ejecutable: la ruta o el texto parcial darían falsos positivos (p. ej. «zoom» en un magnificador).
    private static readonly HashSet<string> Optional = new(StringComparer.OrdinalIgnoreCase) { "steam", "EpicGamesLauncher", "Discord", "Spotify", "EADesktop", "EALauncher", "UbisoftConnect", "upc", "GalaxyClient", "Battle.net", "RiotClientServices", "Overwolf", "OverwolfLauncher", "uTorrent", "qbittorrent", "BitTorrent", "Skype" };
    public static (bool Protected, bool Optional) Classify(StartupEntry e) => (Vendors.IsProtected(e.Name, e.Publisher, Path.GetFileName(e.Executable)) || Vendors.IsUpdater(e.Name, Path.GetFileName(e.Executable)), Optional.Contains(Path.GetFileNameWithoutExtension(e.Executable ?? "")));

    public IEnumerable<Core.Optimization> Evaluate(AuditReport a, SettingHandlers handlers)
    {
        foreach (var e in a.Data.Get<StartupEntry>() ?? [])
        {
            var (prot, opt) = Classify(e);
            var def = new OptimizationDefinition
            {
                Id = "startup." + e.ApprovedAddress.ToLowerInvariant(), Name = $"No iniciar «{e.Name}» con Windows", Category = Category.Aplicaciones,
                Description = $"Desactiva el inicio automático sin desinstalar nada. Comando: {e.Command}", Reason = "Cada programa de inicio ocupa memoria y alarga el arranque.",
                Benefit = "Menos memoria ocupada y arranque más corto. La magnitud depende del programa y no se ha medido.", BenefitLevel = BenefitLevel.Moderate,
                Risks = opt ? "No recibirás sus avisos hasta que lo abras." : "Su función no está identificada: puede dejar de sincronizar, avisar o controlar un dispositivo.", Risk = opt ? RiskLevel.Low : RiskLevel.Medium,
                Compatibility = "Windows 10 y 11", RequiresAdmin = e.MachineWide, Requirements = e.MachineWide ? "Administrador: afecta a todos los usuarios" : "Ninguno", Restart = RestartNeed.SignOut,
                ApplyMethod = "El mismo indicador StartupApproved que usa el Administrador de tareas.", Evidence = Evidence.Community, Documentation = "https://learn.microsoft.com/windows/win32/setupapi/run-and-runonce-registry-keys"
            };
            var used = e.Executable is null ? 0 : (a.Data.Get<ProcessInfo>() ?? []).Where(p => string.Equals(p.Path, e.Executable, StringComparison.OrdinalIgnoreCase)).Sum(p => p.WorkingSet) / 1048576;
            var measured = used > 0 ? $" Ahora mismo usa {used:N0} MB." : "";
            var who = e.Publisher ?? "editor no identificado";
            if (!e.Enabled) yield return new(def, FindingState.AlreadyOptimal, "Desactivado", "Desactivado", "Ya no se inicia con Windows.", []);
            else if (prot) yield return new(def, FindingState.DoNotModify, "Activado", "Sin cambios", $"Parece seguridad, controlador, accesibilidad o un actualizador ({who}). Se protege.", []);
            else
            {
                byte[] off = [3, 0, 0, 0, .. BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc())];
                yield return new(def, FindingState.Opportunity, "Activado", "Desactivado", opt ? $"Programa opcional ({who}).{measured}" : $"Decide tú si lo necesitas ({who}). No viene marcado.{measured}",
                    [new("registry", e.ApprovedAddress, handlers.Get("registry", e.ApprovedAddress).Read(e.ApprovedAddress), SettingValue.Binary(off))], opt);
            }
        }
    }
}


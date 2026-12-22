namespace Upo.Core;

/// <summary>Directiva oficial que ahorra RAM, CPU o red. Añadir una línea añade la lectura, la ficha y el permiso para escribirla.</summary>
public sealed record LeanSetting(string Id, string Address, int Value, string Name, Category Category, string Reason, string Benefit, string Loss, string Doc)
{
    /// <summary>Ejecutable que debe estar instalado (App Paths). null = parte de Windows.</summary>
    public string? App { get; init; }
    public int MinBuild { get; init; }
    /// <summary>Quita una función que alguien puede estar usando: nunca viene marcada.</summary>
    public bool Costly { get; init; }
    /// <summary>Ganancia pequeña: se ofrece, pero nunca viene marcado. Ver OptionalSettings.</summary>
    public bool Optional { get; init; }
}

public static class LeanSettings
{
    private const string Edge = @"HKLM\SOFTWARE\Policies\Microsoft\Edge|", Chrome = @"HKLM\SOFTWARE\Policies\Google\Chrome|", Win = @"HKLM\SOFTWARE\Policies\Microsoft\Windows\";
    private const string EdgeDoc = "https://learn.microsoft.com/deployedge/microsoft-edge-browser-policies/", ChromeDoc = "https://chromeenterprise.google/policies/", Csp = "https://learn.microsoft.com/windows/client-management/mdm/policy-csp-";
    private static LeanSetting E(string value, int v, string name, string reason, string benefit, string loss, bool costly = false) => new("lean.edge." + value.ToLowerInvariant(), Edge + value, v, name, Category.Memoria, reason, benefit, loss, EdgeDoc + value.ToLowerInvariant()) { App = "msedge.exe", Costly = costly };
    private static LeanSetting C(string value, int v, string name, string reason, string benefit, string loss, bool costly = false) => new("lean.chrome." + value.ToLowerInvariant(), Chrome + value, v, name, Category.Memoria, reason, benefit, loss, ChromeDoc) { App = "chrome.exe", Costly = costly };
    public static readonly IReadOnlyList<LeanSetting> All =
    [
        E("StartupBoostEnabled", 0, "Edge: no quedarse precargado", "Edge deja procesos abiertos desde el inicio de sesión para abrirse antes.", "Libera la RAM de esos procesos.", "Edge tarda algo más en abrirse la primera vez."),
        E("BackgroundModeEnabled", 0, "Edge: cerrarse del todo", "Edge puede seguir funcionando con todas sus ventanas cerradas.", "Al cerrarlo, devuelve toda su RAM.", "Las extensiones no trabajan con Edge cerrado."),
        E("SleepingTabsTimeout", 300, "Edge: dormir las pestañas a los 5 minutos", "Las pestañas que no miras siguen usando RAM y CPU.", "Las pestañas olvidadas dejan de gastar antes.", "Alguna pestaña tarda un instante en reanudarse."),
        E("HubsSidebarEnabled", 0, "Edge: quitar la barra lateral", "La barra lateral carga aplicaciones propias dentro de Edge.", "Evita esos procesos.", "Pierdes la barra lateral.", true),
        E("NewTabPagePrerenderEnabled", 0, "Edge: no preparar pestañas por adelantado", "Edge mantiene en memoria una pestaña nueva que quizá no abras.", "Evita ese proceso.", "La pestaña nueva se abre algo más lenta."),
        E("NetworkPredictionOptions", 2, "Edge: no cargar páginas por adelantado", "Edge descarga y dibuja páginas que cree que vas a visitar.", "Menos RAM, CPU y red.", "Algunas páginas se abren algo más lentas.", true),
        E("GenAILocalFoundationalModelSettings", 1, "Edge: no descargar el modelo de IA local", "Edge puede descargar un modelo de IA para usarlo en el equipo.", "Evita su espacio en disco y la memoria que usa al trabajar.", "No funcionan las ayudas de escritura que dependen de él.", true),
        C("HighEfficiencyModeEnabled", 1, "Chrome: activar el ahorro de memoria", "Chrome conserva en RAM las pestañas que no usas.", "Descarga de la RAM las pestañas inactivas.", "Una pestaña descargada se recarga al volver a ella."),
        C("BackgroundModeEnabled", 0, "Chrome: cerrarse del todo", "Chrome puede seguir funcionando con todas sus ventanas cerradas.", "Al cerrarlo, devuelve toda su RAM.", "Sus aplicaciones no trabajan ni avisan con Chrome cerrado."),
        C("MemorySaverModeSavings", 2, "Chrome: ahorro de memoria al máximo", "Con el ahorro activo, este nivel descarga antes las pestañas.", "Libera RAM más pronto. Solo actúa si el ahorro de memoria está activo.", "Las pestañas se recargan más a menudo.", true),
        C("NetworkPredictionOptions", 2, "Chrome: no cargar páginas por adelantado", "Chrome descarga y dibuja páginas que cree que vas a visitar.", "Menos RAM, CPU y red.", "Algunas páginas se abren algo más lentas.", true),
        C("GenAILocalFoundationalModelSettings", 1, "Chrome: no descargar el modelo de IA local", "Chrome puede descargar un modelo de IA para usarlo en el equipo.", "Evita su espacio en disco y la memoria que usa al trabajar.", "No funcionan las ayudas que dependen de él.", true),
        new("lean.win.widgets", @"HKLM\SOFTWARE\Policies\Microsoft\Dsh|AllowNewsAndInterests", 0, "Windows: quitar los widgets", Category.Memoria, "El panel de widgets abre procesos web en segundo plano.", "Evita esos procesos.", "Pierdes el tiempo, las noticias y los demás widgets.", Csp + "newsandinterests") { MinBuild = 22000, Costly = true },
        new("lean.win.background-apps", Win + "AppPrivacy|LetAppsRunInBackground", 2, "Windows: impedir que las aplicaciones de la Tienda sigan en segundo plano", Category.Procesos, "Muchas trabajan aunque no las tengas abiertas.", "Menos RAM y CPU usadas sin que lo veas.", "Correo, mensajería y alarmas de la Tienda pueden no avisarte.", Csp + "privacy") { Costly = true },
        new("lean.win.gamedvr", Win + "GameDVR|AllowGameDVR", 0, "Windows: desactivar la grabación de juegos", Category.Gpu, "Grabar la partida ocupa CPU, gráfica y RAM.", "Evita ese gasto mientras juegas.", "No podrás grabar ni guardar clips con la Barra de juegos.", Csp + "applicationmanagement") { Costly = true },
        new("lean.win.delivery", Win + "DeliveryOptimization|DODownloadMode", 0, "Windows: no compartir actualizaciones con otros equipos", Category.Red, "Windows puede enviar a otros equipos las actualizaciones que ya descargó.", "Evita subidas y lecturas de disco en segundo plano.", "Con varios equipos en casa, cada uno descarga lo suyo.", Csp + "deliveryoptimization"),
    ];
}

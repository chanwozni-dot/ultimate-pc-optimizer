namespace Upo.Core;

/// <summary>
/// Ajustes opcionales: ganancia pequeña, a cambio de una función que quizá no uses. Nunca vienen marcados.
/// Cada uno se comprobó en la documentación de Microsoft o en las plantillas de directivas de Chromium: vigente, válido en Windows Pro y con ese valor.
/// </summary>
public static class OptionalSettings
{
    private const string Edge = @"HKLM\SOFTWARE\Policies\Microsoft\Edge|", Chrome = @"HKLM\SOFTWARE\Policies\Google\Chrome|", Win = @"HKLM\SOFTWARE\Policies\Microsoft\Windows\", User = @"HKCU\Software\Policies\Microsoft\Windows\", Shell = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Policies\Explorer|", Advanced = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced|";
    private const string Csp = "https://learn.microsoft.com/windows/client-management/mdm/policy-csp-", Common = "https://learn.microsoft.com/windows/apps/develop/settings/settings-common", W11 = "https://learn.microsoft.com/windows/apps/develop/settings/settings-windows-11";
    private const string Net = "Menos red y CPU en segundo plano.", Ram = "Menos RAM y CPU mientras navegas.", Desk = "El escritorio hace menos trabajo.";
    private static LeanSetting E(string value, int v, string name, string reason, string loss, string benefit = Ram, bool costly = false) => new("opt.edge." + value.ToLowerInvariant(), Edge + value, v, "Edge: " + name, Category.Aplicaciones, reason, benefit, loss, "https://learn.microsoft.com/deployedge/microsoft-edge-browser-policies/" + value.ToLowerInvariant()) { App = "msedge.exe", Optional = true, Costly = costly };
    private static LeanSetting C(string value, int v, string name, string reason, string loss, string benefit = Ram, bool costly = false) => new("opt.chrome." + value.ToLowerInvariant(), Chrome + value, v, "Chrome: " + name, Category.Aplicaciones, reason, benefit, loss, "https://chromeenterprise.google/policies/") { App = "chrome.exe", Optional = true, Costly = costly };
    private static LeanSetting W(string id, string address, int v, string name, Category c, string reason, string loss, string doc, string benefit = Net, int build = 0, bool costly = false) => new("opt.win." + id, address, v, "Windows: " + name, c, reason, benefit, loss, doc) { MinBuild = build, Optional = true, Costly = costly };

    private static readonly IReadOnlyList<LeanSetting> Own =
    [
        // ---- Edge ----
        E("SleepingTabsEnabled", 1, "asegurar que las pestañas duerman", "Una pestaña dormida libera CPU y parte de su RAM.", "Alguna página tarda un instante en despertar."),
        E("AutoDiscardSleepingTabsEnabled", 1, "descartar las pestañas dormidas hace tiempo", "Edge puede vaciar de la RAM las que llevan mucho sin usarse.", "La página se recarga al volver y puede perder lo escrito.", costly: true),
        E("HardwareAccelerationModeEnabled", 1, "usar la gráfica para dibujar", "Sin la gráfica, los vídeos y las páginas los dibuja el procesador.", "Con un controlador defectuoso puede haber fallos visuales.", "Menos uso del procesador."),
        E("EdgeShoppingAssistantEnabled", 0, "quitar el asistente de compras", "Revisa las tiendas que visitas para buscar precios y cupones.", "Pierdes cupones y comparación de precios."),
        E("ShowRecommendationsEnabled", 0, "quitar recomendaciones y avisos", "Edge muestra sugerencias sobre sus propias funciones.", "Pierdes esas sugerencias."),
        E("SpotlightExperiencesAndRecommendationsEnabled", 0, "quitar fondos y consejos de Microsoft", "Edge descarga fondos, textos y consejos.", "Pierdes ese contenido.", Net),
        E("NewTabPageContentEnabled", 0, "nueva pestaña sin noticias", "La nueva pestaña carga una portada con noticias y anuncios.", "Pierdes las noticias al abrir una pestaña."),
        E("NewTabPageAllowedBackgroundTypes", 3, "nueva pestaña sin imagen de fondo", "La imagen del día se descarga y se dibuja en cada pestaña nueva.", "La página de inicio queda lisa."),
        E("NewTabPageHideDefaultTopSites", 1, "nueva pestaña sin sitios promocionados", "La nueva pestaña incluye accesos elegidos por Microsoft.", "Pierdes esos accesos.", "Menos elementos que cargar."),
        E("NewTabPageQuickLinksEnabled", 0, "nueva pestaña sin accesos rápidos", "Los accesos cargan iconos y sugerencias.", "Pierdes los accesos rápidos.", "Menos elementos que cargar."),
        E("NewTabPageBingChatEnabled", 0, "nueva pestaña sin chat de Bing", "Añade tres accesos al chat en cada pestaña nueva.", "Pierdes esos accesos.", "Menos elementos que cargar."),
        E("PersonalizationReportingEnabled", 0, "no enviar el historial para personalizar", "Edge envía datos de navegación para personalizar anuncios y noticias.", "Los anuncios y noticias serán menos afines.", Net),
        E("DiagnosticData", 0, "no enviar datos de diagnóstico", "Edge envía datos de uso y de errores.", "Microsoft tendrá menos datos para corregir fallos.", Net),
        E("UrlDiagnosticDataEnabled", 0, "no enviar direcciones en los diagnósticos", "Los diagnósticos pueden incluir las páginas visitadas.", "Ninguna función visible.", Net),
        E("SearchSuggestEnabled", 0, "no pedir sugerencias al escribir", "Cada letra en la barra de direcciones genera una consulta.", "Pierdes las sugerencias de búsqueda.", Net, true),
        E("LocalProvidersEnabled", 0, "no sugerir desde favoritos e historial", "Edge busca en tus datos mientras escribes.", "La barra no propondrá páginas que ya visitaste.", costly: true),
        E("AlternateErrorPagesEnabled", 0, "no buscar alternativas al fallar una página", "Consulta un servicio web cuando una dirección no carga.", "Verás un mensaje de error sencillo.", Net),
        E("ResolveNavigationErrorsUseWebService", 0, "no usar un servicio web para comprobar la red", "Edge hace conexiones extra para detectar redes de hotel o aeropuerto.", "El acceso a esas redes puede tardar más en aparecer.", Net),
        E("MicrosoftEdgeInsiderPromotionEnabled", 0, "no anunciar las versiones de prueba", "Muestra un anuncio de Edge Insider.", "Ninguna función útil.", "Menos avisos."),
        E("DefaultBrowserSettingsCampaignEnabled", 0, "no pedir ser el navegador predeterminado", "Edge muestra campañas para cambiar tu navegador y buscador.", "Ninguna función útil.", "Menos avisos."),
        E("ShowMicrosoftRewards", 0, "quitar Microsoft Rewards", "Edge consulta tus puntos y muestra avisos.", "No verás tus puntos en Edge.", Net),
        E("VisualSearchEnabled", 0, "quitar la búsqueda por imagen", "Añade un botón sobre las imágenes de cada página.", "No podrás buscar una imagen desde la página."),
        E("EnableMediaRouter", 0, "quitar la transmisión a la tele", "Edge busca dispositivos Google Cast en tu red.", "No podrás enviar vídeo a la tele desde Edge.", Net, true),
        E("AutoplayAllowed", 0, "no reproducir vídeos solos", "Los vídeos automáticos usan CPU, gráfica y red.", "Tendrás que pulsar para reproducir.", "Menos CPU, gráfica y red al abrir páginas.", true),
        E("TextPredictionEnabled", 0, "no predecir lo que escribes", "Un servicio web propone el final de tus frases.", "Pierdes la predicción de texto.", Net),
        E("MicrosoftEditorProofingEnabled", 0, "usar solo el corrector local", "Microsoft Editor revisa el texto en un servicio web.", "La corrección gramatical será más básica.", Net),
        E("EdgeAutofillMlEnabled", 0, "rellenar formularios sin aprendizaje automático", "Usa un modelo para adivinar qué va en cada campo.", "El autorrelleno puede acertar menos."),
        E("BuiltInAIAPIsEnabled", 0, "impedir que las páginas usen la IA local", "Una página puede pedir a Edge que ejecute un modelo en tu equipo.", "Esas páginas no tendrán ayudas de IA."),
        E("AIGenThemesEnabled", 0, "quitar los temas creados con IA", "Función para generar fondos con IA.", "No podrás crearlos.", "Una función menos que cargar."),
        E("ComposeInlineEnabled", 0, "quitar la redacción con IA", "Añade una ayuda de escritura en los cuadros de texto.", "Pierdes esa ayuda."),
        E("EdgeHistoryAISearchEnabled", 0, "quitar la búsqueda con IA en el historial", "Usa un modelo local para buscar en tu historial.", "El historial se busca solo por palabras."),
        E("TabServicesEnabled", 0, "no agrupar pestañas con un servicio web", "Envía datos de tus pestañas para proponer grupos.", "Tendrás que poner nombre a los grupos.", Net),
        E("EdgeWorkspacesEnabled", 0, "quitar las áreas de trabajo", "Sincroniza grupos de pestañas en la nube.", "No podrás usar áreas de trabajo.", Net, true),
        E("EdgeEDropEnabled", 0, "quitar Drop", "Sincroniza mensajes y archivos entre tus dispositivos.", "No podrás usar Drop.", Net),
        E("UploadFromPhoneEnabled", 0, "quitar la subida desde el móvil", "Permite elegir archivos del móvil al subirlos a una web.", "Solo podrás subir archivos del equipo.", "Una función menos que cargar."),
        E("SplitScreenEnabled", 0, "quitar la pantalla dividida", "Dos páginas a la vez gastan como dos pestañas activas.", "No podrás dividir una pestaña.", costly: true),
        E("PictureInPictureOverlayEnabled", 0, "quitar el botón de vídeo flotante", "Añade un botón sobre cada vídeo.", "Pierdes ese acceso directo."),
        E("ReadAloudEnabled", 0, "quitar la lectura en voz alta", "Función de lectura de páginas.", "No podrás escuchar las páginas.", "Una función menos que cargar.", true),
        E("LiveCaptionsAllowed", 0, "quitar los subtítulos automáticos", "Reconocen la voz en tu equipo mientras suena un vídeo.", "Pierdes una ayuda de accesibilidad.", "Menos CPU con vídeos.", true),
        E("StandaloneHubsSidebarEnabled", 0, "quitar la barra lateral del escritorio", "Edge puede dejar una barra fija en el escritorio.", "No podrás usar esa barra."),
        E("InAppSupportEnabled", 0, "quitar el soporte integrado", "Permite contactar con soporte desde Edge.", "Tendrás que usar la web de soporte.", "Una función menos que cargar."),
        E("UserFeedbackAllowed", 0, "quitar el envío de comentarios", "Función para enviar opiniones a Microsoft.", "No podrás enviarlas desde Edge.", "Una función menos que cargar."),
        // ---- Chrome ----
        C("HardwareAccelerationModeEnabled", 1, "usar la gráfica para dibujar", "Sin la gráfica, los vídeos y las páginas los dibuja el procesador.", "Con un controlador defectuoso puede haber fallos visuales.", "Menos uso del procesador."),
        C("IntensiveWakeUpThrottlingEnabled", 1, "frenar las páginas ocultas", "Las páginas ocultas pueden despertar el procesador a cada momento.", "Alguna web puede actualizarse más tarde en segundo plano.", "Menos CPU con muchas pestañas."),
        C("AutoplayAllowed", 0, "no reproducir vídeos solos", "Los vídeos automáticos usan CPU, gráfica y red.", "Tendrás que pulsar para reproducir.", "Menos CPU, gráfica y red al abrir páginas.", true),
        C("GeminiSettings", 1, "quitar Gemini", "Integra un asistente en el navegador.", "Pierdes Gemini dentro de Chrome."),
        C("GenAiDefaultSettings", 2, "quitar las funciones de IA generativa", "Es el valor general para las ayudas de IA de Chrome.", "Pierdes las ayudas de IA.", costly: true),
        C("AIModeSettings", 1, "quitar el modo IA de la barra", "Añade accesos al modo IA en la barra y la nueva pestaña.", "Pierdes esos accesos.", "Menos elementos que cargar."),
        C("HelpMeWriteSettings", 2, "quitar la ayuda de escritura", "Añade una ayuda de IA en los cuadros de texto.", "Pierdes esa ayuda."),
        C("CreateThemesSettings", 2, "quitar los temas creados con IA", "Función para generar fondos con IA.", "No podrás crearlos.", "Una función menos que cargar."),
        C("BuiltInAIAPIsEnabled", 0, "impedir que las páginas usen la IA local", "Una página puede pedir a Chrome que ejecute un modelo en tu equipo.", "Esas páginas no tendrán ayudas de IA."),
        C("NTPCardsVisible", 0, "nueva pestaña sin tarjetas", "Las tarjetas cargan contenido en cada pestaña nueva.", "Pierdes las tarjetas."),
        C("MediaRecommendationsEnabled", 0, "quitar las recomendaciones de vídeo y música", "Chrome propone contenido según lo que ves.", "Pierdes esas propuestas.", Net),
        C("PromotionsEnabled", 0, "quitar las promociones", "Muestra anuncios de productos de Google.", "Ninguna función útil.", "Menos avisos."),
        C("ShoppingListEnabled", 0, "quitar el seguimiento de precios", "Vigila los precios de los productos guardados.", "No te avisará cuando bajen.", Net),
        C("SearchSuggestEnabled", 0, "no pedir sugerencias al escribir", "Cada letra en la barra de direcciones genera una consulta.", "Pierdes las sugerencias de búsqueda.", Net, true),
        C("SpellCheckServiceEnabled", 0, "usar solo el corrector local", "El corrector mejorado envía el texto a Google.", "La corrección será más básica.", Net),
        C("AlternateErrorPagesEnabled", 0, "no buscar alternativas al fallar una página", "Consulta un servicio web cuando una dirección no carga.", "Verás un mensaje de error sencillo.", Net),
        C("UrlKeyedAnonymizedDataCollectionEnabled", 0, "no enviar las páginas visitadas", "Envía direcciones a Google para mejorar sus servicios.", "Ninguna función visible.", Net),
        C("EnableMediaRouter", 0, "quitar la transmisión a la tele", "Chrome busca dispositivos Cast en tu red.", "No podrás enviar vídeo a la tele desde Chrome.", Net, true),
        C("DesktopSharingHubEnabled", 0, "quitar el menú de compartir", "Añade accesos para compartir páginas.", "Tendrás que copiar la dirección.", "Una función menos que cargar."),
        // ---- Windows: búsqueda y nube ----
        W("search-highlights", Win + "Windows Search|EnableDynamicContentInWSB", 0, "búsqueda sin contenido destacado", Category.Procesos, "El cuadro de búsqueda descarga dibujos y noticias del día.", "La búsqueda queda más sencilla.", Csp + "search"),
        W("search-box", User + "Explorer|DisableSearchBoxSuggestions", 1, "no guardar sugerencias en la búsqueda del Explorador", Category.Procesos, "El Explorador muestra tus búsquedas anteriores mientras escribes.", "No verás búsquedas anteriores.", Csp + "admx-windowsexplorer", Desk),
        W("search-cloud", Win + "Windows Search|AllowCloudSearch", 0, "no buscar en OneDrive y Outlook", Category.Red, "Cada búsqueda consulta también tus cuentas de Microsoft.", "Solo encontrarás archivos y programas del equipo.", Csp + "search", costly: true),
        W("search-location", Win + "Windows Search|AllowSearchToUseLocation", 0, "búsqueda sin ubicación", Category.Red, "La búsqueda puede consultar dónde estás.", "Los resultados locales serán menos precisos.", Csp + "search"),
        W("search-removable", Win + "Windows Search|DisableRemovableDriveIndexing", 1, "no indexar memorias USB", Category.Almacenamiento, "Windows lee e indexa las unidades extraíbles añadidas a las bibliotecas.", "Buscar dentro de ellas será más lento.", Csp + "search", "Menos lecturas de disco."),
        W("cortana", Win + "Windows Search|AllowCortana", 0, "desactivar Cortana", Category.Procesos, "Microsoft retiró Cortana, pero algunos equipos la conservan.", "No podrás usar Cortana.", Csp + "experience"),
        W("activity-feed", Win + "System|EnableActivityFeed", 0, "sin historial de actividad", Category.Procesos, "Windows registra los documentos y páginas que abres.", "Pierdes ese historial.", Csp + "privacy"),
        W("activity-publish", Win + "System|PublishUserActivities", 0, "no registrar actividades de programas", Category.Procesos, "Los programas anotan en Windows lo que haces.", "No podrás retomar actividades.", Csp + "privacy"),
        W("activity-upload", Win + "System|UploadUserActivities", 0, "no subir el historial de actividad", Category.Red, "Sincroniza lo que haces con tu cuenta de Microsoft.", "No verás la actividad en otros equipos.", Csp + "privacy"),
        W("clipboard-cloud", Win + "System|AllowCrossDeviceClipboard", 0, "no sincronizar el portapapeles", Category.Red, "Envía lo que copias a tus otros dispositivos.", "No podrás copiar en uno y pegar en otro.", Csp + "privacy"),
        W("clipboard-history", Win + "System|AllowClipboardHistory", 0, "sin historial del portapapeles", Category.Memoria, "Guarda en memoria textos e imágenes copiados.", "Windows + V no mostrará lo anterior.", Csp + "experience", "Menos RAM con copias grandes.", costly: true),
        W("messages", Win + "Messaging|AllowMessageSync", 0, "no sincronizar mensajes SMS", Category.Red, "Copia en la nube los mensajes de equipos con línea móvil.", "No se guardará esa copia.", Csp + "messaging"),
        W("maps", Win + "Maps|AutoDownloadAndUpdateMapData", 0, "no descargar mapas en segundo plano", Category.Red, "Windows actualiza los mapas sin conexión por su cuenta.", "Tendrás que actualizarlos a mano.", Csp + "maps"),
        W("delivery-background", Win + "DeliveryOptimization|DOPercentageMaxBackgroundBandwidth", 40, "limitar al 40 % la red de las actualizaciones", Category.Red, "Una actualización en segundo plano puede ocupar toda la conexión.", "Las actualizaciones tardarán más.", Csp + "deliveryoptimization", "Menos retraso de red al jugar mientras se descarga algo."),
        W("archive-apps", Win + "Appx|AllowAutomaticAppArchiving", 1, "archivar las aplicaciones de la Tienda que no usas", Category.Almacenamiento, "Las que nunca abres ocupan disco y se actualizan.", "Se descargan de nuevo al abrirlas. Tus datos se conservan.", Csp + "applicationmanagement", "Más espacio y menos actualizaciones.", 22000, true),
        // ---- Windows: diagnósticos y sugerencias ----
        W("telemetry", Win + "DataCollection|AllowTelemetry", 1, "enviar solo los diagnósticos obligatorios", Category.Red, "Los opcionales incluyen uso, páginas visitadas y volcados.", "Microsoft tendrá menos datos para corregir fallos. Si usas Windows Insider, puedes dejar de recibir versiones de prueba.", Csp + "system", costly: true),
        W("telemetry-logs", Win + "DataCollection|LimitDiagnosticLogCollection", 1, "no enviar registros de diagnóstico", Category.Red, "Windows puede enviar registros adicionales cuando algo falla.", "El soporte de Microsoft tendrá menos detalle.", Csp + "system", build: 22000),
        W("telemetry-dumps", Win + "DataCollection|LimitDumpCollection", 1, "no enviar volcados completos", Category.Red, "Un volcado puede ocupar mucho y contener memoria de tus programas.", "Solo se enviarán volcados reducidos.", Csp + "system", build: 22000),
        W("feedback", Win + "DataCollection|DoNotShowFeedbackNotifications", 1, "no pedir opiniones", Category.Procesos, "Windows muestra encuestas cada cierto tiempo.", "Ninguna función útil.", Csp + "experience", "Menos avisos."),
        W("ceip", @"HKLM\SOFTWARE\Policies\Microsoft\SQMClient\Windows|CEIPEnable", 0, "salir del programa de mejora", Category.Procesos, "Varias tareas recogen datos de uso para este programa.", "Ninguna función visible.", Csp + "admx-icm"),
        W("error-data", Win + "Windows Error Reporting|DontSendAdditionalData", 1, "no enviar datos extra de los errores", Category.Red, "Tras un fallo, Windows puede recoger y enviar más archivos.", "Microsoft tendrá menos detalle del fallo.", Csp + "errorreporting"),
        W("appcompat-telemetry", Win + "AppCompat|AITEnable", 0, "no medir el uso de los programas", Category.Procesos, "Registra qué funciones de Windows usa cada programa.", "Ninguna función visible.", Csp + "admx-appcompat"),
        W("appcompat-inventory", Win + "AppCompat|DisableInventory", 1, "no hacer inventario de programas", Category.Procesos, "Recorre programas, archivos y controladores para enviarlos a Microsoft.", "Windows sabrá menos sobre compatibilidad antes de una gran actualización.", Csp + "admx-appcompat", "Menos disco y CPU en segundo plano.", costly: true),
        W("steps-recorder", Win + "AppCompat|DisableUAR", 1, "desactivar la Grabación de acciones", Category.Procesos, "Herramienta antigua para grabar pasos.", "No podrás usarla.", Csp + "admx-appcompat", "Una función menos."),
        W("advertising", Win + "AdvertisingInfo|DisabledByGroupPolicy", 1, "sin identificador de publicidad", Category.Red, "Las aplicaciones lo usan para seguir tu actividad.", "Los anuncios serán menos afines.", Csp + "privacy"),
        W("tailored", User + "CloudContent|DisableTailoredExperiencesWithDiagnosticData", 1, "sin sugerencias según tus diagnósticos", Category.Procesos, "Usa tus datos para mostrar consejos y anuncios.", "Pierdes esos consejos.", Csp + "experience", "Menos avisos."),
        W("third-party", User + "CloudContent|DisableThirdPartySuggestions", 1, "sin sugerencias de otras empresas", Category.Procesos, "Windows puede mostrar contenido de terceros en sus fondos.", "Pierdes ese contenido.", Csp + "experience", "Menos avisos."),
        W("speech-online", @"HKLM\SOFTWARE\Policies\Microsoft\InputPersonalization|AllowInputPersonalization", 0, "sin reconocimiento de voz en línea", Category.Red, "Envía tu voz a un servicio de Microsoft.", "El dictado y las aplicaciones que dependen de él no funcionarán.", Csp + "privacy", costly: true),
        W("typing-data", @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\TextInput|AllowLinguisticDataCollection", 0, "no enviar lo que escribes para mejorar el teclado", Category.Red, "Recoge muestras de escritura.", "Ninguna función visible.", Csp + "textinput"),
        W("location-scripts", Win + "LocationAndSensors|DisableLocationScripting", 1, "impedir que los scripts lean la ubicación", Category.Red, "Los scripts antiguos pueden pedir la posición.", "Algún programa antiguo no sabrá dónde estás.", Csp + "admx-sensors"),
        W("recall", Win + "WindowsAI|DisableAIDataAnalysis", 1, "no guardar capturas para Recall", Category.Almacenamiento, "En equipos compatibles, guarda y analiza capturas de la pantalla.", "No podrás buscar en lo que viste.", Csp + "windowsai", "Menos disco y procesador en equipos con Recall.", 26100),
        W("click-to-do", Win + "WindowsAI|DisableClickToDo", 1, "quitar Haz clic", Category.Procesos, "Analiza la pantalla para ofrecer acciones en equipos compatibles.", "Pierdes esas acciones.", Csp + "windowsai", "Una función menos.", 26100),
        // ---- Windows: escritorio ----
        W("dwm-animations", Win + "DWM|DisallowAnimations", 1, "quitar las animaciones de las ventanas", Category.Gpu, "La gráfica dibuja cada apertura y cierre.", "Las ventanas aparecen de golpe.", Csp + "admx-dwm", "Más agilidad con gráficos integrados.", costly: true),
        W("logon-blur", Win + "System|DisableAcrylicBackgroundOnLogon", 1, "inicio de sesión sin desenfoque", Category.Gpu, "El desenfoque lo dibuja la gráfica justo al arrancar.", "El fondo se ve nítido.", Csp + "admx-logon", "Un efecto menos en el arranque."),
        W("spi-animations", Shell + "TurnOffSPIAnimations", 1, "quitar las animaciones de menús y controles", Category.Gpu, "Cada menú se abre con una transición.", "Los menús aparecen de golpe.", Csp + "admx-explorer", Desk, costly: true),
        W("network-thumbnails", Shell + "DisableThumbnailsOnNetworkFolders", 1, "carpetas de red sin miniaturas", Category.Red, "Crear miniaturas obliga a leer los archivos por la red.", "Verás iconos en esas carpetas.", Csp + "admx-thumbnails", "Las carpetas de red se abren antes."),
        W("network-thumbsdb", User + "Explorer|DisableThumbsDBOnNetworkFolders", 1, "no crear thumbs.db en la red", Category.Almacenamiento, "Guarda un archivo oculto en cada carpeta de red.", "Las miniaturas de red se generan cada vez.", Csp + "admx-thumbnails", "Menos escrituras por la red."),
        W("shortcut-search", Shell + "NoResolveSearch", 1, "no buscar en todo el disco un acceso roto", Category.Almacenamiento, "Si un acceso directo falla, Windows recorre la unidad.", "Tendrás que buscar tú el programa movido.", Csp + "admx-startmenu", "Evita lecturas largas de disco."),
        W("jump-remote", User + "Explorer|NoRemoteDestinations", 1, "listas recientes sin archivos de red", Category.Red, "Windows comprueba los archivos remotos recientes.", "No verás archivos de red en las listas.", Csp + "admx-taskbar", "Evita esperas si la red no responde."),
        W("feature-balloons", User + "Explorer|NoBalloonFeatureAdvertisements", 1, "sin globos que anuncian funciones", Category.Procesos, "Windows anuncia funciones en la barra de tareas.", "Ninguna función útil.", Csp + "admx-taskbar", "Menos avisos."),
        W("store-openwith", User + "Explorer|NoUseStoreOpenWith", 1, "no buscar en la Tienda al abrir un archivo", Category.Red, "Con un archivo desconocido, propone buscar una aplicación.", "Tendrás que elegirla tú.", Csp + "admx-icm", "Una consulta menos."),
        W("tile-notifications", @"HKCU\Software\Policies\Microsoft\Windows\CurrentVersion\PushNotifications|NoTileApplicationNotification", 1, "sin iconos dinámicos en Inicio", Category.Procesos, "Las aplicaciones actualizan sus mosaicos en segundo plano.", "Los mosaicos no muestran novedades. En Windows 11 casi no se usan.", Csp + "notifications"),
        W("notification-mirror", @"HKCU\Software\Policies\Microsoft\Windows\CurrentVersion\PushNotifications|DisallowNotificationMirroring", 1, "no duplicar notificaciones en otros equipos", Category.Red, "Envía tus avisos a tus otros dispositivos.", "No verás los avisos de un equipo en otro.", Csp + "notifications"),
        W("start-sites", Win + "Explorer|HideRecommendedPersonalizedSites", 1, "Inicio sin páginas recomendadas", Category.Procesos, "El menú Inicio propone webs según tu navegación.", "Pierdes esas propuestas.", Csp + "start", "Menos contenido que cargar.", 22000),
        W("start-tips", Advanced + "Start_IrisRecommendations", 0, "Inicio sin consejos ni anuncios", Category.Procesos, "El menú Inicio muestra consejos y aplicaciones nuevas.", "Pierdes esas propuestas.", W11, "Menos contenido que cargar.", 22000),
        W("start-docs", Advanced + "Start_TrackDocs", 0, "no recordar los archivos recientes", Category.Procesos, "Windows anota cada archivo para mostrarlo en Inicio y en el Explorador.", "Pierdes las listas de recientes.", Common, "Menos trabajo del Explorador.", costly: true),
        W("task-view", Advanced + "ShowTaskViewButton", 0, "quitar el botón Vista de tareas", Category.Procesos, "Ocupa sitio en la barra.", "Windows + Tab sigue funcionando.", W11, "Una barra más sencilla. No mejora el rendimiento.", 22000),
        W("taskbar-share", Advanced + "TaskbarSn", 0, "no ofrecer compartir ventanas desde la barra", Category.Procesos, "Añade una acción a las miniaturas durante una llamada.", "Tendrás que compartir desde el programa.", W11, Desk, 22000),
        W("taskbar-flash", Advanced + "TaskbarFlashing", 0, "sin parpadeos en la barra de tareas", Category.Procesos, "Los programas parpadean para pedir atención.", "Puedes tardar más en ver un aviso.", W11, "Menos distracciones. No mejora el rendimiento.", 22000),
    ];

    /// <summary>Las de este archivo más las de SavingsSettings. Añadir una lista nueva aquí la hace leer, ofrecer y revertir sola.</summary>
    public static readonly IReadOnlyList<LeanSetting> All = [.. Own, .. SavingsSettings.All];
}

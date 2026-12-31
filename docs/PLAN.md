# Plan y estado por fases

| Fase | Estado | Qué hay y qué falta |
|---|---|---|
| 1. Base, permisos, datos, registro de errores | Hecha | Diario de cambios, elevación bajo petición, errores locales |
| 2. Auditoría de hardware y Windows | Hecha | Falta la temperatura exacta de la CPU: Windows no ofrece una API general. La de la gráfica sí se lee |
| 3. Procesos, servicios, inicio y aplicaciones | Hecha | Incluye inicio de Store y tareas programadas |
| 4. Descubrimiento dinámico y reglas | Hecha | Cuatro niveles, estadísticas, correlaciones e informe |
| 5. Motor de optimización y reversión | Hecha | Incluye punto de restauración de Windows opcional, solo como administrador |
| 6. Perfiles de hardware | Hecha | Orientativos |
| 7. Videojuegos | Hecha | Steam, Epic, GOG, Xbox, EA, Ubisoft, Rockstar, Battle.net y Riot. La configuración gráfica actual solo se lee en juegos de Unreal |
| 8. Medición antes y después | Hecha | Sistema y FPS de DirectX 9 a 12. Vulkan y OpenGL no siempre se pueden medir |
| 9. Asistente de IA | Hecha | Resumen local sin internet y consulta opcional a Claude. Falta probarla con una clave real |
| 10. Instalador y desinstalador | Hecha | Inno Setup, creado y probado en GitHub Actions. Sin firma digital: SmartScreen puede avisar |
| 11. Actualizaciones | Hecha | Desde GitHub, bajo petición y con huella SHA-256. El salto de 0.2.0 a 0.3.0 está pendiente de probar |
| 12. Pruebas en otros equipos | Parcial | Automáticas en Windows Server 2022 y 2025, además del equipo de desarrollo. Faltan Windows 10, portátiles, gráficos híbridos, NVIDIA e Intel |
| Modo máximo rendimiento | Hecha | Falta medir los FPS que gana en un equipo real con gráficos integrados |
| Ahorro total | Hecha | Un botón aplica todos los ajustes de ahorro (más de 170 evaluados) y vigila los programas de fondo con EcoQoS y liberación de RAM. Falta medir de forma sostenida cuánto baja el consumo en un portátil real |
| Modo Potato (Fortnite) | Hecha | Detecta el juego, pone su GameUserSettings.ini al mínimo y suma capas seguras de FPS: sin tope de FPS, Engine.ini, ajustes de Windows solo para Fortnite y prioridad alta del juego, todo con copia y restauración. Tiene dos perfiles: Potato normal y Potato extremo (1280×720, resolución 3D al 33 %, mallas Low, tope de 60 FPS, follaje y sombras extra desactivados) para equipos muy flojos. Probado con el archivo real de Fortnite 44.10 y con FPS de partidas reales del registro del juego (100–120 antes; 170–193 con gráficos al mínimo y sin tope, casi el doble). Muestra tus FPS reales por partida en la página. Falta medir en partida las capas de Engine.ini y de Windows, y probar el perfil extremo en un equipo de bajos recursos |
| Duplicar FPS | Hecha | Página propia con un botón que lanza Upo.FrameGen.exe: captura externa de la ventana por Windows Graphics Capture para cualquier juego, interpolación de movimiento en Direct3D 11 (luma a 1/4, búsqueda por bloques, refinado, suavizado y mezcla compensada), multiplicador universal ×2/×3/×4 independiente del monitor (que solo limita el máximo visible), reconexión automática si el juego recrea su ventana y pausa con aviso en pantalla completa exclusiva. Probado con una ventana real en el equipo de desarrollo (22 → 41,9 con ×2, 20 → 55,9 con ×3, tope de 60 Hz avisado, reconexión tras recrear la ventana), con 191 pruebas automáticas y con pruebas de GPU sobre WARP; falta probarlo en Fortnite, en un monitor de 120/144 Hz y medir en GPU real a 1080p |
| Pedir administrador al abrir | Hecha | La aplicación se relanza como administrador al iniciarse y, si se rechaza, muestra el aviso y sigue en modo limitado |
| Simulacro de Cyberpunk 2077 | Hecha | Los FPS salvo el dato de partida son estimaciones. Falta contrastarlas en un equipo real |
| CPU y GPU | Hecha | La lectura de NVIDIA se probó con un controlador simulado, no con una placa real. Falta usar el detector de límites en un juego y probar el cambio de frecuencia en una pantalla que admita más |
| 100 opciones como mínimo | Hecha | Una prueba lo comprueba en el análisis rápido. Cuenta lo ya optimizado; excluye lo incompatible |
| Perfil personalizado | Pendiente | Hoy se eligen los cambios uno a uno, sin guardar la selección como perfil |

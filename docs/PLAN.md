# Plan y estado por fases

| Fase | Estado | Qué hay y qué falta |
|---|---|---|
| 1. Base, permisos, datos, registro de errores | Hecha | Diario de cambios, elevación bajo petición, errores locales |
| 2. Auditoría de hardware y Windows | Hecha | Falta la temperatura exacta de CPU y GPU: Windows no ofrece una API general |
| 3. Procesos, servicios, inicio y aplicaciones | Hecha | Incluye inicio de Store y tareas programadas |
| 4. Descubrimiento dinámico y reglas | Hecha | Cuatro niveles, estadísticas, correlaciones e informe |
| 5. Motor de optimización y reversión | Hecha | Incluye punto de restauración de Windows opcional, solo como administrador |
| 6. Perfiles de hardware | Hecha | Orientativos |
| 7. Videojuegos | Hecha | Steam, Epic, GOG, Xbox, EA, Ubisoft, Rockstar, Battle.net y Riot. La configuración gráfica actual solo se lee en juegos de Unreal |
| 8. Medición antes y después | Hecha | Sistema y FPS de DirectX 9 a 12. Vulkan y OpenGL no siempre se pueden medir |
| 9. Asistente de IA | Hecha | Resumen local sin internet y consulta opcional a Claude. Falta probarla con una clave real |
| 10. Instalador y desinstalador | Hecha | Inno Setup, creado y probado en GitHub Actions. Sin firma digital: SmartScreen puede avisar |
| 11. Actualizaciones | Hecha | Desde GitHub, bajo petición y con huella SHA-256. Falta probar un salto real entre dos versiones |
| 12. Pruebas en otros equipos | Parcial | Automáticas en Windows Server 2022 y 2025, además del equipo de desarrollo. Faltan Windows 10, portátiles, gráficos híbridos, NVIDIA e Intel |
| Modo máximo rendimiento | Hecha | Falta medir los FPS que gana en un equipo real con gráficos integrados |
| Simulacro de Cyberpunk 2077 | Hecha | Los FPS salvo el dato de partida son estimaciones. Falta contrastarlas en un equipo real |
| Perfil personalizado | Pendiente | Hoy se eligen los cambios uno a uno, sin guardar la selección como perfil |

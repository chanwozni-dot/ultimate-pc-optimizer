# Arquitectura

```
Upo.App (WinUI 3)    Upo.Cli (auditoría en consola)
        │                     │
        ├── Upo.Diagnostics ──┤   módulos y descubrimiento, solo lectura
        ├── Upo.Optimization ─┤   reglas, perfil, seguridad, ejecución y reversión
        ├── Upo.Data ─────────┤   SQLite: diario de cambios, auditorías, errores y datos leídos
        ├── Upo.Windows ──────┘   API de Windows, WMI, DXGI, ETW, restauración y manejadores de cambios
        └── Upo.Online            único proyecto con acceso a internet: Steam, GitHub y Anthropic
                    │
                Upo.Core          modelos y contratos, sin dependencias
```

## Flujo

1. `AuditEngine` ejecuta los `IScanModule` en paralelo limitado (de 1 a 4). Cada dato (`Fact`) guarda su fuente. Lo que falla se registra como `AuditGap`.
2. En los niveles profundo y especializado, `DiscoveryEngine` enumera las fuentes que existen en este Windows y las lee mediante `ISourceConnector`. Quita duplicados, omite datos personales y guarda por lotes en `observaciones.db`.
3. `RuleEngine` evalúa cada `Rule` y genera hallazgos y optimizaciones. Rechaza identificadores y cambios repetidos. Una regla sin datos termina en «faltan datos», nunca en «todo correcto».
4. `SelectionModel` mantiene la selección individual y la conserva cuando llegan los datos profundos. Solo viene marcado lo de riesgo bajo.
5. `ExecutionEngine.Prepare` comprueba seguridad, permisos, estado actual, conflictos y dependencias.
6. `ExecuteAsync` repite las comprobaciones, guarda el valor original en disco, escribe, vuelve a leer y restaura si algo falla.
7. `RevertAsync` restaura en orden inverso, no pisa valores modificados después y exige deshacer primero el cambio más reciente sobre un mismo ajuste.

## Juegos, medición, asistente y actualizaciones

- `GameInspector` lee la carpeta del juego: motor, tecnologías, antitrampas y configuración de Unreal. `GameAdvisor` lo compara con el equipo. No puntúa modelos de procesador o gráfica ni predice FPS.
- `Turbo` aplica cambios temporales a todo el equipo: cierre de los programas elegidos, EcoQoS y prioridad en los de fondo, energía y resolución. Guarda el estado previo en `modo-rendimiento.json` antes de cada cambio y lo restaura al terminar, o en el siguiente arranque si hubo un cierre inesperado. Con gráficos integrados no fuerza la CPU, porque comparten el límite de energía. No toca seguridad, audio, controladores, chat de voz, servicios ni tiendas de juegos.
- `LiveSensors` lee CPU, gráfica y memoria con contadores de Windows y `GpuSensor` (D3DKMT). En NVIDIA, `Nvml` usa la biblioteca de su controlador, solo para leer. Un sensor ausente se muestra como no disponible.
- `Bottleneck` interpreta 45 s de lecturas con el juego abierto. Mira el hilo más cargado, porque Windows lo cambia de núcleo. Sus umbrales son prácticos, no oficiales.
- `HardwareBench` ejecuta una carga fija en CPU y en la gráfica (Direct3D 11). Sirve para comparar el equipo consigo mismo.
- `ApplyFlow` es el único camino de la interfaz para aplicar cambios. Subir la frecuencia de una pantalla es temporal: solo se guarda al confirmar. Sin respuesta en 15 s se restaura, y si la aplicación se cierra lo hace Windows.
- `HardwareCeiling` muestra lo que solo se arregla en la BIOS o con hardware: doble canal, XMP y memoria reservada.
- `PresentTrace` mide fotogramas con los eventos ETW de DirectX. No se inyecta en el juego. Requiere administrador y no cubre siempre Vulkan ni OpenGL.
- `Upo.FrameGen` es un ejecutable aparte que lanza la página «Duplicar FPS». Captura la ventana elegida con Windows Graphics Capture (`CaptureSession`), estima el movimiento entre fotogramas en Direct3D 11 con cuatro pasadas de cómputo y una de píxel (`FrameInterpolator`, HLSL en `Shaders`), decide qué imagen toca en cada refresco de la pantalla según un multiplicador universal ×2/×3/×4 (`FramePacer`, sin GPU; inserta factor − 1 intermedios por par y se limita a los refrescos disponibles) y la presenta en una ventana superpuesta transparente a los clics (`OverlayWindow`). Si el juego recrea su ventana, busca la nueva del mismo proceso (`--pid`) y crea otra sesión de captura; si detecta pantalla completa exclusiva (`SHQueryUserNotificationState`), oculta la superposición y avisa. El proceso escribe estado y FPS en un archivo JSON que la interfaz lee cada 400 ms (`FrameBoost`). Si la aplicación que lo lanzó desaparece, se detiene solo.
- `SystemSampler` mide CPU, memoria, disco e interrupciones durante 60 s. `Measurements.Compare` solo habla de mejora si la diferencia supera la variación medida.
- `Diagnosis` prepara el resumen local y el JSON del asistente. `ClaudeAdvisor` no declara herramientas y descarta los identificadores ajenos al catálogo. La persona ve el contenido exacto y lo confirma antes de cada envío.
- `Updater` solo acepta instaladores del repositorio oficial y comprueba tamaño y SHA-256 antes de abrirlos. Los instaladores no llevan firma digital.
- Nada de `Upo.Online` se ejecuta sin pulsar un botón.

## Seguridad

- Solo se modifica Windows mediante `ISettingHandler`. Cada manejador tiene una **lista cerrada** de destinos, comprobada al aplicar y al revertir.
- No se ejecutan comandos ni scripts. El asistente solo puede referirse a identificadores del catálogo y no puede marcar ni aplicar cambios.
- El punto de restauración de Windows es una protección adicional: la reversión depende del diario propio.
- Los cambios de riesgo alto exigen una confirmación adicional.
- `ServiceStartHandler` solo admite automático o manual en servicios de terceros; nunca «deshabilitado». Rechaza Windows, seguridad, controladores y actualizadores.
- `TaskHandler` activa o desactiva; nunca borra ni crea tareas, y rechaza las de Windows.
- Los valores de seguridad alterados solo se informan: ningún manejador puede escribirlos.
- Las tareas irreversibles, como borrar archivos, quedan fuera: se muestran como acción manual.

## Ampliar el catálogo

| Quiero añadir | Dónde |
|---|---|
| Una fuente de datos | Un `ISourceConnector` registrado en `DiscoveryEngine.CreateDefault`, o una línea en `RegistryConnector.Areas` |
| Un valor de Registro alterado | Una línea en `ConfigChecks.All`. Crea la lectura, la regla y, si indicas `Default`, la opción de restaurarlo |
| Un ahorro mediante directiva oficial | Una línea en `LeanSettings.All`. Crea la lectura, la ficha y el permiso para escribirla |
| Un ajuste opcional de ganancia pequeña | Una línea en `OptionalSettings.All`. Nunca viene marcado |
| Un parámetro del plan de energía | Una línea en `PowerTunings` y su ficha en `CpuGpuProvider` |
| Una regla o correlación | Un `Rule` en `SystemRules` o `SoftwareRules` |
| Un tipo de cambio nuevo | Un `ISettingHandler` con lista cerrada, en `WindowsHandlers.Create` |

Documenta la fuente y añade una prueba.

Un ajuste sin fuente oficial se marca como `Evidence.Community`. Si las fuentes se contradicen, solo se informa.

## Descartado tras consultar documentación

`NetworkThrottlingIndex`, `SystemResponsiveness`, `TcpAckFrequency`, `LargeSystemCache`, `DisablePagingExecutive`, `Win32PrioritySeparation`, opciones de `bcdedit`, vaciar la memoria en espera, eliminar la paginación, desactivar SysMain y reducir protecciones de seguridad. No hay evidencia de beneficio general o ponen en riesgo el equipo. Si otro programa ya los cambió, la aplicación ofrece volver al valor de Windows, sin marcarlo.

# Ultimate PC Optimizer

Audita Windows 10 y 11 a fondo y propone mejoras individuales, verificadas y reversibles. C#, .NET 10 LTS, WinUI 3 y SQLite.

## Instalar

Descarga el archivo `-setup.exe` de [Releases](https://github.com/chanwozni-dot/ultimate-pc-optimizer/releases/latest). Requiere Windows de 64 bits, versión 1809 o posterior. El instalador no tiene firma digital, así que SmartScreen puede mostrar un aviso.

## Qué hace

- Analiza hardware, Windows, procesos, servicios, inicio, almacenamiento, red y juegos, en cuatro niveles, hasta uno que mide el uso durante 5 minutos.
- Aplica solo los cambios que marcas. Guarda el valor original, comprueba el resultado y permite deshacerlo.
- Modo máximo rendimiento para toda la PC mientras juegas: libera RAM, frena los programas de fondo, sube la energía y puede bajar la resolución de la pantalla. Al terminar restaura lo que cambió.
- Ahorro total: un solo botón. Aplica de una vez todos los ajustes de ahorro de CPU, RAM, VRAM y red (Edge, Chrome, Windows, efectos visuales y plan Economizador) y, mientras está activo, pasa los programas de fondo al modo de eficiencia y les suelta la RAM cada 20 segundos. El programa que tienes delante no se toca. Todo se revierte desde Historial.
- Modo Potato para Fortnite: detecta el juego y lleva su configuración gráfica al mínimo (resolución 3D al 50 %, sin sombras, reflejos, efectos ni texturas altas) y sin tope de FPS. Suma ajustes extra al Engine.ini, ajustes de Windows solo para Fortnite y prioridad alta del juego mientras se juega. Incluye un perfil Potato extremo para equipos muy flojos que necesitan 60 FPS mínimos: salida 1280×720, resolución 3D al 33 %, mallas Low, tope de 60 FPS y más recortes de follaje y sombras. Todo se guarda y se restaura con un botón; no toca ejecutables ni archivos de la instalación. Muestra también tus FPS reales por partida, leídos del registro de Fortnite.
- Duplicar FPS universal: un multiplicador ×2, ×3 o ×4 para cualquier juego, monitor o gráfica. Captura la ventana del juego de forma externa (Windows Graphics Capture, como OBS; sin inyectar nada en el juego), estima el movimiento entre dos fotogramas reales en Direct3D 11 e inserta (factor − 1) intermedios en cada par; el monitor solo limita el máximo visible y la aplicación lo avisa. Si el juego recrea su ventana se reconecta solo, y si está en pantalla completa exclusiva lo detecta y se pone en pausa con el aviso. La superposición no recibe clics ni roba el foco; suma un refresco de latencia (16–33 ms) y algo de uso de GPU. Ctrl + Alt + F12 lo detiene.
- Al abrir la aplicación se piden permisos de administrador. Si se rechazan, avisa: «Necesitas entrar al programa como administrador para poder aplicar todas las funciones».
- Sección CPU y GPU: sensores en vivo, detector de lo que limita tu juego, ajustes de energía, pantalla y gráfica, y una prueba de 25 segundos para comparar antes y después. Lee gráficas AMD, Intel y NVIDIA.
- Al menos 100 opciones evaluadas en cualquier nivel de análisis, contando las que ya están bien. Las opcionales, de ganancia pequeña, nunca vienen marcadas.
- Simulacro de Cyberpunk 2077: enfrenta un Ryzen 5 con gráficos integrados, o tu equipo, a los requisitos de Steam. Ofrece de 50 a 60 soluciones y dice quién hace cada una. Separa los FPS publicados de los estimados.
- Ahorro de RAM en Edge, Chrome y Windows con directivas oficiales.
- Compara tus juegos con el equipo y mide FPS reales y uso del sistema antes y después.
- Resume por dónde empezar sin internet. Consultar a Claude es opcional y usa tu propia clave.

No desactiva protecciones de seguridad, no borra archivos y no promete FPS. El análisis se queda en tu equipo; solo se conecta cuando pulsas buscar actualizaciones, consultar requisitos en Steam o preguntar a Claude.

## Uso desde VS Code

| Acción | Comando |
|---|---|
| Compilar (Ctrl+Mayús+B) | `.\dev.ps1 build` |
| Pruebas | `.\dev.ps1 test` |
| Abrir la aplicación | `.\dev.ps1 run` |
| Auditoría en consola, solo lectura | `.\dev.ps1 audit` |
| Auditoría especializada en consola | `.\dev.ps1 audit-full` |
| Publicar versión autocontenida | `.\dev.ps1 publish` |

`dev.ps1` usa el SDK portátil de `D:\dev\dotnet` si existe. Se puede cambiar con la variable `UPO_DOTNET`. No hace falta Visual Studio.

## Documentación

- [Cómo se calcula el simulacro](docs/SIMULACRO.md)
- [Arquitectura](docs/ARQUITECTURA.md)
- [Diagnóstico del escáner anterior](docs/DIAGNOSTICO.md)
- [Plan y estado por fases](docs/PLAN.md)

# Ultimate PC Optimizer

Audita Windows 10 y 11 a fondo y propone mejoras individuales, verificadas y reversibles. C#, .NET 10 LTS, WinUI 3 y SQLite.

## Instalar

Descarga el archivo `-setup.exe` de [Releases](https://github.com/chanwozni-dot/ultimate-pc-optimizer/releases/latest). Requiere Windows de 64 bits, versión 1809 o posterior. El instalador no tiene firma digital, así que SmartScreen puede mostrar un aviso.

## Qué hace

- Analiza hardware, Windows, procesos, servicios, inicio, almacenamiento, red y juegos, en tres niveles de profundidad.
- Aplica solo los cambios que marcas. Guarda el valor original, comprueba el resultado y permite deshacerlo.
- Configura los gráficos de tus juegos según el equipo, también sin placa dedicada (Unreal Engine, GTA V Legacy y Rocket League).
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

- [Arquitectura](docs/ARQUITECTURA.md)
- [Diagnóstico del escáner anterior](docs/DIAGNOSTICO.md)
- [Plan y estado por fases](docs/PLAN.md)

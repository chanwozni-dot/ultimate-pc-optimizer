Modo Potato para Fortnite: FPS medidos en partidas reales y cuatro capas seguras para subirlos.

Resultados medidos en este equipo (Ryzen 7 5800XT, Radeon RX 6700, 1080p 60 Hz), con los FPS que Fortnite anota en su propio registro al terminar cada partida:

| Configuración | FPS medios | Tirones por minuto |
|---|---|---|
| Ajustes originales (28 y 29/12, 5 partidas) | 100,8 a 119,8 | 0,2 a 14,7 |
| Modo Potato con tope de 60 FPS (30/12 00:48) | 54,4 | 14,1 |
| Gráficos al mínimo, sin tope de FPS (30/12 01:07 y 01:13) | 192,9 y 170,4 | 0,2 y 0,5 |

- Con los gráficos al mínimo y sin tope de FPS se llegó a casi el doble (entre +60 % y +90 %). No se llegó a triplicar: con estos ajustes el techo lo marca el procesador y el antialiasing TSR, que Fortnite sigue aplicando aunque la calidad esté en 0.
- Los números son de partidas distintas (duración y zona diferentes), así que sirven como referencia, no como prueba exacta de laboratorio.
- El registro muestra que el tope de 60 FPS funcionó de verdad: la partida con ese límite dio 54,4 FPS medios.

Nuevo en la aplicación:
- Tarjeta «Tus FPS reales en Fortnite» en Modo Potato: lee el registro de Fortnite y muestra los FPS medios, fotogramas y tirones por minuto de cada partida reciente. No toca el juego.

Capas del modo Potato (un solo botón aplica y restaura todo):
- Sin tope de FPS en el juego: el juego usa todo lo que da el equipo, con resolución dinámica activada. Los menús siguen limitados a 60.
- GameUserSettings.ini al mínimo: resolución 3D al 50 %, sin sombras, reflejos, iluminación global, efectos, vegetación, texturas altas ni antialiasing; sincronización vertical fuera; baja latencia activada. Solo cambia valores que el propio Fortnite guarda y conserva el resto del archivo.
- Engine.ini: crea o amplía el archivo del motor en tu usuario y guarda copia exacta. Añade 13 ajustes extra (bloom, niebla, reflejos, sombras virtuales, espera entre CPU y GPU, memoria de texturas limitada a VRAM…). El registro del juego confirma que Fortnite lee el Engine.ini; el antialiasing del motor lo vuelve a fijar el juego, así que esa clave puede no tener efecto.
- Ajustes de Windows solo para Fortnite y solo en tu usuario: optimizaciones de pantalla completa desactivadas, gráfica de alto rendimiento forzada y presentación moderna. Se guarda cada valor original y se restaura.
- Prioridad alta del proceso de Fortnite cada 5 segundos mientras el modo está activo; al restaurar vuelve a normal.
- Fortnite debe estar cerrado para aplicar o restaurar. No se tocan ejecutables, archivos de la instalación, anticheat ni archivos del sistema.

La mejora depende del equipo y de la partida. En un monitor de 60 Hz se ven como máximo 60 imágenes por segundo, aunque el contador marque más. Las capas de Engine.ini y de Windows todavía no se midieron en una partida real con este modo; las pruebas automáticas cubren aplicar, copiar y restaurar. El instalador no tiene firma digital, así que SmartScreen puede mostrar un aviso.

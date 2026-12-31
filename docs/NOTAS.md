Duplicar FPS: un botón que convierte 30 FPS en 60.

Nuevo en la versión 0.8.0:
- Página nueva «Duplicar FPS»: eliges la ventana del juego, pulsas «DUPLICAR FPS» y la aplicación lanza Upo.FrameGen.exe, un proceso externo que captura esa ventana e interpola fotogramas. Si el juego da 30 FPS, en pantalla se ven 60. Con el botón otra vez (o Ctrl + Alt + F12) se detiene.
- Funciona con cualquier ventana en «Ventana sin bordes» o en ventana: juegos, vídeos o emuladores. Fortnite aparece primero en la lista si está abierto y la página avisa si su configuración está en pantalla completa exclusiva (FullscreenMode=0), donde la superposición no se puede mostrar; hay que cambiarlo a «Ventana sin bordes» en Ajustes del juego o aplicar el Modo Potato extremo, que ya lo deja así.
- Cómo duplica: Windows Graphics Capture copia cada fotograma real de la ventana (el mismo mecanismo externo de OBS o de la barra de juegos; no inyecta código, no abre el proceso del juego ni toca su memoria, así que es compatible con Easy Anti-Cheat). En Direct3D 11 se estima el movimiento entre dos fotogramas consecutivos por bloques (búsqueda gruesa a 1/4 de resolución, refinado a resolución completa y suavizado), y entre ambos se dibuja un intermedio en el instante t compensando ese movimiento. La ventana superpuesta muestra la secuencia A, intermedio, B, intermedio, C… sincronizada al refresco de la pantalla, y repite el último fotograma si el juego se retrasa.
- La ventana superpuesta es transparente a los clics y al foco (el ratón y el teclado siguen yendo al juego), no aparece en la barra de tareas, se coloca sobre el área visible del juego y se oculta en cuanto el juego deja de estar en primer plano; la captura sigue viva y se reanuda al volver. Si se cierra el juego, se cierra la aplicación o se pulsa Ctrl + Alt + F12, el proceso se detiene solo.
- La página muestra en vivo los FPS reales del juego, los FPS que se están mostrando en pantalla, la resolución capturada y cuántos fotogramas interpuestos lleva la sesión.

Qué esperar y límites:
- Solo inserta fotogramas cuando el juego va más lento que la pantalla (por ejemplo 30 FPS en 60 Hz: un intermedio por par). Si el juego ya va a 60 FPS o más, los fotogramas se muestran tal cual, sin interpolar.
- Los intermedios son estimaciones: alrededor de objetos que se mueven mucho o aparecen de golpe puede haber pequeños artefactos, y el movimiento se nota algo más suave que un fotograma real. En pantalla completa exclusiva no se ve la superposición; si el juego deja de estar en primer plano (alt-tab), se oculta hasta volver.
- Suma entre 16 y 33 ms de retraso (un refresco de pantalla) y algo de uso de GPU y de vídeo. No aumenta los FPS que el juego calcula por segundo: solo lo que se ve en pantalla.
- En Windows 10 la barra de captura amarilla puede quedar alrededor de la ventana capturada; en Windows 11 no se muestra si el sistema lo permite.

Pruebas y verificación:
- Pruebas automáticas: opciones de línea de comandos, máquina de estados del emparejado (30→60 con intermedios en orden, tres intermedios a cuartos, repetición y saltos), fórmula de intermedios según refresco y captura, y tres pruebas de GPU sobre el rasterizador de software WARP: fotograma estático idéntico en el punto medio, cuadrado en movimiento interpolado en su centro exacto (±1 px) y copia/escalado con cambio de tamaño.
- Prueba real en el equipo de desarrollo: ventana de prueba de 578×439 en primer plano, 40 FPS de origen → 60 FPS en pantalla, más de 100 fotogramas interpuestos en 5 segundos, con el ejecutable publicado.
- No se ha probado en Fortnite ni en una GPU AMD/NVIDIA reales: la captura, la superposición sobre un juego en DirectX 12 y el rendimiento en partida no están medidos. Falta confirmar en la Radeon RX 6700 del equipo que a 1080p se mantienen los 60 Hz con el interpolador a plena carga.
- El instalador no tiene firma digital, así que SmartScreen puede mostrar un aviso.

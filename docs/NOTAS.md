Modo Potato extremo para Fortnite: 1280×720, resolución 3D al 33 %, mallas Low y tope de 60 FPS para equipos muy flojos.

Nuevo en la versión 0.7.0:
- Perfil «Potato extremo» en la página Modo Potato: una casilla cambia el botón a «APLICAR POTATO EXTREMO» y la lista de cambios muestra exactamente lo que se va a escribir. El modo Potato normal no cambia: sigue sin tocar la resolución de la pantalla, con la resolución 3D al 50 %, sin tope de FPS.
- Pensado para equipos de gama muy baja que necesitan 60 FPS mínimos: baja la resolución de salida del juego a 1280×720, la resolución 3D al 33 %, las mallas al mínimo y pone el tope en 60 FPS como objetivo de la resolución dinámica.
- La casilla se desactiva mientras el modo está aplicado; al restaurar se vuelve a la configuración original y después se puede aplicar el otro perfil. Si se cambia de perfil desde el código, primero se restaura el original para no dejar claves del perfil anterior.

Qué añade el perfil extremo sobre el modo Potato normal (53 valores en GameUserSettings.ini y 57 ajustes en Engine.ini, frente a 33 y 13):

GameUserSettings.ini:
- Resolución de salida 1280×720 con las ocho claves que guarda el juego: ResolutionSizeX/Y, LastUserConfirmedResolutionSizeX/Y, DesiredScreenWidth/Height y LastUserConfirmedDesiredScreenWidth/Height. Solo afecta al juego; la resolución de Windows no se toca.
- Pantalla completa exclusiva: FullscreenMode=0, LastConfirmedFullscreenMode=0, PreferredFullscreenMode=0.
- Resolución 3D al 33 %: sg.ResolutionQuality=33, PotentiallyUpscaledResolutionQuality=33 y NeverUpscaledResolutionQuality=33.
- Tope de 60 FPS (FrameRateLimit=60) para que la resolución dinámica tenga objetivo; los menús siguen limitados a 60.
- Mallas Low de Performance Mode en su propia sección: [PerformanceMode] MeshQuality=0.
- Claves nuevas del juego: bSmoothFrameRate=False, bDisableMouseAcceleration=True, bUseGPUCrashDebugging=False, bUseHDRDisplayOutput=False, CosmeticStreamingEnabled=CodeSet_Disabled, DisplayGamma=2.2 y latencia baja bLatencyTweak1=True con LatencyTweak2=2 (NVIDIA Reflex On + Boost).
- Todo lo demás del modo Potato normal: sin sombras, reflejos, iluminación global, efectos, vegetación, texturas altas ni antialiasing; VSync fuera; resolución dinámica activada; ahorro de energía con el foco perdido; sin descargar mips de alta resolución.

Engine.ini ([SystemSettings], 44 claves extra):
- Pasto y follaje: grass.DensityScale=0, grass.Enable=0, grass.MaxInstancesPerComponent=0, grass.MaxAsyncTasks=0, grass.DiscardDataOnLoad=true, grass.CullDistanceScale=0.25, foliage.DensityScale=0, foliage.CullDistanceScale=0.25, foliage.DitheredLOD=0, foliage.CullAll=1.
- Distancia y nivel de detalle: r.ViewDistanceScale=0.5, r.StaticMeshLODDistanceScale=2, r.SkeletalMeshLODBias=2, r.DetailMode=0, r.MaterialQualityLevel=0.
- Sombras, oclusión y luz: r.ShadowQuality=0, r.Shadow.MaxResolution=1, r.Shadow.DistanceScale=0.01, r.Shadow.PerObject=0, r.Shadow.CSM.MaxCascades=1, r.DistanceFieldShadowing=0, r.DistanceFieldAO=0, r.ContactShadows=0, r.AmbientOcclusionLevels=0, r.LightFunctionQuality=0, r.HZBOcclusion=0, r.Fog=0, r.VolumetricCloud=0.
- Postproceso y partículas: r.EyeAdaptationQuality=0, r.Tonemapper.Quality=0, r.Tonemapper.GrainQuantization=0, r.RefractionQuality=0, r.MaxAnisotropy=0, r.EmitterSpawnRateScale=0, FX.MaxCPUParticlesPerEmitter=0, r.RenderTargetPoolMin=400.
- Texturas y streaming: r.Streaming.MipBias=2, r.Streaming.PoolSize=512.
- Por si se juega en DirectX 12: r.SSGI.Enable=0, r.Nanite=0, r.Nanite.ProjectEnabled=0, r.RayTracing=0, r.Lumen.DiffuseIndirect.Allow=0, r.Lumen.Reflections.Allow=0.

Cómo funciona y qué esperar:
- El botón aplica todas las capas juntas y Restaurar devuelve los archivos originales, quita el Engine.ini si lo creó el modo, deshace los ajustes de Windows y devuelve el juego a prioridad normal. Fortnite debe estar cerrado para aplicar o restaurar. No se tocan ejecutables, archivos de la instalación, anticheat ni archivos del sistema.
- Para que el modo se note, Fortnite debe estar en Rendering Mode = Performance; la aplicación no cambia el Rendering Mode por ti. [PerformanceMode] MeshQuality=0 es la opción «Mallas: Low» de ese modo.
- Lo de Engine.ini, y las claves de latencia o de cosméticos, es mejor esfuerzo: Fortnite aplica su propia escalabilidad al arrancar y su build retail ignora muchas claves escritas por el usuario. Si una versión del juego ignora una clave, no rompe nada; la forma de saberlo es jugar una partida y comparar los FPS medios y los tirones por minuto en la tarjeta «Tus FPS reales en Fortnite».
- En un equipo potente el perfil extremo se nota al revés: baja la resolución y limita a 60 FPS a propósito. Úsalo solo si el equipo no llega a 60 FPS con el modo Potato normal.
- Las pruebas automáticas cubren aplicar, cambiar de perfil, copiar y restaurar (53 valores del juego, 57 de Engine.ini, sección [PerformanceMode] incluida); no miden FPS reales en un equipo de gama baja. Como en el modo normal, ningún ajuste garantiza 60 FPS: si con todo al mínimo no llega, el límite es la CPU, la RAM o el disco.
- El instalador no tiene firma digital, así que SmartScreen puede mostrar un aviso.

# Diagnóstico: por qué el escáner se quedaba en unos 350 datos

## Cómo funcionaba

22 módulos leían propiedades **escritas a mano** en el código. El catálogo tenía 5 proveedores de optimizaciones que evaluaban esos datos de uno en uno.

| Causa | Dónde | Efecto |
|---|---|---|
| Sin descubrimiento | `Modules/*.cs` | Solo se leían unas 40 clases y claves elegidas de antemano. Este Windows expone más de 1.800 fuentes |
| Listas reducidas a un recuento | Servicios, tareas, controladores, aplicaciones de Store | «302 servicios» era un solo dato |
| Lista recortada | Procesos | Solo los 12 con más memoria |
| Datos descartados tras leerlos | Eventos | Se contaban los cierres, pero no qué aplicación ni qué módulo fallaba |
| Pocos generadores | `Catalog.CreateDefault` | Efectos, energía, Modo de juego, GPU por juego y programas de inicio. Casi todos ya estaban bien en este equipo |
| Sin correlación | Todo el motor | Ningún resultado combinaba dos fuentes |
| Fuera de alcance | — | Inicio de Store, tareas de terceros, tipo de inicio de servicios, configuración alterada por otros programas |

No había un máximo global de datos. El límite era el propio diseño: **solo se encontraba lo que alguien había escrito antes**.

## Qué se cambió

- **Descubrimiento dinámico** (`Discovery/`): enumera clases WMI/CIM de 11 espacios de nombres, contadores, 51 áreas del Registro, parámetros de energía, canales de eventos, proveedores ETW y tareas. Cada fuente registra estado, propiedades, instancias, tiempo, cobertura y errores.
- **Motor de reglas** (`Rules/`): cada regla declara fuentes y condición. El resultado puede ser «se cumple», «no se cumple», «faltan datos», «no aplica» o «error».
- **Correlaciones**: por ejemplo, juegos × disco × espacio libre, apagados × pantallazos × errores de hardware, o servicios × memoria del proceso.
- **Tres niveles**. Los resultados rápidos aparecen primero y la parte profunda continúa en segundo plano.

## Resultado medido

Mismo equipo (Windows 11 Pro, Ryzen 7 5800XT, 16 GB, sin administrador), 22 de diciembre de 2026. Las cifras varían algo entre ejecuciones.

| | Antes | Rápido | Profunda | Especializada |
|---|---:|---:|---:|---:|
| Tiempo | 6-10 s | 7 s | 34 s | 114 s |
| Datos de los módulos | 339 | 904 | 905 | 913 |
| Fuentes descubiertas | — | — | 2.061 | 2.061 |
| Fuentes analizadas | — | — | 1.342 | 1.385 |
| Datos únicos descubiertos | — | — | 114.445 | 286.835 |
| Reglas evaluadas | — | 67 | 69 | 69 |
| Optimizaciones evaluadas | — | 80 | 80 | 80 |
| Optimizaciones validadas | 3 | 17 | 17 | 17 |

Desde la versión 0.2 también se leen archivos de controladores y del sistema, bibliotecas cargadas, paquetes de Windows y recuentos de eventos de 30 días.

## Límites que se mantienen a propósito

- No se lee todo el Registro ni las clases que pueden reparar programas (`Win32_Product`, `MSIProv`) o recorrer el disco.
- Tope por fuente de 200.000 datos en la profunda y 1.000.000 en la especializada, y de 3.000.000 en total. No se escribe si quedan menos de 1 GB libres. Al alcanzarlo, la fuente figura como «Analizada en parte» o «Sin respuesta a tiempo».
- Cuentas de usuario, conexiones activas y sitios visitados no se consultan.
- Más datos no significa más optimizaciones. La mayoría son inventario; solo una parte alimenta reglas.

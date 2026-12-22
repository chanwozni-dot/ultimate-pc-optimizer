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
| Tiempo | 6-10 s | 7 s | 25 s | 91 s |
| Datos de los módulos | 339 | 904 | 904 | 910 |
| Fuentes descubiertas | — | — | 1.898 | 1.904 |
| Fuentes analizadas | — | — | 1.199 | 1.232 |
| Datos únicos descubiertos | — | — | 104.120 | 206.372 |
| Reglas evaluadas | — | 67 | 67 | 67 |
| Optimizaciones evaluadas | — | 80 | 80 | 80 |
| Optimizaciones validadas | 3 | 17 | 17 | 17 |

La auditoría especializada se midió antes de excluir seis clases con direcciones de red, así que hoy dará algo menos.

## Límites que se mantienen a propósito

- No se lee todo el Registro ni las clases que pueden reparar programas (`Win32_Product`, `MSIProv`) o recorrer el disco.
- Tope de 60.000 datos y 25 s por fuente (200.000 y 75 s en el especializado). Al alcanzarlo, la fuente figura como «Analizada en parte» o «Sin respuesta a tiempo».
- Cuentas de usuario, conexiones activas y sitios visitados no se consultan.
- Más datos no significa más optimizaciones. La mayoría son inventario; solo una parte alimenta reglas.

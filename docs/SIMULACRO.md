# Cómo se calcula el simulacro

No ejecuta el juego. Compara componentes con los requisitos y parte de mediciones publicadas por terceros.

| Dato | Valor | Fuente |
|---|---|---|
| Requisitos mínimos | 12 GB de RAM, GTX 1060 6 GB, RX 580 8 GB o Arc A380, SSD | [Steam](https://store.steampowered.com/app/1091500/), 22/12/2026 |
| Vega 7, 1080p, Bajo | 18 FPS | [Technical City](https://technical.city/en/gpu/Radeon-Vega-7) |
| Radeon 760M, 1080p, Bajo | 30 FPS | [Technical City](https://technical.city/en/gpu/Radeon-760M) |
| Dos módulos frente a uno | +82 % a 1080p, +74 % a 720p | [Tom's Hardware, 5700G](https://www.tomshardware.com/reviews/amd-ryzen-7-5700g-review/3) |
| FSR en este juego | +37 % | [The FPS Review, 8600G](https://www.thefpsreview.com/2024/02/19/amd-ryzen-8700g-8600g-apu-gaming-performance-in-17-games-vs-5700g/4) |

El tiempo por fotograma se separa en una parte fija y otra proporcional a los píxeles. Las dos se ajustan con el dato de FSR, suponiendo que Calidad dibuja 4/9 de los píxeles.

## Límites

- Se supone que las cifras de partida usan doble canal. La fuente no lo detalla.
- El ajuste usa una sola medición y se aplica a gráficos distintos. Los resultados a 720p son orientativos.
- Son medias. No incluyen los tirones por falta de RAM.
- Vega 11 no tiene una medición fiable, así que no se estiman FPS.
- Ninguna solución promete FPS. La importancia es un criterio propio.

---
description: Arranca el ciclo de mejora iterativa del Loop1.md despachando el agente loop-monitor.
argument-hint: "[periodo, p.ej. 1m | 5m | 1h]"
---

Despacha el agente `loop-monitor` (subagent_type: loop-monitor) para conducir el ciclo de mejora iterativa sobre la carpeta `Y:\GxBrain\V3.1\Loop`.

Periodo del loop: `$ARGUMENTS` (si viene vacío, el agente lo preguntará).

Archivos del loop:
- `Y:\GxBrain\V3.1\Loop\Loop1.md` — documento que el monitor reformula (es su dueño).
- `Y:\GxBrain\V3.1\Loop\Loop2.md` — observaciones del analista (el monitor solo lo lee).
- `Y:\GxBrain\V3.1\Loop\cambios.md` — versión / testigo del turno (ya debe existir).

El agente debe:
1. Tomar el periodo de `$ARGUMENTS`; si está vacío, preguntarlo.
2. Verificar que `cambios.md` ya exista (nunca crearlo); si no existe, detenerse y avisar.
3. Crear el cron recurrente del loop y ejecutar una iteración ahora.
4. En cada vuelta: despachar al `loop-analista`, leer sus objeciones en `Loop2.md`, y o bien reformular `Loop1.md` subiendo la versión en `cambios.md`, o bien sellar `ACCEPTED` y detener el loop si no quedan objeciones.

Sigue el protocolo definido en el agente `loop-monitor`.

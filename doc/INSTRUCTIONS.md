# GxBrain — Instrucciones de Instalacion y Verificacion

Ultima actualizacion: 2026-08-03 — Fix: PlanPreValidator con comentarios GeneXus

---

## 1. Recompilar el Plugin

El archivo modificado es `Plugins/src/shared/GxBrain.Core/Validation/PlanPreValidator.cs`.

### Build con el script del proyecto (recomendado)

```powershell
cd Plugins
.\Build-GxBrain.ps1                 # Debug (incrementa build number, compila, copia a DEPLOY)
```

El script compila `GxBrain.Nexus.Plugin.csproj` (que incluye GxBrain.Core como dependencia) y copia todos los DLLs a `Plugins/DEPLOY/GxBrain/`.

### Opcion — Deploy desde DEPLOY

Una vez compilado, copiar desde `Plugins/DEPLOY/GxBrain/` a la carpeta de plugins de GeneXus (ajustar ruta segun instalacion):

```
C:\GeneXus\18U14\Packages\GxBrain\
```

> **Nota:** Cerrar GeneXus antes de copiar los DLLs. El IDE bloquea los archivos en uso.

---

## 2. Checklist de Verificacion

### 2.1 Verificacion de compilacion

- [ ] `GxBrain.Core.dll` compila sin errores ni warnings
- [ ] El DLL nuevo tiene timestamp posterior a la modificacion
- [ ] GeneXus arranca sin errores de carga de plugin

### 2.2 Smoke test — Plan sin comentarios (regresion)

1. Abrir GeneXus con la KB de prueba (`D:\Trabajo\Fuentes\GX\18\U14\perueba2`)
2. En el chat de GxBrain, enviar:
   ```
   modifica P_Utilidad para que redondee el precio final a 2 decimales
   ```
3. Verificar que el plan se valida y se puede aplicar sin errores
4. ✅ **Esperado:** El plan funciona igual que antes del fix

### 2.3 Prueba del fix — Plan CON comentarios en espanol

1. En el chat de GxBrain, enviar:
   ```
   agrega comentarios explicativos al source de P_Utilidad, en español,
   explicando cada paso del cálculo. No cambies la lógica, solo agregá comentarios.
   ```
2. El LLM generara un plan con `set_part_content` que incluya comentarios como:
   ```
   /* Calcula el precio final (con ganancia incluida) */
   /* Valida que el precio base sea válido (mayor a cero) */
   ```
3. ✅ **Esperado:** El plan es ACEPTADO por `validate_plan` (antes del fix era rechazado con: _"La funcion/procedimiento 'final' no existe en la KB"_)
4. Aplicar el plan con `apply_plan`
5. Abrir `P_Utilidad` en GeneXus y verificar que los comentarios se guardaron correctamente

### 2.4 Prueba de falso positivo — Palabras que NO deben confundirse

Enviar un plan que contenga comentarios con parentesis en espanol:
```
/* El resultado final (precio con ganancia) se devuelve en &oPrecioFinal */
/* Si el valor es inválido (negativo o cero), se retorna 0 */
```

✅ **Esperado:** El plan se valida correctamente. Las palabras `final` e `inválido` NO son interpretadas como funciones.

### 2.5 Prueba de comentarios multi-linea

Verificar que `/* ... */` multi-linea funciona:
```
/*
 * Calcula el precio final (aplicando ganancia).
 * Recibe: precio base, porcentaje.
 * Devuelve: precio final (con ganancia).
 */
```

✅ **Esperado:** El plan se valida sin falsos positivos.

---

## 3. Rollback

Si el fix causa problemas, revertir:

```powershell
# Restaurar desde el commit anterior y recompilar:
git checkout HEAD~1 -- Plugins/src/shared/GxBrain.Core/Validation/PlanPreValidator.cs
cd Plugins
.\Build-GxBrain.ps1
```

---

## 4. Archivos Modificados

| Archivo | Cambio |
|---------|--------|
| `Plugins/src/shared/GxBrain.Core/Validation/PlanPreValidator.cs` | +2 campos regex (`BlockCommentRx`, `LineCommentRx`), +metodo `StripComments()`, +1 linea en `CheckCodeReferences` |

## 5. Resultado Esperado del Log

Antes del fix, el log mostraba:
```
[WARN] PlanPreValidator: 3 error(es) bloqueante(s) antes del DryRun.
[set_part_content] La función/procedimiento 'final' no existe en la KB.
[set_part_content] La función/procedimiento 'válido' no existe en la KB.
```

Despues del fix, el mismo plan debe mostrar:
```
[INFO] PlanPreValidator → Nms (blocking=False, stripped=0)
```

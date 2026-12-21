# GxBrain — Instrucciones de Instalacion y Verificacion

Ultima actualizacion: 2026-08-05 — Fix: Persistencia de LastNotifiedVersion (aviso repetido en Welcome)

---

## Bug: Aviso de actualizacion repetido en cada arranque

**Sintoma:** El aviso _"Hay una actualizacion de GxBrain (X.Y.Z)"_ aparecia en la pantalla Welcome en cada arranque del plugin, incluso cuando la release de GitHub ya habia sido notificada previamente.

**Causa raiz:** El campo `LastNotifiedVersion` no se persistia en la base de datos (tabla `gb.GxBrain_Settings`). El `GitHubNoticesChecker` comparaba contra un valor siempre `null`, por lo que cada arranque detectaba la release como "nueva".

**Fix:** Se agrego persistencia del campo `LastNotifiedVersion` en la BD y logica condicional para solo notificar si la release de GitHub es mas nueva que la ultima version ya notificada.

### Archivos modificados:

| Archivo | Cambio |
|---------|--------|
| `Plugins/src/shared/GxBrain.Core/Models/GxBrainSettings.cs` | +3 lineas: nuevo campo `LastNotifiedVersion` |
| `Plugins/src/shared/GxBrain.Memory/SqlServer/SettingsRepository.cs` | +3 lineas: `ReadKey` en Load (L68) + `UpsertKey` condicional en Save (L115-116) |
| `Plugins/src/nexus/GxBrain.Nexus.Plugin/Notices/GitHubNoticesChecker.cs` | Cambio de firma `CheckReleaseAsync` (+params), logica condicional: solo notifica si `releaseVersion > lastNotified` (L126-141) |

---

## 1. Recompilar el Plugin

### Build con el script del proyecto (recomendado)

```powershell
cd Plugins
.\Build-GxBrain.ps1                 # Debug (incrementa build number, compila, copia a DEPLOY)
```

El script compila `GxBrain.Nexus.Plugin.csproj` (que incluye GxBrain.Core y GxBrain.Memory como dependencias) y copia todos los DLLs a `Plugins/DEPLOY/GxBrain/`.

### Opcion — Deploy desde DEPLOY

Una vez compilado, copiar desde `Plugins/DEPLOY/GxBrain/` a la carpeta de plugins de GeneXus (ajustar ruta segun instalacion):

```
C:\GeneXus\18U14\Packages\GxBrain\
```

> **Nota:** Cerrar GeneXus antes de copiar los DLLs. El IDE bloquea los archivos en uso.

---

## 2. Checklist de Verificacion

### 2.1 Verificacion de compilacion

- [ ] `GxBrain.Core.dll`, `GxBrain.Memory.dll` y `GxBrain.Nexus.Plugin.dll` compilan sin errores ni warnings
- [ ] Los DLLs nuevos tienen timestamp posterior a la modificacion
- [ ] GeneXus arranca sin errores de carga de plugin

### 2.2 Prueba principal — Primer arranque CON release nueva en GitHub

**Precondicion:** La tabla `gb.GxBrain_Settings` NO debe tener una fila con key `last_notified_version` para la KB de prueba. Si existe de una ejecucion anterior, eliminarla:

```sql
DELETE FROM gb.GxBrain_Settings WHERE [Key] = 'last_notified_version';
```

Luego:

1. Abrir GeneXus con la KB de prueba
2. Ir a la pantalla Welcome del plugin (o esperar a que aparezca al iniciar)
3. ✅ **Esperado:** Si existe en GitHub una release con version mayor a la del DLL instalado, debe aparecer el aviso: _"Hay una actualizacion de GxBrain (X.Y.Z)"_
4. Verificar en BD que se persistio la version notificada:

```sql
SELECT Scope, [Key], Value, UpdatedAt
FROM gb.GxBrain_Settings
WHERE [Key] = 'last_notified_version';
```

- ✅ **Esperado:** La consulta retorna 1 fila con `Value` igual al `tag_name` de la release mas reciente en GitHub.

### 2.3 Prueba principal — Segundo arranque (sin nueva release)

1. Cerrar GeneXus completamente
2. Volver a abrir GeneXus con la misma KB de prueba
3. Ir a la pantalla Welcome del plugin
4. ✅ **Esperado:** NO debe aparecer el aviso _"Hay una actualizacion de GxBrain"_, porque `last_notified_version` ya es igual (o mayor) que la release actual de GitHub.

### 2.4 Prueba de regression — Aviso de videos nuevos

1. Verificar el estado actual de `video_count` en BD:

```sql
SELECT Scope, [Key], Value
FROM gb.GxBrain_Settings
WHERE [Key] = 'video_count';
```

2. Anotar el valor actual (ej: `5`)
3. Ejecutar `UPDATE` para simular un count anterior menor:

```sql
UPDATE gb.GxBrain_Settings
SET Value = '3'
WHERE [Key] = 'video_count';
```

4. Cerrar y reabrir GeneXus
5. ✅ **Esperado:** Debe aparecer el aviso _"Hay un nuevo video publicado"_ (porque `5 > 3` en el README de GitHub)
6. ✅ **Esperado:** `video_count` en BD se actualiza automaticamente al valor real (vuelve a `5` o el count actual en el README)

### 2.5 Prueba de resiliencia — Sin conexion a Internet

1. Desconectar la maquina de Internet (deshabilitar adaptador de red o WiFi)
2. Abrir GeneXus con la KB de prueba
3. ✅ **Esperado:** El plugin arranca normalmente, sin errores visibles ni dialogos de excepcion
4. ✅ **Esperado:** No aparece ningun aviso de actualizacion ni de videos
5. Verificar el log: debe contener entradas `[WARN] [GitHubNoticesChecker]` con detalles del fallo de red (pero nunca `[ERROR]` ni stack traces visibles al usuario)

### 2.6 Prueba de edge case — Release de GitHub inalcanzable (404)

Si el repo `ramunozp/GxBrain` aun no tiene releases publicados, el endpoint `/releases/latest` retorna 404:

1. Arrancar GeneXus con la KB de prueba
2. ✅ **Esperado:** No aparece el aviso de actualizacion
3. Verificar el log: debe contener `[WARN] [GitHubNoticesChecker] /releases/latest respondio 404`

---

## 3. Verificacion en Base de Datos

Consulta para inspeccionar el estado del fix en BD:

```sql
-- Ver todas las keys relacionadas con notificaciones
SELECT Scope, [Key], Value, UpdatedAt
FROM gb.GxBrain_Settings
WHERE [Key] IN ('last_notified_version', 'video_count')
ORDER BY [Key];
```

**Valores esperados tras una ejecucion exitosa:**
- `last_notified_version`: version string (ej: `3.1.0`) — la ultima release notificada
- `video_count`: entero — cantidad de links de YouTube en la seccion "## Videos" del README
- `UpdatedAt`: timestamp UTC del ultimo guardado

---

## 4. Rollback

Si el fix causa problemas, revertir:

```powershell
git checkout HEAD~1 -- Plugins/src/shared/GxBrain.Core/Models/GxBrainSettings.cs
git checkout HEAD~1 -- Plugins/src/shared/GxBrain.Memory/SqlServer/SettingsRepository.cs
git checkout HEAD~1 -- Plugins/src/nexus/GxBrain.Nexus.Plugin/Notices/GitHubNoticesChecker.cs
cd Plugins
.\Build-GxBrain.ps1
```

---

## 5. Resultado Esperado del Log

**Antes del fix**, cada arranque mostraba el aviso aunque ya se hubiera notificado. El log no contenia referencias a `last_notified_version`.

**Despues del fix**, el log debe mostrar:

```
[INFO] [SettingsRepository] Settings cargados para KB='...'.
[INFO] [SettingsRepository] Settings guardados para KB='...'.
```

En el segundo arranque (sin nueva release), el `CheckReleaseAsync` no emite aviso porque `releaseVersion > lastNotified` es `false`, y no se invoca `onSettingsChanged`.

---

---

> **Nota:** Las secciones a continuacion corresponden a fixes anteriores documentados.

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

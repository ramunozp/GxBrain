<!-- skill -->
# Parm — Skill de Acción

## Triggers
Activar cuando el usuario pide:
- "define los parámetros de este Procedure"
- "agrega parm() a..."
- "el Procedure necesita recibir X y retornar Y"
- "convierte los parámetros a formato multilínea"
- "agrega el parm con in/out a..."
- "este Procedure necesita parámetros de entrada y salida"

## RAG de referencia
Leer antes de actuar: `knowledge/rag/genexus-parm-rag.md`

## Secuencia de herramientas

### Caso: Definir parm() en un Procedure nuevo o existente
1. `check_object_exists` (objectName, objectType: "Procedure") → verificar existencia
2. `get_rules_part` (objectName, objectType: "Procedure") → leer si ya existe un parm()
3. Si no existe parm(): construir el bloque multilínea según standard
4. `set_part_content` (objectName, objectType: "Procedure", partName: "RulesPart", content) → escribir parm() completo
   - Si ya había otras rules: incluirlas en el nuevo contenido (no borrar)

### Caso: Agregar parm() como regla adicional (sin borrar rules existentes)
1. `check_object_exists` (objectName, objectType: "Procedure")
2. `get_rules_part` → leer rules actuales
3. `add_rule` (objectName, objectType: "Procedure", rule) → agrega SIN borrar existentes
   - Usar solo si parm() es la ÚNICA rule a agregar y no hay conflicto

## Formato obligatorio del parm()
```
parm(
    in: &pNombre,      // descripción
    out: &oResultado   // descripción
    );
```
- Un parámetro por línea con tab
- Dirección explícita: `in:` / `out:` / `inout:`
- Prefijos convencionales: `&p` (in), `&o` (out), `&io` (inout)
- Solo dirección y nombre. El tipo NO va en `parm()`: se declara en la variable (`add_variable`) antes de usarla en `parm()`
- `);` en línea propia
- Un solo espacio después de `in:`/`out:`/`inout:`, SIEMPRE — nunca rellenar ahí para alinear los
  nombres de variable. Lo que se alinea en columna son los comentarios (relleno después de la
  variable/tipo, no después de la dirección).

## Restricciones críticas
- `parm()` va en `partName="RulesPart"`, NO en `SourcePart` ni en events
- Formato multilínea OBLIGATORIO (no en una sola línea)
- Máximo 7 parámetros recomendado — si se necesitan más, agrupar en SDT
- `set_part_content` con `partName="RulesPart"` SOBREESCRIBE todas las rules — incluir el parm() y las rules existentes

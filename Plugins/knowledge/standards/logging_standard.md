# Logging Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-logging-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | Los logs deben usar niveles de severidad adecuados | WARNING | Debug para desarrollo, Error para fallos, Fatal solo para caidas |
| R2 | No loguear datos sensibles (passwords, tokens, API keys) | ERROR | Seguridad de la informacion |
| R3 | Los topicos deben tener formato estructurado `Modulo.Componente` | WARNING | `Ventas.Factura.Calcular` no `mi log` |
| R4 | El metodo Write generico debe evitarse en favor de los especializados | WARNING | Preferir `&Log.Error()` sobre `&Log.Write()` |
| R5 | Los logs deben tener contexto suficiente para debugging | WARNING | Incluir ID de transaccion, usuario, etc. |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si se usa `&Log.Write()` sin nivel, reemplazar por `&Log.Info()` | Write sin nivel | Convertir a `&Log.Info()` |
| C2 | Si el topico no tiene formato estructurado, normalizarlo | Topico sin `Modulo.Componente` | Agregar prefijo con el nombre del objeto |

## Referencias
- Subagente: `gx-logging-expert`
- RAG relacionado: `knowledge/skill/genexus-logging.md`
- Constitution: `knowledge/constitution.md`

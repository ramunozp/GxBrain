# ExternalObject Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-externalobject-expert`
> Basado en implementaciones reales (mqtt-external-object)
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | Debe tener metodos, propiedades o eventos definidos | ERROR | Sin miembros no tiene utilidad como wrapper |
| R2 | Los tipos de datos expuestos deben ser compatibles con GeneXus | ERROR | Tipos externos deben mapearse a tipos nativos |
| R3 | Debe referenciar una libreria o SDK externo valido | WARNING | ExternalObject sin binding externo no funciona |
| R4 | La documentacion debe indicar la libreria de origen | INFO | Trazabilidad del origen del ExternalObject |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si falta referencia a libreria, marcar como incompleto | ExternalObject sin origen | Warning: especificar libreria externa |

## Referencias
- Subagente: `gx-externalobject-expert`
- Implementacion real: `genexuslabs/mqtt-external-object` (.NET + Java)
- Constitution: `knowledge/constitution.md`

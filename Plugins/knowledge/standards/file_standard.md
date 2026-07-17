# File Standard — GeneXus

> Skill de validacion tecnica para el subagente `gx-file-expert`
> Fase Red = validacion IDE | Fase Green = auto-correccion IA

---

## Rojo Red Phase (Validacion Estructural)

| # | Regla | Severidad | Descripcion |
|---|-------|-----------|-------------|
| R1 | El File Object debe tener una extension valida definida | ERROR | Extensiones permitidas: .pdf, .jpg, .png, .docx, .xlsx, .zip, .xml |
| R2 | La ruta de extraccion debe ser consistente con la estructura de la KB | WARNING | No extraer archivos fuera de los directorios de la KB |
| R3 | El empaquetado binario debe estar incluido en la definicion del objeto | ERROR | File Object sin binario asociado no tiene contenido |
| R4 | La inyeccion del archivo en la estructura de la KB debe ser correcta | ERROR | El binario debe estar correctamente referenciado desde el .xpz o la carpeta de medios |

## Verde Green Phase (Auto-Correccion Semantica)

| # | Regla de Correccion | Disparador | Accion |
|---|--------------------|------------|--------|
| C1 | Si la extension no esta en la lista de permitidas, mostrar advertencia | Extension desconocida | Loguear `Extension [ext] no esta en la whitelist` y continuar |
| C2 | Si la ruta de extraccion usa backslashes, convertir a forward slashes | `ruta\archivo.pdf` | Normalizar a `ruta/archivo.pdf` |

## Referencias
- Subagente: `gx-file-expert`
- RAG relacionado: Proximamente
- Constitution: `knowledge/constitution.md`

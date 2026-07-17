<!-- creado por RAMP -->
# Index RAG — GeneXus

## Definición
Estructura de BD que mejora velocidad de búsqueda.

## Ejemplo
```geneexus
Transaction Cliente
  Id *
  Nombre
  Email
  Index idx_nombre (Nombre)
  Index idx_email (Email)
  Index idx_compuesto (Nombre, FechaCreacion Desc)
```

## Reglas TDD clave
- Prefijo idx_ en nombres
- FK con índice
- Campos selectivos primero en compuestos
- Sin índices redundantes

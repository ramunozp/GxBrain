# WorkWith — Patron WorkWith

## Definicion
WorkWith es un patron generado automaticamente desde una Transaction. Expone operaciones CRUD automaticas.

## Estructura
```
WorkWith
├── List
│   ├── Grid (columnas de la Transaction)
│   ├── Filter (Dynamic filters)
│   └── Action Row (ver, editar, eliminar)
└── Detail
    ├── Form (campos editables)
    └── Action Bar (grabar, cancelar)
```

## Partes
- **General**: Propiedades del patron
- **List**: Configuracion del grid y filtros
- **Detail**: Configuracion del formulario

## Reglas TDD
- Transaction base debe tener PK definida
- WorkWith no tiene codigo editable (generado)
- Para customize, crear WorkWithDevices especifico

## Keywords
WorkWith, Pattern, List, Detail, Grid, Filter, Transaction, CRUD
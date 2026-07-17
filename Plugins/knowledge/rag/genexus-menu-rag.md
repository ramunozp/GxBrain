<!-- creado por RAMP -->
# Menu RAG — GeneXus

## Definición
Define las opciones de navegación de la aplicación con jerarquía y seguridad.

## Ejemplo
```geneexus
Menu Principal
  Clientes
    Listar → ClienteList
    Nuevo → ClienteDetail
  Facturación → FacturaList
  Configuración → AdminPanel (SecurityLevel=Authorization)
```

## Reglas TDD clave
- Links a objetos válidos de KB
- Permisos seguridad por rol
- Sin rutas duplicadas
- Nombres descriptivos

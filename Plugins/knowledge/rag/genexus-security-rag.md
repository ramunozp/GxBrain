<!-- creado por RAMP -->
# Security RAG — GeneXus

## Definición
Control de acceso a objetos mediante GAM y atributos de seguridad.

## Ejemplo
```geneexus
// Público
[SecurityLevel(None)]
Procedure InfoPublica

// Autenticado
[SecurityLevel(Authentication)]
Procedure DatosUsuario

// Autorizado
[SecurityLevel(Authorization)]
[SecurityPermission("WRITE_CLIENTES")]
Procedure ActualizarCliente
```

## Niveles: None → Authentication → Authorization

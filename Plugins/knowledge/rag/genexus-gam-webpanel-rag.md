<!-- creado por RAMP -->
# GAM WebPanel RAG — GeneXus

## Definición
Patrones de seguridad en WebPanel usando GeneXus Access Manager (GAM). Define autenticación, autorización y control de acceso a nivel de objeto.

## Configuración de seguridad en WebPanel

### Propiedad SecurityLevel
Tres niveles (mismos que en GAM, ver `genexus-security-rag.md`): `None`, `Authentication`, `Authorization`. No hay un cuarto valor "AuthenticationAuthorization".
```genexus
WebPanel MiPanelSeguro
    // SecurityLevel: None | Authentication | Authorization
    SecurityLevel = Authentication  // requiere usuario autenticado
```

### Propiedad SecurityPermissions (nombre de propiedad no verificado)
Permiso GAM requerido para `Authorization`. El nombre exacto de la propiedad y su forma en GeneXus 18 no están verificados: confírmalo en la KB antes de escribirlo.
```genexus
WebPanel AdminUsuarios
    SecurityLevel = Authorization
    SecurityPermissions = "ADMIN_USUARIOS"  // permiso GAM requerido
```

## Patrón de Login
```genexus
WebPanel Login
    Event Start
        If &GAMSession.IsAuthenticated()
            Transfer(HomePanel)
        EndIf
    EndEvent

    Event 'Ingresar'
        Do Case
            Case &GAMSession.Login(&Usuario, &Password)
                Transfer(HomePanel)
            Case Else
                Msg("Credenciales inválidas")
        EndCase
    EndEvent
```

## Variables GAM comunes
| Variable | Tipo | Uso |
|----------|------|-----|
| `&GAMSession` | GAMSession (ExternalObject) | Sesión actual del usuario |
| `&GAMUser` | GAMUser | Datos del usuario autenticado |
| `&GAMRepository` | GAMRepository | Acceso al repositorio de seguridad |

## Verificación de permisos en código
```genexus
If not &GAMSession.HasPermission("EDITAR_CLIENTES")
    Msg("No tiene permiso para esta operación")
    Return
EndIf
```

## Reglas clave
- WebPanels públicos: `SecurityLevel = None`
- WebPanels para usuarios autenticados: `SecurityLevel = Authentication`
- WebPanels con permisos específicos: `SecurityLevel = Authorization` + `SecurityPermissions`
- El evento `Start` es el lugar correcto para verificaciones de seguridad al iniciar el panel

## Referencias
- Skill: `knowledge/skill/genexus-gam-webpanel.md`

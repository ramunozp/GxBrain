<!-- creado por RAMP -->
# WebPanel RAG — GeneXus

## Definición
Objeto de interfaz web sin persistencia automática. Usado para dashboards, formularios y búsquedas.

## Ejemplo
```geneexus
WebPanel BuscarCliente
  Private Section
    Variables
      &filtro (Character(100))
      &resultados (Collection of ClienteDto)
  Events
    Start
      &resultados = new()
    Buscar
      Call 'BuscarClientes' receiving &filtro returning &resultados
  Web Form
    Edit &filtro 'Nombre'
    Button Buscar 'Buscar'
```

## Reglas TDD clave
- Controles en Form definidos
- Variables declaradas en Private Section
- Eventos Start, Refresh, Load
- Botones con evento asignado


---

# Eventos en GeneXus

## Definicion

Los eventos son bloques de codigo declarativo que permanecen inactivos hasta que son disparados por acciones del usuario o del sistema.

## Sintaxis general
~~~
Event <event-name>
	<event-code>
EndEvent
~~~

## Qualifiers (contexto)
- `[WEB]`: Solo en interfaz Web
- `[WIN]`: Solo en Windows GUI
- `[TEXT]`: Solo en interfaz texto
- `[BC]`: Solo como Business Component

Ejemplo con qualifier BC:
~~~
[BC]
{
	Event Start
		msg(!"[INFO] BC started", status)
	EndEvent
}
~~~

## Eventos por tipo de objeto

### WebPanel
~~~
Events
	Start      // Se ejecuta al cargar (primero)
	Load       // Despues de Start, datos listos
	Refresh    // Refresca pantalla sin perder estado
	Enter      // Procesa formulario (web)
	'<custom>' // Eventos de botones
~~~
Orden de ejecucion:
1. `Start`
2. `Refresh` → `<grid>.Refresh`
3. `Load` → `<grid>.Load` (una ejecucion por fila cargada)
4. Eventos de usuario: `Enter`, botones, control events

Control events (Web):
- `Click`: Click izquierdo
- `DblClick`: Doble click
- `IsValid`: Post-validacion
- `ControlValueChanged`: Despues de cambiar valor
- `ControlValueChanging(&arg)`: Durante cambio de valor

### Transaction
~~~
Events
	Start           // Al abrir la pantalla
	After Trn       // Despues de la transaccion
	Exit            // Al salir
	Insert/Update/Delete  // Dynamic Transaction only
~~~

### Panel (Mobile/Native)
~~~
Events
	ClientStart     // Inicializacion de variables de sesion
	Refresh         // Recarga de datos
	Back            // Navegacion hacia atras
~~~

Control events (Native):
- `Tap`: Toque corto
- `DoubleTap`: Dos toques rapidos
- `LongTap`: Toque y mantener
- `Swipe`: Deslizar
- `SwipeTop/SwipeLeft/SwipeRight/SwipeBottom`: Deslizar direccional
- `Drag`: Inicia operacion de arrastre
- `Drop(&arg)`: Recibe dato arrastrado

### Procedure
Los Procedures NO tienen eventos. Usan un bloque secuencial de codigo de arriba a abajo.

## Constraints
- Solo usar nombres de evento predefinidos segun tipo de objeto
- Qualifiers deben usar forma de bloque para eventos agrupados
- El codigo de evento NO debe usar punto y coma al final de statements
- Para eventos de `API`, NUNCA usar comandos de acceso directo a BD (`For each`, `New`, `Delete`, `Commit`, `Rollback`)
- **WebPanel y Panel NUNCA usan `New`, `Delete` ni `For each` directo contra una tabla en sus eventos**
  (GeneXus lo rechaza: `src0206: 'New' command is out of scope`). Un WebPanel no tiene `SourcePart` ni
  acceso directo a la base — solo puede LEER via variables basadas en atributo / `For each` en un
  DataProvider, o ESCRIBIR llamando a un Procedure o Business Component con `Call()`. Patron correcto:
  ~~~
  Event 'Guardar'
    Call('GuardarCliente', &nombre, &email, &oClienteId)
  EndEvent
  ~~~
  El `New`/`Delete`/`Commit` real va SIEMPRE en el Procedure/BC invocado, nunca en el WebPanel.

## Partes validas para UPDATE_SOURCE

| Valor `part` | Que actualiza | Objetos aplicables |
|-------------|---------------|-------------------|
| `"source"` | Events/Code | Procedure, WebPanel, Transaction, WebComponent, DataProvider |
| `"events"` | EventsPart | WebPanel, Transaction, WebComponent |
| `"rules"` | RulesPart | Transaction, WebPanel |
| `"conditions"` | ConditionsPart | Transaction, WebPanel |

### Reglas de contenido por part
- `part="source"` → SOLO el codigo nuevo, SIN wrappear en Event/EndEvent. Ej: `msg('hola')`
- `part="events"` → el codigo DEBE ir wrappeado en Event..EndEvent. Ej: `Event Start\n  msg('hola')\nEndEvent`
- `part="rules"` → SOLO la regla, sin wrappers. Ej: `parm(in:&x);`
- `part="conditions"` → SOLO la condicion, sin wrappers. Ej: `&x > 0;`

## Referencias
- Fuente: `genexuslabs/genexus-skills/nexa/references/common-events.md`
- Panel: `genexus-webpanel.md`



---

# Seguridad en GeneXus

## Niveles de seguridad

GeneXus provee tres niveles de seguridad integrados con GAM (GeneXus Access Manager):

```geneexus
// Acceso público - sin autenticación
[SecurityLevel(None)]
Procedure InfoPublica
  Parm(out:&mensaje);
  &mensaje = 'Información pública'

// Requiere autenticación (login)
[SecurityLevel(Authentication)]
Procedure DatosUsuario
  Parm(out:&perfil);

// Requiere autenticación + permiso específico
[SecurityLevel(Authorization)]
[SecurityPermission("WRITE_CLIENTES")]
Procedure ActualizarCliente
  Parm(in:&clienteId);
```

## Ejemplo: API con permisos

```geneexus
Procedure ClientesAPI
  [RestPath("/api/v1/clientes")]
  [Description("Gestión de clientes")]
  [SecurityPermission("READ_CLIENTES")]
  [SecurityLevel(Authorization)]

  Parm(in:&accion, in:&id, out:&resultado);

  If &accion = 'LISTAR'
    &RestCode = 200
    &resultado = &clientes.ToJson()
  Else
    If &accion = 'CREAR'
      [SecurityPermission("WRITE_CLIENTES")]
      &RestCode = 201
    EndIf
  EndIf
```

## Seguridad en Transactions

```geneexus
Transaction Factura
  Business Component = True
  Id *
  Monto (Numeric)
  Estado (Values: Pendiente, Autorizada, Rechazada)

  Rules
    Rule 'ValidarAutorizacion'
      // Solo usuarios con permiso pueden autorizar montos > 1000
      When &Monto > 1000 and &Estado = 'Autorizada'
        If not GAMUser.HasPermission('AUTORIZAR_FACTURAS')
          msg = 'No tiene permisos para autorizar montos mayores a 1000'
          stop
        EndIf
```

## Tabla de niveles de seguridad

| Nivel | Requiere login? | Requiere permiso? | Uso típico |
|-------|----------------|-------------------|------------|
| None | No | No | Páginas públicas, landing pages |
| Authentication | Sí | No | Perfil de usuario, datos personales |
| Authorization | Sí | Sí | CRUD, operaciones administrativas |

## Buenas prácticas
- API Objects requieren SecurityPermission
- Procedures con datos sensibles requieren Authorization
- No exponer endpoints internos sin autenticación
- Documentar roles y permisos por objeto
- Usar GAM para gestión centralizada de usuarios y roles

## Errores comunes
- Procedure público sin SecurityLevel → datos expuestos
- API sin SecurityPermission → cualquiera puede consumirla
- Endpoints internos sin autenticación → riesgo de seguridad
- No validar permisos en Rules → el código ejecuta sin autorización



---

# Form (Controles UI) en GeneXus

## ¿Qué son los controles de formulario?

Los controles UI son los elementos visuales que componen la interfaz de un WebPanel, Panel o WebComponent. Permiten la interacción del usuario con la aplicación.

## Controles principales

```geneexus
WebPanel FormularioCliente
  Private Section
    Variables
      &nombre (Character(100))
      &email (Character(200))
      &edad (Numeric)
      &activo (Boolean)
      &pais (Character(50))

  Events
    Start
      &pais = 'Chile'

    Accept
      If &nombre.IsEmpty()
        msg = 'Nombre es requerido'
        return
      EndIf
      Call('GuardarCliente', &nombre, &email, &edad, &activo)

  Web Form
    Table
      Edit &nombre 'Nombre Completo' size=60
      Edit &email 'Correo Electrónico' size=60
      Edit &edad 'Edad' type=Numeric size=10
      CheckBox &activo 'Cliente Activo'
      Combo &pais 'País'
        Values: Chile, Argentina, Perú, Colombia, México
      Button Accept 'Guardar'

    Grid &v_resultados
      Column &nombre header='Nombre'
      Column &email header='Email'
```

## Grid con datos dinámicos

```geneexus
WebPanel ListadoFacturas
  Private Section
    Variables
      &facturas (Collection of FacturaDto)
      &factura (FacturaDto)

  Events
    Start
      Call('ObtenerFacturas', &v_filtro, &facturas)

    Event v_grid.Load
      If &facturas.IsEmpty()
        msg = 'No hay facturas para mostrar'
      EndIf

  Web Form
    Grid v_grid, Source(&facturas)
      Column &factura.Id header='N° Factura' width=100
      Column &factura.Fecha header='Fecha' width=120
      Column &factura.Cliente header='Cliente' width=200
      Column &factura.Total header='Total' width=100 align=right
```

## Buenas prácticas
- Todo Edit debe tener variable vinculada
- Todo Button debe tener evento asignado
- Grid requiere columnas definidas con headers
- Etiquetas descriptivas en controles
- Diseño responsivo para mobile
- Agrupar controles relacionados en Tables

## Errores comunes
- Edit sin variable → no muestra ni captura datos
- Button sin evento → el usuario hace clic y no pasa nada
- Grid sin columnas → no muestra datos
- Controles sin etiqueta → confunden al usuario
- Variables sin declarar en Private Section → error de compilación
- `New(Transaccion)` / `Delete(Transaccion)` directo en un evento de WebPanel → GeneXus rechaza con
  `src0206: 'New' command is out of scope`. Solución: mover el `New`/`Delete`/`Commit` a un Procedure
  o BC nuevo y llamarlo desde el evento con `Call('NombreProcedure', ...)`.



---

# Chameleon Components en GeneXus

## ¿Qué es Chameleon?

Librería de componentes web reutilizables creada por GeneXus Labs. Usada por los generadores web de GeneXus para renderizar la UI de aplicaciones web. Construida con Stencil.js.

## Componentes por categoría

### Formularios
| Componente | Props principales | Eventos |
|-----------|------------------|---------|
| **ch-edit** | value, disabled, placeholder, readonly, type | change, input, focus, blur |
| **ch-checkbox** | checked, disabled, indeterminate | change |
| **ch-combo-box** | options, value, filterable, placeholder | change, search |
| **ch-radio-group** | options, value, orientation | change |
| **ch-switch** | checked, disabled | change |
| **ch-slider** | min, max, value, step | change, input |
| **ch-rating** | value, max, disabled | change |
| **ch-color-picker** | value, disabled | change |

### Navegación
| Componente | Props principales | Eventos |
|-----------|------------------|---------|
| **ch-sidebar** | open, position | toggle |
| **ch-tab** | tabs, activeTab | tabChange |
| **ch-tree-view** | nodes, selectable | select, expand |
| **ch-navigation-list** | items, selected | navigate |

### Layout
| Componente | Props principales | Eventos |
|-----------|------------------|---------|
| **ch-accordion** | items, multiple | toggle |
| **ch-flexible-layout** | columns, gap | layoutChange |
| **ch-layout-splitter** | orientation, initialSize | resize |

### Datos
| Componente | Props principales | Eventos |
|-----------|------------------|---------|
| **ch-gx-grid** | data, columns, pageSize | rowSelect, sort, page |
| **ch-smart-grid** | dataSource, pageSize, filterable | rowSelect, sort, filter |
| **ch-paginator** | total, pageSize, currentPage | pageChange |
| **ch-tabular-grid** | data, columns | rowSelect |

### Feedback
| Componente | Props principales | Eventos |
|-----------|------------------|---------|
| **ch-alert** | type (success, error, warning, info), closable | close |
| **ch-dialog** | open, title, closable, size | close, confirm |
| **ch-notifications** | position, duration | dismiss |
| **ch-tooltip** | content, position, trigger | show, hide |
| **ch-progress** | value, max, variant | complete |

### Otros
| Componente | Props principales | Eventos |
|-----------|------------------|---------|
| **ch-qr** | value, size | — |
| **ch-barcode-scanner** | active, interval | scan, error |
| **ch-markdown-viewer** | content, sanitize | linkClick |
| **ch-code-editor** | value, language, readonly | change |
| **ch-code-diff-editor** | original, modified, language | — |

## Uso en generación de WebPanels

Cuando el LLM genera un WebPanel, debe considerar qué componente Chameleon se usará en el render final:

| Control GeneXus | Componente Chameleon |
|----------------|---------------------|
| `Edit` normal | ch-edit |
| `Edit` tipo password | ch-edit type=password |
| `Combo` | ch-combo-box |
| `CheckBox` | ch-checkbox |
| `RadioButton` | ch-radio-group |
| `Grid` | ch-gx-grid o ch-smart-grid |
| `Tab` | ch-tab |
| `Dialog / Popup` | ch-dialog |
| `Progress Bar` | ch-progress |
| `Alert / Message` | ch-alert |
| `Sidebar` | ch-sidebar |
| `Tooltip` | ch-tooltip |
| `QR` | ch-qr |
| `Rating` | ch-rating |
| `Slider` | ch-slider |

## Referencias
- Fuente: `https://github.com/genexuslabs/chameleon-controls-library`
- Skill TDD relacionado: `skills-templates/skills/form_standard.md`



---

# Principios de Diseno Web para GeneXus

## 1. Ley de Fitts — botones accesibles

Todo boton CTA debe tener altura minima de 48px en movil.

En DSO styles:
```
.btn-primary, .btn-secondary, .btn-ghost, .btn-danger
{
  font-size: $fontSizes.body;
  padding: 16px 24px;
  // altura = font-size + padding-top + padding-bottom
  // altura = 16 + 16 + 16 = 48px
}
```

## 2. Escala tipografica estandar

Usar exclusivamente estos tokens. Prohibido font-size arbitrario.

| Token | Tamano | Uso | Class DSO |
|-------|--------|-----|-----------|
| $fontSizes.hero | 60px | Hero principal | .text-hero |
| $fontSizes.headline | 36px | Encabezado principal | .text-headline |
| $fontSizes.title | 24px | Titulo de pagina | .text-title |
| $fontSizes.title-sm | 20px | Titulo de card | .text-title-sm |
| $fontSizes.subtitle | 18px | Subtitulo | .text-subtitle |
| $fontSizes.body | 16px | Cuerpo estandar | .text-body |
| $fontSizes.body-sm | 14px | Cuerpo pequeno | .text-body-sm |
| $fontSizes.caption | 12px | Texto auxiliar | .text-caption |

## 3. WCAG — Pares de contraste verificados

Light mode:
| Texto | Fondo | Ratio | AA |
|-------|-------|-------|----|
| text-primary (#212529) | surface (#ffffff) | 16:1 | ✅ |
| text-secondary (#6c757d) | surface (#ffffff) | 5.2:1 | ✅ |
| btn-primary text (#fff) | brand-primary (#1c6ef2) | 4.54:1 | ✅ |
| text-primary (#1b2430) | surface-1 (#ffffff) | 15.8:1 | ✅ |

Dark mode:
| Texto | Fondo | Ratio | AA |
|-------|-------|-------|----|
| text-primary (#f4f7fb) | surface-1 (#16202c) | 13.2:1 | ✅ |
| brand-primary (#5a9cf8) | page-bg (#10151d) | 4.8:1 | ✅ |

⚠️ En dark mode usar brand-primary (#5a9cf8), NO (#1c6ef2) que da ratio 3.7:1.

## 4. Refactoring UI — Reglas

| Principio | Aplicacion GXML |
|-----------|----------------|
| White space | rowsStyle con espacio entre filas via padding DSO |
| Spacing system | Solo tokens $spacing (4,8,12,16,24,32,48) |
| Max 3 elementos visuales | Cada seccion maximo 3 tipos de control distintos |
| Grayscale first | Layout debe funcionar sin color. DSO agrega color despues |
| Fewer borders | Usar class="surface" con box-shadow en vez de bordes |

## 5. Bootstrap y GeneXus

GeneXus compila GXML a Bootstrap. Compatibilidad:
- <smart columnsStyle="1fr;1fr;1fr"> -> Bootstrap row + col-md-4
- class="surface" -> clase CSS sobre div de Bootstrap
- DSO tokens -> CSS custom properties que sobreescriben Bootstrap



---

# GAM + WebPanel Login

## Tipos y variables GAM

```geneexus
WebPanel Login
  Private Section
    Variables
      &email    (VarChar(100))
      &clave    (VarChar(50))
      &GAMError (GeneXus.SD.AccessManager.Error)
      &GAMSession (GeneXus.SD.AccessManager.Session)
      &GAMUser   (GeneXus.SD.AccessManager.User)
```

## Evento 'Ingresar' con GAM

```geneexus
Event 'Ingresar'
  &GAMError = GAMRepository.Login(&email, &clave)
  If &GAMError.Failed()
    msg = &GAMError.Description
    return
  EndIf

  &GAMSession = GAMRepository.GetSession()
  &GAMUser = &GAMSession.User

  If &GAMUser.HasPermission("ADMIN")
    Call(AdminDashboard)
  Else
    Call(UserDashboard)
  EndIf
EndEvent
```

## SecurityLevel en WebPanel

```geneexus
WebPanel AdminDashboard
  [SecurityLevel(Authorization)]
  [SecurityPermission("ADMIN")]

  Events
    Start
      &GAMSession = GAMRepository.GetSession()
      If not &GAMSession.User.HasPermission("ADMIN")
        msg = "Acceso denegado"
        Call(Login)
      EndIf
    EndEvent
```

## Logout

```geneexus
Event 'Salir'
  GAMRepository.Logout()
  Call(Login)
EndEvent
```

## Patron Login completo con layout DSO

```geneexus
WebPanel Login
{
  #Events
    Event Start
      Style = "Mercury"
    EndEvent

    Event 'Ingresar'
      &GAMError = GAMRepository.Login(&email, &clave)
      If &GAMError.Failed()
        msg = &GAMError.Description
        return
      EndIf
      &GAMSession = GAMRepository.GetSession()
      Call(AdminDashboard)
    EndEvent

    Event 'Registrarse'
      Call(Registro)
    EndEvent
  #End

  #Variables
    email    [ DataType = 'VarChar(100)' ]
    clave    [ DataType = 'VarChar(50)' ]
    GAMError [ DataType = 'GeneXus.SD.AccessManager.Error' ]
    GAMSession [ DataType = 'GeneXus.SD.AccessManager.Session' ]
  #End

  #Layout
    <layout>
      <view>
        <smart class="page" width="100%" height="100%"
               columnsStyle="100%" rowsStyle="100%">
          <row>
            <cell hAlign="Center" vAlign="Middle">
              <smart class="surface" width="380px"
                     columnsStyle="100%" rowsStyle="auto;auto;auto;auto;auto">
                <row><cell hAlign="Center">
                  <label caption="Iniciar Sesion" class="text-title"/>
                </cell></row>
                <row><cell>
                  <input attribute="&amp;email" class="field"
                         caption="Email" placeholder="tu@email.com"/>
                </cell></row>
                <row><cell>
                  <input attribute="&amp;clave" class="field"
                         caption="Contrasena" type="Password"/>
                </cell></row>
                <row><cell>
                  <button name="BtnIngresar" caption="Ingresar"
                          class="btn-primary" event="'Ingresar'"/>
                </cell></row>
                <row><cell hAlign="Center">
                  <button name="BtnRegistro" caption="Registrarse"
                          class="btn-ghost" event="'Registrarse'"/>
                </cell></row>
              </smart>
            </cell>
          </row>
        </smart>
      </view>
    </layout>
  #End

  #Properties
    Caption = "Iniciar Sesion"
    Style = "Mercury"
  #End
}
```

## Errores comunes GAM

| Error | Causa | Solucion |
|-------|-------|----------|
| GAM no inicializado | KB sin GAM activado | Activar GAM en GeneXus |
| Login retorna siempre Failed | Usuario no existe o credenciales incorrectas | Verificar GAMRepository |
| HasPermission siempre false | Permiso no asignado al rol | Verificar roles GAM |

## Buenas practicas

- Login siempre en WebPanel dedicado, nunca embebido en otro
- Usar SecurityLevel(Authorization) en paneles administrativos
- No guardar credenciales en variables de sesion largas
- Usar GAMRepository.Logout() al cerrar sesion
- Verificar permisos con HasPermission antes de operaciones criticas


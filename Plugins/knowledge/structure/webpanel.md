# WebPanel — Reglas estructurales minimas
Secciones (→SDK Parts): #Events (→EventsPart), #Rules (→RulesPart), #Conditions, #Variables (→VariablesPart), #Layout (→WebFormPart), #Properties, #Documentation
El codigo fuente del WebPanel esta en EventsPart.Source (NO tiene SourcePart). EventsPart contiene Eventos, Subrutinas y codigo. WebFormPart contiene el layout visual.
Orden eventos: Start -> Refresh -> Load -> user events
Start: se ejecuta al cargar la pagina (primero). Inicializar variables.
Refresh: refresca pantalla sin perder estado
Load: despues de Start/Refresh, datos listos. Una ejecucion por fila.
Enter: procesa formulario (web). Validar entrada.
Eventos de boton: 'nombre' con comillas simples
Layout: <smart> con columnsStyle/rowsStyle. Unidades: px, dip, %.
DSO contract: .page, .surface, .text-title, .btn-primary, .field
Style property obligatorio en #Properties
Qualifiers: [WEB], [WIN], [TEXT]

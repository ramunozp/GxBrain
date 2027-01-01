using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Architecture.Common.Descriptors;
using Artech.Architecture.Common.Objects;
using Artech.Architecture.UI.Framework.Services;
using Artech.Genexus.Common;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Tools.Tools.Registry;
using GxBrain.Nexus.Tools.Context;
using GxBrain.Logging;

namespace GxBrain.Nexus.Tools.Tools.Base
{
    public abstract class KbToolBase : IKbTool
    {
        protected readonly GxLogger Log;
        private static readonly GxLogger StaticLog = GxLogger.For(typeof(KbToolBase));

        protected KbToolBase()
        {
            Log = GxLogger.For(GetType());
        }

        public abstract string Name { get; }
        public abstract string Description { get; }
        public abstract IReadOnlyList<ToolParameter> Parameters { get; }

        // Null = aplica a todos los tipos de objeto
        public virtual IReadOnlyList<string> ApplicableTypes => null;

        // Null = no requiere Part específico
        public virtual string RequiredPart => null;

        // Default true = read-only. Override false en tools que modifican la KB.
        public virtual bool IsReadOnly => true;

        // Default true = requiere diff approval antes de marcar dirty.
        // Override false en tools que se ejecutan directamente sin diff.
        public virtual bool RequiresDiffApproval => true;

        public ToolResult Execute(SessionContext session, IReadOnlyDictionary<string, object> parameters)
        {
            Log.Info($"Tool '{Name}' invocada. Sesión: {session?.SessionId ?? "null"}.");
            try
            {
                // Validar sesión
                if (session == null)
                    return ToolResult.Fail("SessionContext no proporcionado.");

                // Validar parámetros requeridos
                string paramError = ValidateRequiredParameters(parameters);
                if (paramError != null)
                    return ToolResult.Fail(paramError);

                ToolResult result;
                if (parameters.TryGetValue(UndoParameters.Restore, out var saved) && saved is UndoState previous)
                    result = previous.Restore();
                else if (GetBool(parameters, UndoParameters.Capture))
                {
                    var state = CaptureState(session, parameters);
                    result = state != null ? ToolResult.Ok(state) : ToolResult.Fail($"'{Name}' no puede capturar el estado previo.");
                }
                else
                    result = ExecuteCore(session, parameters);

                if (result.Success)
                    Log.Info($"Tool '{Name}' completada exitosamente.");
                else
                    Log.Warn($"Tool '{Name}' retornó error: {result.Error}");

                return result;
            }
            catch (Artech.Common.Diagnostics.ValidationException vex)
            {
                // El detalle del rechazo está en Output, no en Message.
                Log.Error($"GeneXus rechazó un guardado en la tool '{Name}'.", vex);
                return ToolResult.Fail(BuildSaveError($"la operación de la tool '{Name}'", vex));
            }
            catch (Exception ex)
            {
                Log.Error($"Excepción en tool '{Name}'.", ex);
                return ToolResult.Fail($"Error interno en tool '{Name}': {ex.Message}");
            }
        }

        /// <summary>Estado previo de lo que la llamada va a cambiar, para deshacerla. null = sin deshacer.</summary>
        protected virtual UndoState CaptureState(SessionContext session,
            IReadOnlyDictionary<string, object> parameters) => null;

        protected abstract ToolResult ExecuteCore(
            SessionContext session,
            IReadOnlyDictionary<string, object> parameters);

        // ── Helpers para extraer parámetros ──────────────────────────────────

        protected string GetString(IReadOnlyDictionary<string, object> p, string key,
            string defaultValue = null)
        {
            return p.TryGetValue(key, out var val) ? val?.ToString() : defaultValue;
        }

        protected bool GetBool(IReadOnlyDictionary<string, object> p, string key,
            bool defaultValue = false)
        {
            if (!p.TryGetValue(key, out var val)) return defaultValue;
            if (val is bool b) return b;
            return bool.TryParse(val?.ToString(), out var parsed) ? parsed : defaultValue;
        }

        protected int GetInt(IReadOnlyDictionary<string, object> p, string key,
            int defaultValue = 0)
        {
            if (!p.TryGetValue(key, out var val)) return defaultValue;
            if (val is int i) return i;
            return int.TryParse(val?.ToString(), out var parsed) ? parsed : defaultValue;
        }

        // ── Validación de Part vs tipo de objeto ─────────────────────────────

        protected ToolResult ValidatePart(string objectType, string part)
        {
            string error = KbObjectPartRegistry.ValidatePartForType(objectType, part);
            return error != null ? ToolResult.Fail(error) : null;
        }

        // ── Contenido intentado, para diagnóstico en el log ─────────────────
        // Sin esto, el log solo muestra el error de GeneXus (ej. src0265) pero nunca
        // qué texto se intentó guardar y fue rechazado — imposible reconstruir el intento
        // fallido a partir del log solo.
        protected static string AttemptPreview(string content, int max = 2000)
        {
            if (string.IsNullOrEmpty(content)) return "(vacío)";
            return content.Length <= max
                ? content
                : content.Substring(0, max) + $"... [truncado, {content.Length} chars totales]";
        }

        // ── Error de guardado con detalle real de GeneXus ──────────────────────

        // obj.Save() puede lanzar ValidationException con SOLO "Validation of X 'Y' failed."
        // en ex.Message — el detalle real (línea/regla que falló) vive en vex.Output.ErrorText.
        // Sin extraerlo, el LLM (o el corrector de Sentinel) corrige a ciegas y nunca converge:
        // verificado en log real, mismo error repetido idéntico en ciclos sucesivos de Sentinel
        // porque nunca recibió más información que el mensaje genérico. Primer lugar donde se
        // detectó esto: SetPartContentTool.BuildSaveError.
        // 'attemptedContent': el texto (rule/eventCode/part) que se intentó guardar y GeneXus rechazó.
        // Bug real, reproducido (Factura/LineaSubtotal, src0056 "Missed ';'"): el error de GeneXus cita
        // "Line: 2, Char: 1" pero el corrector (Sentinel) o el usuario leyendo el log NUNCA veían qué
        // texto había en esa línea — solo la tenían en el turno donde la escribieron, varios mensajes
        // atrás. Sin el contenido real a la vista, corregir "a ciegas" nunca converge. Opcional (no
        // todos los llamadores tienen un único bloque de texto que mostrar).
        protected static string BuildSaveError(string action, Exception ex, string attemptedContent = null)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append($"GeneXus rechazó {action}: {ex.Message}");
            if (ex is Artech.Common.Diagnostics.ValidationException vex && vex.Output != null && vex.Output.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("DETALLE DE GENEXUS:");
                sb.AppendLine(vex.Output.ErrorText);
            }
            if (!string.IsNullOrWhiteSpace(attemptedContent))
            {
                sb.AppendLine();
                sb.AppendLine("TEXTO INTENTADO (rechazado por GeneXus):");
                sb.AppendLine(AttemptPreview(attemptedContent));
            }
            sb.AppendLine();
            sb.AppendLine("GUÍA DE CORRECCIÓN:");
            sb.AppendLine("- El error de validación puede estar en CUALQUIER Part del objeto, no solo en la que editas.");
            sb.AppendLine("- Re-leer VariablesPart con get_variables_part — variables mal definidas son causa común.");
            sb.AppendLine("- Si el código usa SDT colección: NUNCA usar ':='. Patrón: &Item = new() → &Item.Prop = valor → &Coleccion.Add(&Item).");
            sb.AppendLine("- Verificar que todas las variables referenciadas estén declaradas en el objeto.");
            sb.AppendLine("- Si el error dice 'Invalid attribute' (u otro nombre de atributo/campo desconocido): ese atributo NO EXISTE en esa tabla, punto. NO lo reescribas igual ni con un nombre parecido por memoria o suposición — vuelve a llamar a get_transaction_attributes/get_variables_part de esa tabla ANTES de reintentar y usa EXCLUSIVAMENTE los nombres que aparecen tal cual en esa respuesta.");
            sb.AppendLine("- Tras corregir, SIEMPRE re-leer las Parts involucradas antes de reintentar.");
            return sb.ToString().TrimEnd();
        }

        // ── Límite de longitud de Description ──────────────────────────────────
        // Verificado contra una KB real (INFORMATION_SCHEMA.COLUMNS, 2026-07-17):
        // OBJECT.obj_title, EntityVersion.EntityVersionDescription y
        // ModelEntityVersion.ModelEntityVersionDescription son varchar(256). Atributos y variables
        // son KBObjects (o versionan como tal), así que su Description pasa por las mismas columnas.
        // GeneXus/SQL rechaza el Save() entero con "String or binary data would be truncated" si se
        // supera.
        //
        // Pedido explícito del usuario (2026-07-17): NO truncar en silencio — el modelo debe recibir
        // el límite exacto y decidir él mismo cómo acortar el texto. Truncar a ciegas puede cortar una
        // palabra a la mitad o perder la parte más importante de la descripción sin que nadie se entere.
        // Mismo patrón que ValidateNameLength: rechaza con el número exacto en vez de "arreglarlo" solo.
        public const int MaxDescriptionLength = 256;

        protected static string ValidateDescriptionLength(string desc, string kindLabel)
        {
            if (string.IsNullOrEmpty(desc) || desc.Length <= MaxDescriptionLength) return null;
            return $"La descripción de {kindLabel} tiene {desc.Length} caracteres; " +
                   $"el límite de la KB es {MaxDescriptionLength} caracteres. " +
                   $"Escribe una descripción de máximo {MaxDescriptionLength} caracteres.";
        }

        // ── Límite de longitud de nombres (Attribute/Table/Object) ────────────
        // Verificado por reflexión contra Artech.Architecture.Common.dll y Artech.Genexus.Common.dll
        // (2026-07-17): el modelo expone GetPropertyValue<T>() con los ids de Properties.MODEL
        // (ATTNAME_LEN / TBLNAME_LEN / OBJNAME_LEN), preferencia CONFIGURABLE por
        // KB (default GeneXus 30 para atributos y tablas, 128 para objetos, puede cambiar en cualquier momento vía Model Properties del IDE) — no
        // es un valor fijo, por eso se lee del modelo en cada solicitud, nunca cacheado. El límite físico
        // duro es 128 (columna OBJECT.obj_name en SQL Server, verificado con INFORMATION_SCHEMA.COLUMNS),
        // así que el valor leído siempre se acota con Math.Min a ese techo.
        private const int HardNameLengthCeiling = 128;
        private const int DefaultSignificantNameLength = 30; // default GeneXus si la preferencia no se pudo leer

        public const string SignificantAttributeNameLengthProperty = Artech.Genexus.Common.Properties.MODEL.SignificantAttributeNameLength;
        public const string SignificantTableNameLengthProperty = Artech.Genexus.Common.Properties.MODEL.SignificantTableNameLength;
        public const string SignificantObjectNameLengthProperty = Artech.Genexus.Common.Properties.MODEL.SignificantObjectNameLength;

        // Devuelve el límite de caracteres configurado en ESTE modelo para el tipo de nombre indicado
        // (una de las tres constantes *Property de arriba), acotado al techo físico de la KB.
        protected static int GetMaxNameLength(KBModel model, string propertyName)
        {
            try
            {
                if (model != null)
                {
                    int configured = model.GetPropertyValue<int>(propertyName);
                    if (configured > 0) return Math.Min(configured, HardNameLengthCeiling);
                }
            }
            catch (Exception ex) { StaticLog.Warn($"Preferencia '{propertyName}' no disponible en este modelo; se usa el default de GeneXus: {ex.Message}"); }
            return DefaultSignificantNameLength;
        }

        // Prefijo que DryRunEngine antepone a objetos/atributos creados de cero durante su sandbox de
        // validación (ver DryRunEngine.TempPrefix) — NUNCA es el nombre final: se borra apenas termina
        // el DryRun. Duplicado aquí a propósito (mismo patrón que SanitizeTempName en DryRunEngine) para
        // no crear una dependencia cruzada entre proyectos por una sola constante. 7 caracteres (no 8,
        // como el viejo "GxBTemp_") — ver BuildKbLimitsContextBlock más abajo, que le resta este largo
        // exacto al límite que le informa al modelo.
        private const string DryRunTempPrefix = "GxBTmp_";

        // Valida un nombre contra el límite leído del modelo; null si es válido, mensaje de error si no.
        // No trunca — mismo criterio que ValidateDescriptionLength: rechaza con el número exacto para
        // que el LLM lo corrija él mismo, en vez de acortar en silencio (riesgo de colisiones/identificadores
        // inválidos, o de perder la parte importante del texto).
        protected static string ValidateNameLength(string name, string kindLabel, KBModel model, string propertyName)
        {
            if (string.IsNullOrEmpty(name)) return null;
            // Bug real, reproducido (DespachoViaje/DespachoViajeConductorNombre, 2026-07-18): durante el
            // DryRun, esta tool recibe el nombre YA prefijado con 'GxBTmp_' — medir la longitud contra
            // ESE nombre castiga con caracteres de más a algo que nunca se va a llamar así en la KB
            // real, así que primero se le quita el prefijo para juzgar el nombre real.
            bool wasPrefixed = name.StartsWith(DryRunTempPrefix, StringComparison.Ordinal);
            var realName = wasPrefixed ? name.Substring(DryRunTempPrefix.Length) : name;
            int max = GetMaxNameLength(model, propertyName);
            // Ley, no sugerencia (pedido explícito del usuario, 2026-07-19): BuildKbLimitsContextBlock
            // le avisa al modelo el límite reducido (max - largo del prefijo), pero un aviso en el
            // prompt es ignorable. Aquí abajo se HACE CUMPLIR ese mismo número cuando el nombre llega
            // prefijado (o sea, estamos dentro de un DryRun): si no se reserva el margen del prefijo
            // aquí, dos nombres reales distintos pero ambos "al límite" (ej. 28 y 29, límite real 30)
            // pueden truncarse al mismo string de `max` caracteres significativos una vez prefijados,
            // y GeneXus los trata como el mismo objeto — bug real reproducido (log 2026-07-19):
            // AsignacionViajeEntregaCiudad / AsignacionViajeEntregaKgCarga, 28 y 29 caracteres, ambos
            // ≤30, chocaron así y le costaron 3 ciclos de Sentinel al LLM sin poder entender la causa
            // (el prefijo temporal es un detalle interno de GxBrain, invisible para el modelo). Cuando
            // el nombre NO llega prefijado (guardado real, sin DryRun de por medio) no hay prefijo que
            // vaya a antepornerse después, así que ahí sí corresponde el límite completo de la KB.
            int effectiveMax = wasPrefixed ? SubtractTempPrefixMargin(max) : max;
            if (realName.Length <= effectiveMax) return null;
            var kbLimitNote = wasPrefixed
                ? $" ({max} de la KB menos {DryRunTempPrefix.Length} caracteres reservados para el prefijo temporal de validación)"
                : "";
            return $"El nombre '{realName}' de {kindLabel} tiene {realName.Length} caracteres; " +
                   $"el límite configurado en esta KB ({propertyName}) es {effectiveMax} caracteres{kbLimitNote}. " +
                   $"Usa un nombre de máximo {effectiveMax} caracteres.";
        }

        // Pedido explícito del usuario (2026-07-17): en vez de solo RECHAZAR después de que el LLM ya
        // generó un nombre/descripción demasiado largo (parche reactivo — cuesta un ciclo completo de
        // Sentinel para enterarse), avisar los límites reales de ESTA KB por adelantado, en cada
        // solicitud, para que el modelo los respete desde el primer intento. Se lee en vivo del modelo
        // (nunca cacheado — SignificantXNameLength es configurable y puede cambiar), así que el número
        // que ve el LLM siempre es el real de la KB activa, no un valor fijo.
        // Bug real (log 2026-07-19): dos atributos de nombre real válido (29 y 28 caracteres, ambos
        // ≤30) chocaron durante el DryRun porque, con el prefijo temporal antepuesto, sus primeros 30
        // caracteres (el "significant name length" que usa GeneXus para distinguir nombres) resultaban
        // IDÉNTICOS — GeneXus los trató como el mismo atributo y rechazó el segundo. El modelo nunca
        // violó el límite que se le informó; el choque fue un artefacto del propio prefijo temporal de
        // GxBrain. Pedido explícito del usuario: en vez de informar el límite real tal cual, restarle
        // el largo del prefijo temporal (DryRunTempPrefix) — así el nombre, aunque llegue al máximo que
        // ve el modelo, sigue teniendo margen dentro del límite real una vez prefijado, y dos nombres
        // distintos no pueden truncarse al mismo string de 30 caracteres por culpa del prefijo.
        private static int SubtractTempPrefixMargin(int max) => Math.Max(1, max - DryRunTempPrefix.Length);

        public static string BuildKbLimitsContextBlock()
        {
            var model = GetCurrentModel();
            if (model == null) return null;
            int attrMax  = SubtractTempPrefixMargin(GetMaxNameLength(model, SignificantAttributeNameLengthProperty));
            int tableMax = SubtractTempPrefixMargin(GetMaxNameLength(model, SignificantTableNameLengthProperty));
            int objMax   = SubtractTempPrefixMargin(GetMaxNameLength(model, SignificantObjectNameLengthProperty));
            return "LÍMITES REALES DE ESTA KB (verificados contra el modelo activo, respétalos SIEMPRE " +
                   "al elegir nombres y escribir descripciones — evitan que GeneXus rechace el guardado):\n" +
                   $"- Descripción de cualquier objeto/atributo/variable/método: máximo {MaxDescriptionLength} caracteres.\n" +
                   $"- Nombre de atributo, variable, item de SDT o método externo: máximo {attrMax} caracteres.\n" +
                   $"- Nombre de Transaction o Table: máximo {tableMax} caracteres.\n" +
                   $"- Nombre de otros objetos (Procedure, WebPanel, Panel, etc.): máximo {objMax} caracteres.\n" +
                   "- Estos máximos son un TOPE, no un objetivo: usa siempre el nombre MÁS CORTO que " +
                    "describa correctamente el objeto/atributo, sin acercarte a propósito al límite superior.";
        }

        // Límite de nombre de atributo/variable/método/item SDT configurado en esta KB, ya con el margen
        // del prefijo temporal descontado (mismo cálculo que BuildKbLimitsContextBlock, expuesto para
        // que otros componentes — como la construcción de prompt de fases — puedan usar el valor real
        // en advertencias específicas por objeto, sin parsear el bloque de texto).
        // Límite COMPLETO (sin descontar el prefijo temporal) de la KB activa para "object", "table" o
        // "attribute" — lo usa DryRunEngine para armar nombres temporales que no superen el límite real.
        public static int GetKbNameLimit(string kind)
        {
            var model = GetCurrentModel();
            string prop = string.Equals(kind, "attribute", StringComparison.OrdinalIgnoreCase) ? SignificantAttributeNameLengthProperty
                        : string.Equals(kind, "table", StringComparison.OrdinalIgnoreCase) ? SignificantTableNameLengthProperty
                        : SignificantObjectNameLengthProperty;
            return GetMaxNameLength(model, prop);
        }

        public static int GetMaxAttributeNameLength()
        {
            var model = GetCurrentModel();
            if (model == null) return SubtractTempPrefixMargin(DefaultSignificantNameLength);
            return SubtractTempPrefixMargin(GetMaxNameLength(model, SignificantAttributeNameLengthProperty));
        }

        // ── Helpers para construir listas de parámetros ───────────────────────

        protected static List<ToolParameter> Params(params ToolParameter[] ps) =>
            new List<ToolParameter>(ps);

        protected static ToolParameter Required(string name, string type, string description,
            List<string> allowed = null)
        {
            return new ToolParameter
            {
                Name = name,
                Type = type,
                Description = description,
                Required = true,
                AllowedValues = allowed
            };
        }

        protected static ToolParameter Optional(string name, string type, string description,
            object defaultVal = null, List<string> allowed = null)
        {
            return new ToolParameter
            {
                Name = name,
                Type = type,
                Description = description,
                Required = false,
                DefaultValue = defaultVal,
                AllowedValues = allowed
            };
        }

        // ── Helpers de acceso al SDK ──────────────────────────────────────────

        protected static KBModel GetCurrentModel()
        {
            return UIServices.KB?.CurrentKB?.DesignModel;
        }

        protected static KBObject FindObject(KBModel model, string name, string type)
        {
            var typeDesc = KBObjectDescriptor.Get(type);
            if (typeDesc != null)
            {
                // Búsqueda directa (módulo raíz o nombre calificado) y, si no resuelve, por nombre en
                // cualquier módulo. Sin recorrer la KB.
                return FindByName(model, typeDesc.Id, name)
                       ?? KbLookup.ByName(model, name, typeDesc.Id).FirstOrDefault();
            }
            // Sin tipo: preferir el objeto no derivado (ej. Transaction) por sobre la Table
            // física homónima que GeneXus autogenera; la Table solo se devuelve si es el
            // único match por nombre.
            KBObject fallback = null;
            foreach (var o in KbLookup.ByName(model, name))
            {
                if (!DerivedObjectTypes.IsDerived(o)) return o;
                if (fallback == null) fallback = o;
            }
            if (fallback == null)
                StaticLog.Warn($"[FindObject] No encontrado '{name}' tipo='{type}'.");
            return fallback;
        }

        private static KBObject FindByName(KBModel model, Guid typeId, string name)
        {
            if (model == null || string.IsNullOrWhiteSpace(name)) return null;
            try
            {
                return KBObject.Get(model, typeId, new QualifiedName(typeId, name));
            }
            catch (Exception ex)
            {
                StaticLog.Warn($"[FindObject] Búsqueda directa de '{name}' falló, se recorre el modelo: {ex.Message}");
                return null;
            }
        }

        /// <summary>Atributo global por nombre: búsqueda directa del SDK; recorrido solo si esta falla.</summary>
        protected static Artech.Genexus.Common.Objects.Attribute FindAttribute(KBModel model, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            try
            {
                // Los atributos son globales: la búsqueda directa resuelve todos, también el "no existe".
                return Artech.Genexus.Common.Objects.Attribute.Get(model, name);
            }
            catch (Exception ex)
            {
                StaticLog.Warn($"[FindAttribute] Búsqueda directa de '{name}' falló, se recorren los atributos: {ex.Message}");
            }
            return Artech.Genexus.Common.Objects.Attribute.GetAll(model)
                .FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        // Devuelve la referencia VIVA del KBObject si el documento está abierto en el editor
        // (doc.Object). Si no está abierto, usa FindObject del modelo cacheado. Esto resuelve
        // el problema de stale cache: DesignModel.Objects no se refresca después de Save(),
        // pero doc.Object del editor sí refleja los cambios guardados.
        protected static KBObject GetLiveKbObject(KBModel model, string name, string type)
        {
            var obj = FindObject(model, name, type);
            if (obj == null) return null;

            try
            {
                if (UIServices.DocumentManager != null &&
                    UIServices.DocumentManager.IsOpenDocument(obj, out var doc) &&
                    doc?.Object is KBObject liveObj)
                {
                    return liveObj;
                }
            }
            catch (Exception ex)
            {
                StaticLog.Warn($"[GetLiveKbObject] Error al consultar el documento abierto para '{name}' ({type}): {ex.Message}");
            }

            return obj;
        }

        // ── Relectura tras guardar ────────────────────────────────────────────

        protected static KBObject Reread(KBModel model, KBObject obj) => model.Objects.Get(obj.Key) ?? obj;

        /// <summary>Error de relectura: deshace lo escrito (si la tool sabe cómo) y lo informa.</summary>
        protected ToolResult ReadBackFailed(string what, string diff, Action revert = null)
        {
            bool? reverted = null;
            if (revert != null)
            {
                try { revert(); reverted = true; }
                catch (Exception ex)
                {
                    reverted = false;
                    Log.Error($"No se pudo revertir {what} tras la relectura.", ex);
                }
            }
            var message = Parts.ReadBackDiff.FailMessage(what, diff, reverted);
            Log.Warn($"[{Name}] {message}");
            return ToolResult.Fail(message);
        }

        // ── Descripción de acción para el plan (visible al usuario) ───────────

        public virtual string DescribeAction(IReadOnlyDictionary<string, object> p)
        {
            if (p == null) return "Acción";

            string objName = null;
            p.TryGetValue("objectName", out var on);
            if (on != null) objName = on.ToString();

            string objType = null;
            p.TryGetValue("objectType", out var ot);
            if (ot != null) objType = ot.ToString();

            if (p.TryGetValue("itemName", out var inm) && inm != null)
            {
                var d = "Item " + inm;
                if (p.TryGetValue("basedOnDomain", out var dom) && dom != null) d += " (Domain " + dom + ")";
                else if (p.TryGetValue("dataType", out var dt) && dt != null) d += " (" + dt + ")";
                return d;
            }

            if (p.TryGetValue("eventName", out var ev) && ev != null)
                return objName != null ? "Evento " + ev + " en " + objName : "Evento " + ev;

            if (p.TryGetValue("variableName", out var vn) && vn != null)
                return "Variable &" + vn;

            if (p.TryGetValue("rule", out var rl) && rl != null)
                return "Regla: " + rl;

            if (p.TryGetValue("attributeName", out var at) && at != null)
                return "Atributo " + at;

            if (p.TryGetValue("newObjectName", out var nn) && nn != null)
                return "Renombrar a " + nn;

            if (p.TryGetValue("targetFolder", out var tf) && tf != null)
                return "Mover a " + tf;

            if (p.TryGetValue("propertyName", out var prop) && prop != null)
                return "Propiedad " + GxBrain.Core.Guided.GuidedPropertyNames.Display(prop.ToString());

            if (p.TryGetValue("indexName", out var idx) && idx != null)
                return "Índice " + idx;

            if (p.TryGetValue("menuOptionName", out var mo) && mo != null)
                return "Opción de menú " + mo;

            if (p.TryGetValue("levelName", out var ln) && ln != null)
                return "Nivel " + ln;

            if (p.TryGetValue("partName", out var pn) && pn != null)
                return "Modificar " + FriendlyPartName(pn.ToString());

            if (objType != null && objName != null)
                return objType + " " + objName;

            if (objName != null)
                return "Modificar " + objName;

            return "Acción";
        }

        // Nombre de part en lenguaje simple para el usuario — nunca el nombre técnico del SDK
        // (SourcePart, RulesPart, etc.), que no significa nada fuera del contexto de GeneXus.
        private static string FriendlyPartName(string partName)
        {
            switch (partName)
            {
                case "SourcePart":    return "el código";
                case "RulesPart":     return "las reglas y parámetros";
                case "VariablesPart": return "las variables";
                case "EventsPart":    return "los eventos";
                case "FormPart":      return "el formulario";
                case "WebFormPart":   return "el formulario web";
                default:              return partName;
            }
        }

        // ── Validación de parámetros requeridos ───────────────────────────────

        protected string ValidateRequiredParameters(IReadOnlyDictionary<string, object> parameters)
        {
            foreach (var param in Parameters)
            {
                if (!param.Required) continue;
                if (parameters == null || !parameters.TryGetValue(param.Name, out var val)
                    || val == null || string.IsNullOrWhiteSpace(val.ToString()))
                {
                    return $"Parámetro requerido faltante: '{param.Name}'. {param.Description}";
                }
            }
            return null;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using Artech.Architecture.Common.Objects;
using Artech.Genexus.Common;
using Artech.Genexus.Common.Objects;
using Artech.Genexus.Common.Parts;
using Artech.Genexus.Common.Types;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;

namespace GxBrain.Nexus.Tools.Tools.Parts
{
    public class AddSdtVariableTool : KbToolBase
    {
        public override string Name => "add_sdt_variable";
        public override bool IsReadOnly => false;

        public override string Description =>
            "Agrega una variable basada en SDT al VariablesPart de un objeto. " +
            "Usar para: SDT built-in de GeneXus (Messages, Message), SDT custom simples y multi-nivel, sub-tipos (ej: Messages.Message). " +
            "Para primitivos (VarChar, Numeric, Date, etc.) usar add_variable.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName",   "string",  "Nombre del objeto"),
            Optional("objectType",   "string",  "Tipo del objeto. Si se omite, se auto-detecta.", null),
            Required("variableName", "string",
                $"Nombre de la variable (sin prefijo &). LIMITE ESTRICTO en ESTA KB: " +
                $"{GetMaxAttributeNameLength()} caracteres (verificado contra el modelo activo ahora mismo, " +
                $"puede cambiar). Usa SIEMPRE el nombre MAS CORTO que describa la variable, nunca te acerques " +
                $"a proposito al limite."),
            Required("sdtName",      "string",
                "Nombre del SDT. Acepta: nombre simple ('Messages'), sub-tipo ('Messages.Message'), SDT custom ('MiSDT'), sub-tipo custom ('MiSDT.MiItem')."),
            Optional("isCollection", "boolean",
                "true si la variable es una colección del SDT. false para ítem simple y para &Messages (su tipo ya es una colección).", false),
            Optional("sdtModule",    "string",
                "Módulo/namespace del SDT si es built-in o está en un módulo (ej: 'GeneXus.Common'). Omitir para SDT custom sin módulo.", null),
            Required("description", "string", "Descripción de la variable, detallando qué almacena y su propósito. Máximo 256 caracteres — se rechaza (sin truncar) si se supera.")
        );

        public override string RequiredPart => GxPart.Variables;
        public override IReadOnlyList<string> ApplicableTypes => KbObjectPartRegistry.TypesWithVariables;

        // Estado previo: la variable no existía. Deshacer = quitarla si quedó agregada (idempotente).
        protected override UndoState CaptureState(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name    = GetString(parameters, "objectName");
            string type    = GetString(parameters, "objectType");
            string varName = GetString(parameters, "variableName");
            if (string.IsNullOrWhiteSpace(varName)) return null;

            var model = GetCurrentModel();
            var obj = model == null ? null : FindObject(model, name, type);
            var vp = obj?.Parts.Get<VariablesPart>();
            if (vp == null) return null;
            // Ya existe: la acción falla sin escribir, y un deshacer quitaría una variable del usuario.
            if (vp.Variables.Any(v => string.Equals(v.Name, varName, StringComparison.OrdinalIgnoreCase))) return null;

            var typeName = string.IsNullOrWhiteSpace(type) ? obj.TypeDescriptor?.Name ?? obj.Type.ToString() : type;
            return new UndoState(() =>
            {
                var current = FindObject(GetCurrentModel(), name, typeName);
                var currentPart = current?.Parts.Get<VariablesPart>();
                if (currentPart == null)
                    return ToolResult.Fail($"'{typeName}:{name}' no encontrado o sin VariablesPart: no se quitó '&{varName}'.");
                var added = currentPart.Variables.FirstOrDefault(v =>
                    string.Equals(v.Name, varName, StringComparison.OrdinalIgnoreCase));
                if (added == null)
                    return ToolResult.Ok(new { removed = false, variableName = $"&{varName}", objectName = name });

                currentPart.Variables.Remove(added);
                current.Save();
                return ToolResult.Ok(new { removed = true, variableName = $"&{varName}", objectName = name });
            });
        }

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name         = GetString(parameters, "objectName");
            string type         = GetString(parameters, "objectType");
            string varName      = GetString(parameters, "variableName");
            string sdtName      = GetString(parameters, "sdtName");
            bool   isCollection = GetBool(parameters,   "isCollection");
            string sdtModule    = GetString(parameters, "sdtModule");
            string desc = GetString(parameters, "description", string.Empty);
            if (string.IsNullOrWhiteSpace(desc))
                desc = $"Variable &{varName} basada en SDT {sdtName} para {name}";

            if (!string.IsNullOrWhiteSpace(type))
            {
                var earlyValidation = ValidatePart(type, GxPart.Variables);
                if (earlyValidation != null) return earlyValidation;
            }

            Log.Info($"[Sesión {session.SessionId}] add_sdt_variable '&{varName}' (SDT='{sdtName}', isCollection={isCollection}) en '{name}' tipo='{type}'.");
            try
            {
                var model = GetCurrentModel();
                if (model == null)
                    return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

                var varNameLenError = ValidateNameLength(varName, "variable", model, SignificantAttributeNameLengthProperty);
                if (varNameLenError != null)
                    return ToolResult.Fail(varNameLenError);
                var descLenError = ValidateDescriptionLength(desc, $"variable '&{varName}'");
                if (descLenError != null)
                    return ToolResult.Fail(descLenError);

                var obj = FindObject(model, name, type);
                if (obj == null)
                {
                    var typeHint = string.IsNullOrWhiteSpace(type) ? string.Empty : $" ({type})";
                    return ToolResult.Fail($"Objeto '{name}'{typeHint} no encontrado en la KB.");
                }
                if (string.IsNullOrWhiteSpace(type))
                {
                    type = obj.TypeDescriptor?.Name ?? obj.Type.ToString();
                    var lateValidation = ValidatePart(type, GxPart.Variables);
                    if (lateValidation != null) return lateValidation;
                }

                var vp = obj.Parts.Get<VariablesPart>();
                if (vp == null)
                    return ToolResult.Fail($"'{type}:{name}' no tiene VariablesPart.");

                bool exists = vp.Variables.Any(v =>
                    string.Equals(v.Name, varName, StringComparison.OrdinalIgnoreCase));
                if (exists)
                    return ToolResult.Fail($"La variable '&{varName}' ya existe en '{type}:{name}'.");

                // Resolver el tipo de la variable. Dos caminos:
                // A. SDT custom presente en la KB → resolver por SDT.GetAll + ParseInto(nombre).
                // B. Tipo built-in/externo (Messages, Messages.Message) o con módulo explícito →
                //    enlazar con ParseInto usando el string calificado "Nombre, Modulo".
                //    NO hardcodear GX_SDT: `Messages` es GX_EXTERNAL_OBJECT y `Messages.Message`
                //    es GX_SDT; ParseInto setea el tipo real según el tipo calificado.
                // Messages ya es una colección: marcarla daría una colección de colecciones.
                bool   resolvedIsCollection = isCollection && !BuiltInTypeTexts.IsCollectionType(sdtName);
                string parentName = sdtName.Contains('.') ? sdtName.Split('.')[0] : sdtName;

                var sdtObj = SDT.GetAll(model)
                    .FirstOrDefault(s => string.Equals(s.Name, parentName, StringComparison.OrdinalIgnoreCase));

                var variable = new Variable(vp);
                variable.Name = varName;
                if (!string.IsNullOrWhiteSpace(desc))
                    variable.Description = desc;

                string resolvedTypeText;
                string resolvedModule;
                bool   linkOk;

                // Los built-in (Messages / Messages.Message) o cualquier tipo con módulo explícito
                // SIEMPRE se enlazan con el string calificado completo "Nombre, Modulo" (incluido el
                // sub-tipo con punto). Clave: para "Messages.Message" NO enlazar al padre "Messages"
                // (eso lo tiparía como colección y rompería el acceso a .Id/.Type/.Description).
                bool isBuiltIn = IsKnownBuiltIn(sdtName);
                if (isBuiltIn || (sdtObj == null && !string.IsNullOrWhiteSpace(sdtModule)))
                {
                    string module = !string.IsNullOrWhiteSpace(sdtModule) ? sdtModule : "GeneXus.Common";
                    resolvedModule = module;
                    // Built-in: se prueban los textos en orden y se usa el primero que enlaza (el primero es el de
                    // siempre). Otros tipos con módulo: un solo intento, como antes.
                    var textos = isBuiltIn
                        ? BuiltInTypeTexts.Candidates(sdtName, sdtModule)
                        : new[] { $"{sdtName}, {module}" };
                    var probados = new System.Collections.Generic.List<string>();
                    linkOk = false;
                    resolvedTypeText = null;
                    foreach (var texto in textos)
                    {
                        probados.Add(texto);
                        // Variable nueva en cada intento: un ParseInto fallido puede dejar el tipo a medias.
                        variable = NewVariable(vp, varName, desc);
                        variable.IsCollection = resolvedIsCollection;
                        // ParseInto setea el eDBType correcto (GX_SDT para Messages.Message,
                        // GX_EXTERNAL_OBJECT para la colección Messages) según el tipo calificado real.
                        if (!DataType.ParseInto(model, texto, variable))
                        {
                            Log.Warn($"add_sdt_variable '&{varName}': '{texto}' no enlazó; se prueba el siguiente texto.");
                            continue;
                        }
                        linkOk = true;
                        resolvedTypeText = texto;
                        Log.Info($"add_sdt_variable '&{varName}': tipo '{sdtName}' enlazado con '{texto}'.");
                        break;
                    }
                    // Un BC de Transaction con módulo no es built-in: se enlaza por su nombre.
                    if (!linkOk && !isBuiltIn && IsTransactionInModule(model, sdtName, module))
                    {
                        variable = NewVariable(vp, varName, desc);
                        variable.IsCollection = resolvedIsCollection;
                        resolvedTypeText = sdtName;
                        linkOk = DataType.ParseInto(model, resolvedTypeText, variable);
                    }
                    if (!linkOk)
                        return ToolResult.Fail(
                            $"No se pudo enlazar el tipo built-in/externo '{sdtName}'. " +
                            $"Textos probados: {string.Join(" | ", probados)}. Verifique nombre y módulo.");
                }
                else if (sdtObj != null)
                {
                    // SDT custom de la KB. Para sub-tipo (MiSDT.MiItem) usar el nombre COMPLETO con punto.
                    if (!isCollection)
                        resolvedIsCollection = TryGetIsCollection(sdtObj);
                    variable.IsCollection = resolvedIsCollection;
                    variable.Type         = eDBType.GX_SDT;
                    resolvedTypeText      = sdtName.Contains('.') ? sdtName : sdtObj.Name;
                    resolvedModule        = sdtObj.Module?.Name ?? string.Empty;
                    linkOk = DataType.ParseInto(model, resolvedTypeText, variable);
                }
                else
                {
                    // Fallback: tipo basado en otro objeto de la KB (ej. Transaction como Business Component).
                    // ParseInto resuelve el nombre contra cualquier tipo conocido del modelo.
                    variable.IsCollection = resolvedIsCollection;
                    resolvedTypeText      = sdtName;
                    resolvedModule        = string.Empty;
                    linkOk = DataType.ParseInto(model, sdtName, variable);
                    if (!linkOk)
                        return ToolResult.Fail(
                            $"Tipo '{sdtName}' no encontrado en la KB (ni SDT, ni built-in, ni BC/objeto). " +
                            $"Para built-in/externos especifique 'sdtModule' (ej: 'GeneXus.Common').");
                }

                if (!linkOk)
                    return ToolResult.Fail(
                        $"No se pudo enlazar '&{varName}' con el tipo '{resolvedTypeText}'; la variable no se agregó.");

                var expected = VariableReadBack.From(variable);
                expected.Description = string.IsNullOrWhiteSpace(desc) ? null : desc;
                vp.Variables.Add(variable);
                obj.Save();

                var saved = Reread(model, obj).Parts.Get<VariablesPart>()?.Variables.FirstOrDefault(v =>
                    string.Equals(v.Name, varName, StringComparison.OrdinalIgnoreCase));
                var diff = expected.Mismatch(saved == null ? null : VariableReadBack.From(saved));
                if (diff != null)
                    return ReadBackFailed($"la variable '&{varName}' de '{type}:{name}'", diff, saved == null ? (Action)null : () =>
                    {
                        vp.Variables.Remove(variable);
                        obj.Save();
                    });

                Log.Info($"[add_sdt_variable] '&{varName}' creada en '{type}:{name}'. Tipo='{resolvedTypeText}', eDBType={variable.Type}, IsCollection={resolvedIsCollection}, LinkOk={linkOk}.");
                return ToolResult.Ok(new
                {
                    variableName = $"&{varName}",
                    dataType     = variable.Type.ToString(),
                    sdtName      = sdtName,
                    sdtModule    = resolvedModule,
                    isCollection = resolvedIsCollection,
                    linkVerified = linkOk,
                    objectName   = name,
                    objectType   = type
                });
            }
            catch (Exception ex)
            {
                Log.Error($"Error en add_sdt_variable '&{varName}' en '{type}:{name}'. Intentado: sdtName='{sdtName}' isCollection={isCollection} sdtModule='{sdtModule}' description='{desc}'.", ex);
                return ToolResult.Fail(BuildSaveError($"guardar variable SDT '&{varName}' en '{type}:{name}'", ex));
            }
        }

        // Solo si el nombre es único: ParseInto por nombre simple no distingue módulos.
        private static bool IsTransactionInModule(KBModel model, string name, string module)
        {
            var matches = Artech.Genexus.Common.Objects.Transaction.GetAll(model)
                .Where(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase))
                .Take(2).ToList();
            return matches.Count == 1
                && string.Equals(matches[0].Module?.Name, module, StringComparison.OrdinalIgnoreCase);
        }

        private bool TryGetIsCollection(SDT sdt)
        {
            try
            {
                var root = sdt?.SDTStructure?.Root;
                if (root != null)
                    return root.GetPropertyValue<bool>("AttCollection");
            }
            catch (Exception ex)
            {
                Log.Warn($"TryGetIsCollection falló en '{sdt?.Name}': {ex.Message}");
            }
            // Fallback naming convention
            if (string.IsNullOrWhiteSpace(sdt?.Name)) return false;
            string n = sdt.Name;
            return n.EndsWith("s", StringComparison.OrdinalIgnoreCase)
                && !n.EndsWith("ness", StringComparison.OrdinalIgnoreCase)
                && !n.EndsWith("ss", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Textos de tipo que se prueban, en orden, para enlazar un built-in (Messages, Messages.Message) con
        /// DataType.ParseInto. El primero es el de siempre; los demás son reintentos para GX16. Sin KB: pura.
        /// </summary>
        public static class BuiltInTypeTexts
        {
            /// <summary>El tipo ya es una colección (Messages); Messages.Message es un elemento.</summary>
            public static bool IsCollectionType(string sdtName)
                => string.Equals(sdtName?.Trim(), "Messages", StringComparison.OrdinalIgnoreCase);

            public static System.Collections.Generic.IReadOnlyList<string> Candidates(string sdtName, string sdtModule)
            {
                string module = !string.IsNullOrWhiteSpace(sdtModule) ? sdtModule : "GeneXus.Common";
                var textos = new System.Collections.Generic.List<string>();
                foreach (var m in new[] { module, "GeneXus.Common", "Common" })
                {
                    var texto = $"{sdtName}, {m}";
                    if (!textos.Contains(texto)) textos.Add(texto);
                }
                textos.Add(sdtName); // sin módulo
                return textos;
            }
        }

        // Variable nueva con nombre y descripción, para cada intento de enlace de tipo.
        private static Variable NewVariable(VariablesPart vp, string varName, string desc)
        {
            var variable = new Variable(vp);
            variable.Name = varName;
            if (!string.IsNullOrWhiteSpace(desc)) variable.Description = desc;
            return variable;
        }

        // Tipos built-in/externos de GeneXus que no son objetos SDT de la KB y se
        // resuelven por módulo (ej: Messages / Messages.Message en GeneXus.Common).
        private static bool IsKnownBuiltIn(string sdtName)
        {
            if (string.IsNullOrWhiteSpace(sdtName)) return false;
            string root = sdtName.Split('.')[0];
            return string.Equals(root, "Messages", StringComparison.OrdinalIgnoreCase);
        }
    }
}

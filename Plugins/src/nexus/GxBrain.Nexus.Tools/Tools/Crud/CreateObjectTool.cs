using System;
using System.Collections.Generic;
using Artech.Architecture.Common.Objects;
using Artech.Genexus.Common;
using Artech.Genexus.Common.Objects;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Domains;
using GxBrain.Nexus.Tools.Tools.Registry;

namespace GxBrain.Nexus.Tools.Tools.Crud
{
    public class CreateObjectTool : KbToolBase
    {
        // GUID de tipo del Panel SD en GX16 y GX18 (Artech.Patterns.WorkWithDevices.Objects.SDPanel).
        private static readonly Guid SdPanelTypeId = new Guid("D82625FD-5892-40b0-99C9-5C8559C197FC");

        public override string Name => "create_object";
        public override bool IsReadOnly => false;
        public override bool RequiresDiffApproval => false;

        public override string DescribeAction(IReadOnlyDictionary<string, object> p)
        {
            var type = GetString(p, "objectType");
            var name = GetString(p, "objectName");
            var dest = GetString(p, "folder") ?? GetString(p, "module") ?? GetString(p, "targetFolder");
            if (!string.IsNullOrEmpty(type) && !string.IsNullOrEmpty(name))
                return "Crear " + type + " " + name + (string.IsNullOrEmpty(dest) ? "" : " en " + dest);
            if (!string.IsNullOrEmpty(name))
                return "Crear " + name;
            return "Acción";
        }

        public override string Description =>
            "Crea un nuevo objeto en la Knowledge Base de GeneXus. " +
            "Transaction: crea atributo clave {name}Id automaticamente (GeneXus no permite guardar una " +
            "Transaction sin ningun atributo) — si el plan agrega un atributo con ese mismo nombre, " +
            "add_transaction_attribute lo actualiza en vez de fallar. " +
            "SDT: crea con un item inicial 'Item' varchar(50). " +
            "Domain: define tipo y valores en la misma llamada (dataType, length, decimals, signed, enumValues); " +
            "sin dataType queda Numeric(4). " +
            "Crea cada objeto directamente en su modulo con el parametro module (o folder para una carpeta); " +
            "move_object_to_folder solo para objetos que ya existian. " +
            "Module: sin module se crea bajo el modulo raiz. " +
            "Panel se crea según la plataforma de la KB (Web → WebPanel, Win → WorkPanel, Smart Devices → Panel SD); " +
            "el resultado dice qué tipo creó (resolution). WorkPanel, WebPanel y SDPanel son tipos explícitos. " +
            "BC no es un tipo directo: habilitar propiedad BC sobre una Transaction existente. " +
            "Image requiere archivo de imagen: no incluida en tests automaticos. " +
            "Si temporary=true, crea el objeto en memoria SIN guardarlo en la KB — " +
            "para validacion de codigo previa a la aprobacion del plan.";

        public override IReadOnlyList<ToolParameter> Parameters => Params(
            Required("objectName",  "string",
                $"Nombre del nuevo objeto (PascalCase, sin espacios). LIMITE ESTRICTO en ESTA KB (verificado " +
                $"contra el modelo activo ahora mismo, puede cambiar): " +
                $"{GetMaxNameLength(GetCurrentModel(), SignificantTableNameLengthProperty)} caracteres para " +
                $"Transaction/Table, {GetMaxNameLength(GetCurrentModel(), SignificantObjectNameLengthProperty)} " +
                $"caracteres para el resto de los objetos (Procedure, WebPanel, Panel, etc.). Usa SIEMPRE el " +
                $"nombre MAS CORTO que describa el objeto, nunca te acerques a proposito al limite."),
            Required("objectType",  "string", "Tipo del objeto a crear",
                KbObjectPartRegistry.AllTypes as List<string>),
            Required("description", "string",
                "Descripcion del objeto para documentacion. Maximo 256 caracteres " +
                "(limite de la columna OBJECT.obj_title en la KB) — si se supera, se rechaza (sin truncar) " +
                "con el maximo exacto en el error."),
            Optional("module", "string",
                "Modulo donde crear el objeto: nombre o ruta ('CRM', 'CRM.Sub'). Debe existir o crearse en una " +
                "accion anterior del plan. Sin module ni folder queda en el modulo raiz.", null),
            Optional("folder", "string",
                "Carpeta donde crear el objeto (nombre o ruta). Con module, se busca dentro de ese modulo.", null),
            Optional("dataType", "string",
                "Solo Domain: Numeric, Character, VarChar, LongVarChar, Date, DateTime, Boolean o GUID. " +
                "Admite largo y decimales: 'VarChar(3)', 'Numeric(12.2)'.", null),
            Optional("length", "integer", "Solo Domain: largo.", null),
            Optional("decimals", "integer", "Solo Domain Numeric: decimales.", null),
            Optional("signed", "boolean", "Solo Domain Numeric: admite negativos.", null),
            Optional("enumValues", "array",
                "Solo Domain enumerado: lista de {\"name\":\"Aprobado\",\"value\":\"APR\",\"description\":\"Aprobado\"}. " +
                "name sin espacios ni acentos; value sin comillas y dentro del largo.", null),
            Optional("temporary", "boolean",
                "Si true, crea el objeto en memoria SIN persistirlo. " +
                "El nombre se prefija con GxBTmp_ para facilitar la limpieza. " +
                "Uso interno: validacion de codigo antes de aprobacion del plan.", false)
        );

        protected override ToolResult ExecuteCore(SessionContext session,
            IReadOnlyDictionary<string, object> parameters)
        {
            string name = GetString(parameters, "objectName");
            string type = GetString(parameters, "objectType");
            string desc = GetString(parameters, "description", string.Empty);
            if (string.IsNullOrWhiteSpace(desc))
                desc = $"{type} para {name}";
            var descLenError = ValidateDescriptionLength(desc, $"{type} '{name}'");
            if (descLenError != null)
                return ToolResult.Fail(descLenError);
            bool temporary = GetBool(parameters, "temporary", false);

            // El SubType Group se crea con sus subtipos (no vacío): tiene su propia tool.
            if (string.Equals(type, "SubTypeGroup", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(type, "Group", StringComparison.OrdinalIgnoreCase))
                return ToolResult.Fail(
                    "Un SubType Group no se crea con create_object: usa create_subtype_group(groupName, description, " +
                    "subtypes='Subtipo:Supertipo, ...'), que lo crea con sus subtipos. Para agregar subtipos: add_subtype.");

            // Un atributo vive en la estructura de una Transaction: se crea al agregarlo a ella.
            if (string.Equals(type, "Attribute", StringComparison.OrdinalIgnoreCase))
                return ToolResult.Fail(
                    "Un atributo no se crea con create_object: usa add_transaction_attribute(objectName=<Transaction>, " +
                    "attributeName, dataType, ...), que lo crea y lo agrega a la Transaction. La clave '{Nombre}Id' la " +
                    "crea GeneXus sola con create_object de la Transaction.");

            if (!KbObjectPartRegistry.IsKnownType(type))
                return ToolResult.Fail($"Tipo desconocido: '{type}'.");

            var domainError = DomainParameters.TryRead(type, parameters, out var domainSpec, out var enumValues);
            if (domainError != null)
                return ToolResult.Fail(domainError);

            Log.Info($"[Sesion {session.SessionId}] Creando objeto '{type}:{name}' (temporary={temporary}).");

            var model = GetCurrentModel();
            if (model == null)
                return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

            // "Panel" es un alias: se resuelve al tipo de panel de la plataforma de la KB (Web, Win, Smart Devices).
            string resolution;
            string resolvedType = ResolveRequestedType(model, type, out resolution);
            if (resolution != null)
                Log.Info($"[create_object] 'Panel' se crea como {resolvedType}: {resolution}.");

            var perf = new PerfSteps(Log, Name, $"{resolvedType}:{name}");
            var newError = CheckNew(model, name, resolvedType, temporary);
            perf.Lap("check-existing");
            if (newError != null)
                return ToolResult.Fail(newError);

            KBObject obj;
            try
            {
                // Los temporales van a la raíz: el destino se comprueba aparte al validar el plan.
                KBObject container = null;
                if (!temporary)
                {
                    var placeError = ContainerPlacement.Resolve(model, parameters, out container);
                    if (placeError != null)
                        return ToolResult.Fail(placeError);
                }
                obj = CreateByType(model, resolvedType, name, desc, temporary);
                if (domainSpec != null)
                {
                    var typeError = DataTypeWriter.Apply(obj, domainSpec, enumValues);
                    if (typeError != null)
                        return ToolResult.Fail($"No se creó el Domain '{name}': {typeError}");
                }
                if (obj != null && !temporary)
                {
                    ContainerPlacement.Assign(obj, container);
                    obj.Save();
                }
                perf.Lap("create-and-save");
                if (domainSpec != null && !temporary)
                {
                    var diff = DataTypeWriter.Verify(model.Objects.Get(obj.Key) ?? obj, domainSpec, enumValues);
                    if (diff != null)
                    {
                        Log.Warn($"[create_object] Domain '{name}' no quedó como se pidió, se borra: {diff}");
                        obj.Delete();
                        return ToolResult.Fail($"El Domain '{name}' no se guardó como se pidió ({diff}); no quedó creado.");
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error($"Error en create_object '{type}:{name}'. Intentado: description='{desc}' temporary={temporary}.", ex);
                return ToolResult.Fail(BuildSaveError($"crear {type} '{name}'", ex));
            }

            if (obj == null)
                return ToolResult.Fail(
                    $"Tipo '{type}' no soportado en Build 18.15.13 para creacion directa. " +
                    $"No disponibles: MasterPage, Query, Dashboard, Document, WorkWith, Table, BC (habilitar en Transaction), Image (requiere archivo).");

            var prefix = temporary ? "GxBTmp_" : "";
            Log.Info($"[Sesion {session.SessionId}] Objeto '{type}:{prefix}{name}' creado (temporary={temporary}, saved={!temporary}).");

            return ToolResult.Ok(CreatedPayload(name, resolvedType, desc, temporary, type, resolution));
        }

        /// <summary>
        /// Tipo real a crear para el tipo pedido: "Panel" se resuelve según la plataforma de la KB; el resto
        /// se devuelve igual. <paramref name="resolution"/> trae el motivo (null si no hubo alias).
        /// </summary>
        internal static string ResolveRequestedType(KBModel model, string requestedType, out string resolution)
        {
            var profile = GxBrain.Nexus.Tools.Context.PlatformContext.Read(model);
            return PanelTypeResolver.ResolveRequested(requestedType, profile, out resolution);
        }

        internal static object CreatedPayload(string name, string type, string desc, bool temporary,
            string requestedType = null, string resolution = null) => new
        {
            objectName     = (temporary ? "GxBTmp_" : "") + name,
            objectType     = type,
            requestedType  = requestedType ?? type,
            resolution     = resolution,
            description    = desc,
            availableParts = KbObjectPartRegistry.GetParts(type),
            temporary      = temporary
        };

        // Mensaje de error si el objeto no se puede crear (ya existe o nombre demasiado largo), o null.
        internal static string CheckNew(KBModel model, string name, string type, bool temporary)
        {
            var existing = FindObject(model, name, type);
            if (existing != null && !temporary)
                return $"Ya existe un objeto '{type}:{name}' en la KB.";

            string nameLenProperty = (type == "Transaction" || type == "Table")
                ? SignificantTableNameLengthProperty
                : SignificantObjectNameLengthProperty;
            return ValidateNameLength(name, type, model, nameLenProperty);
        }

        // Arma la Transaction con su clave "{Nombre}Id" SIN guardarla (el llamador hace el Save).
        // 'createdKey' es el atributo clave si se creó y grabó aquí (null si se reutilizó).
        internal Artech.Genexus.Common.Objects.Transaction BuildTransaction(KBModel model, string name, string desc,
            bool temporary, out Artech.Genexus.Common.Objects.Attribute createdKey)
        {
            // Intentado sacar este auto-atributo (bug real: chocaba con el add_transaction_attribute
            // del plan cuando usaba el mismo nombre) pero GeneXus rechaza el Save() de una
            // Transaction sin NINGÚN atributo (ValidationException), y sin guardar tampoco queda
            // encontrable por FindObject para el siguiente paso — probado, no funciona diferir el
            // guardado. Se mantiene el auto-atributo; la colisión de nombre se resuelve del otro
            // lado, en add_transaction_attribute (ver ese archivo: ahora actualiza en vez de fallar
            // si el atributo ya existe en el nivel).
            //
            // Reutilizar si ya existe (real, no temporario): típico cuando la Transaction se borró
            // a mano en GeneXus — eso no borra su atributo clave, que queda suelto en la KB. Antes
            // esto rompía attr.Save() con un error críptico de GeneXus (solo hablaba del atributo,
            // no de la causa real). Bug real, reproducido en vivo (2026-07-22).
            var perf = new PerfSteps(Log, Name, "Transaction:" + name);
            createdKey = null;
            Artech.Genexus.Common.Objects.Attribute attr = null;
            if (!temporary)
                attr = FindObject(model, name + "Id", "Attribute") as Artech.Genexus.Common.Objects.Attribute;
            perf.Lap("find-key-attribute");
            if (attr == null)
            {
                attr = Artech.Genexus.Common.Objects.Attribute.Create(model);
                attr.Name        = name + "Id";
                attr.Description = "Identificador de " + name;
                if (!temporary)
                {
                    attr.Save();
                    createdKey = attr;
                }
                perf.Lap("attr.Save");
            }

            var trn = Artech.Genexus.Common.Objects.Transaction.Create(model);
            trn.Name = name; trn.Description = desc;
            var trnAttr = trn.Structure.Root.AddAttribute(attr);
            trnAttr.IsKey = true;
            perf.Lap("build-structure");
            return trn;
        }

        // Arma el objeto SIN guardarlo: ExecuteCore le asigna el destino y hace el único Save.
        private KBObject CreateByType(KBModel model, string type, string name, string desc, bool temporary)
        {
            switch (type)
            {
                case "Procedure":
                {
                    var o = new Procedure(model);
                    o.Name = name; o.Description = desc;
                    return o;
                }
                case "DataProvider":
                {
                    var o = new DataProvider(model);
                    o.Name = name; o.Description = desc;
                    return o;
                }
                case "Report":
                {
                    var o = Report.Create(model);
                    o.Name = name; o.Description = desc;
                    return o;
                }

                case "Transaction":
                {
                    return BuildTransaction(model, name, desc, temporary, out _);
                }

                case "WebPanel":
                {
                    var o = WebPanel.Create(model);
                    o.Name = name; o.Description = desc;
                    return o;
                }
                case "WorkPanel":
                {
                    var o = WorkPanel.Create(model);
                    o.Name = name; o.Description = desc;
                    return o;
                }
                case "SDPanel":
                {
                    // Panel SD (Smart Devices). Se crea por GUID de tipo: no se referencia Artech.Patterns.WorkWithDevices.
                    var o = KBObject.Create(model, SdPanelTypeId);
                    o.Name = name; o.Description = desc;
                    return o;
                }

                case "SDT":
                {
                    var sdt = SDT.Create(model);
                    sdt.Name = name; sdt.Description = desc;
                    sdt.SDTStructure.Root.AddItem("Item", eDBType.VARCHAR, 50);
                    return sdt;
                }

                case "Domain":
                {
                    var o = new Domain(model);
                    o.Name = name; o.Description = desc;
                    return o;
                }
                case "DataSelector":
                {
                    var o = DataSelector.Create(model);
                    o.Name = name; o.Description = desc;
                    return o;
                }
                case "DataView":
                {
                    var o = DataView.Create(model);
                    o.Name = name; o.Description = desc;
                    return o;
                }
                case "URLRewrite":
                {
#if GX16
                    throw new NotSupportedException(Gx16.Gx16Support.UrlRewriteUnavailable);
#else
                    var o = URLRewrite.Create(model);
                    o.Name = name; o.Description = desc;
                    return o;
#endif
                }
                case "Theme":
                {
                    var o = Theme.Create(model);
                    o.Name = name; o.Description = desc;
                    return o;
                }
                case "Menu":
                {
                    var o = Menu.Create(model);
                    o.Name = name; o.Description = desc;
                    return o;
                }
                case "ExternalObject":
                {
                    var o = ExternalObject.Create(model);
                    o.Name = name; o.Description = desc;
                    return o;
                }
                case "UserControl":
                {
                    var o = UserControl.Create(model);
                    o.Name = name; o.Description = desc;
                    return o;
                }

                case "Folder":
                {
                    var o = Artech.Architecture.Common.Objects.Folder.Create(model);
                    o.Name = name; o.Description = desc;
                    return o;
                }

                case "API":
                {
#if GX16
                    throw new NotSupportedException(Gx16.Gx16Support.ApiObjectsUnavailable);
#else
                    var o = new Artech.Genexus.Common.Objects.API(model);
                    o.Name = name; o.Description = desc;
                    return o;
#endif
                }

                case "Image":
                {
                    // Genera un bitmap 16x16 en memoria (sin archivo externo) y lo carga como Image.
                    using (var bmp = new System.Drawing.Bitmap(16, 16))
                    {
                        using (var g = System.Drawing.Graphics.FromImage(bmp))
                            g.Clear(System.Drawing.Color.CornflowerBlue);
                        var img = Artech.Genexus.Common.Objects.Image.CreateFromBitmap(model, bmp, name + ".png");
                        if (img != null)
                        {
                            img.Name = name;
                            if (!string.IsNullOrWhiteSpace(desc)) img.Description = desc;
                        }
                        return img;
                    }
                }

                case "Module":
                {
                    var root = Artech.Architecture.Common.Objects.Module.GetRoot(model);
                    var mod  = new Artech.Architecture.Common.Objects.Module(model);
                    mod.Name = name; mod.Description = desc;
                    if (root != null)
                        mod.Module = root;
                    return mod;
                }

                default:
                    return null;
            }
        }
    }
}

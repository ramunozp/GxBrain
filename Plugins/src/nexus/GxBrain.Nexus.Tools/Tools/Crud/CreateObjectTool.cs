using System;
using System.Collections.Generic;
using Artech.Architecture.Common.Objects;
using Artech.Genexus.Common;
using Artech.Genexus.Common.Objects;
using GxBrain.Core.Models;
using GxBrain.Nexus.Tools.Tools.Base;
using GxBrain.Nexus.Tools.Tools.Registry;

namespace GxBrain.Nexus.Tools.Tools.Crud
{
    public class CreateObjectTool : KbToolBase
    {
        public override string Name => "create_object";
        public override bool IsReadOnly => false;
        public override bool RequiresDiffApproval => false;

        public override string DescribeAction(IReadOnlyDictionary<string, object> p)
        {
            var type = GetString(p, "objectType");
            var name = GetString(p, "objectName");
            if (!string.IsNullOrEmpty(type) && !string.IsNullOrEmpty(name))
                return "Crear " + type + " " + name;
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
            "Module: se crea bajo el modulo raiz. " +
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

            if (!KbObjectPartRegistry.IsKnownType(type))
                return ToolResult.Fail($"Tipo desconocido: '{type}'.");

            Log.Info($"[Sesion {session.SessionId}] Creando objeto '{type}:{name}' (temporary={temporary}).");

            var model = GetCurrentModel();
            if (model == null)
                return ToolResult.Fail("No hay KB activa en el IDE de GeneXus.");

            var existing = FindObject(model, name, type);
            if (existing != null && !temporary)
                return ToolResult.Fail($"Ya existe un objeto '{type}:{name}' en la KB.");

            string nameLenProperty = (type == "Transaction" || type == "Table")
                ? SignificantTableNameLengthProperty
                : SignificantObjectNameLengthProperty;
            var nameLenError = ValidateNameLength(name, type, model, nameLenProperty);
            if (nameLenError != null)
                return ToolResult.Fail(nameLenError);

            KBObject obj;
            try
            {
                obj = CreateByType(model, type, name, desc, temporary);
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

            return ToolResult.Ok(new
            {
                objectName     = (temporary ? prefix : "") + name,
                objectType     = type,
                description    = desc,
                availableParts = KbObjectPartRegistry.GetParts(type),
                temporary      = temporary
            });
        }

        private KBObject CreateByType(KBModel model, string type, string name, string desc, bool temporary)
        {
            switch (type)
            {
                case "Procedure":
                {
                    var o = new Procedure(model);
                    o.Name = name; o.Description = desc;
                    if (!temporary) o.Save();
                    return o;
                }
                case "DataProvider":
                {
                    var o = new DataProvider(model);
                    o.Name = name; o.Description = desc;
                    if (!temporary) o.Save();
                    return o;
                }
                case "Report":
                {
                    var o = Report.Create(model);
                    o.Name = name; o.Description = desc;
                    if (!temporary) o.Save();
                    return o;
                }

                case "Transaction":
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
                    Artech.Genexus.Common.Objects.Attribute attr = null;
                    if (!temporary)
                        attr = FindObject(model, name + "Id", "Attribute") as Artech.Genexus.Common.Objects.Attribute;
                    if (attr == null)
                    {
                        attr = Artech.Genexus.Common.Objects.Attribute.Create(model);
                        attr.Name        = name + "Id";
                        attr.Description = "Identificador de " + name;
                        if (!temporary) attr.Save();
                    }

                    var trn = Artech.Genexus.Common.Objects.Transaction.Create(model);
                    trn.Name = name; trn.Description = desc;
                    var trnAttr = trn.Structure.Root.AddAttribute(attr);
                    trnAttr.IsKey = true;
                    if (!temporary) trn.Save();
                    return trn;
                }

                case "WebPanel":
                {
                    var o = WebPanel.Create(model);
                    o.Name = name; o.Description = desc;
                    if (!temporary) o.Save();
                    return o;
                }
                case "WorkPanel":
                case "Panel":
                {
                    var o = WorkPanel.Create(model);
                    o.Name = name; o.Description = desc;
                    if (!temporary) o.Save();
                    return o;
                }

                case "SDT":
                {
                    var sdt = SDT.Create(model);
                    sdt.Name = name; sdt.Description = desc;
                    sdt.SDTStructure.Root.AddItem("Item", eDBType.VARCHAR, 50);
                    if (!temporary) sdt.Save();
                    return sdt;
                }

                case "Domain":
                {
                    var o = new Domain(model);
                    o.Name = name; o.Description = desc;
                    if (!temporary) o.Save();
                    return o;
                }
                case "DataSelector":
                {
                    var o = DataSelector.Create(model);
                    o.Name = name; o.Description = desc;
                    if (!temporary) o.Save();
                    return o;
                }
                case "DataView":
                {
                    var o = DataView.Create(model);
                    o.Name = name; o.Description = desc;
                    if (!temporary) o.Save();
                    return o;
                }
                case "URLRewrite":
                {
                    var o = URLRewrite.Create(model);
                    o.Name = name; o.Description = desc;
                    if (!temporary) o.Save();
                    return o;
                }
                case "Theme":
                {
                    var o = Theme.Create(model);
                    o.Name = name; o.Description = desc;
                    if (!temporary) o.Save();
                    return o;
                }
                case "Menu":
                {
                    var o = Menu.Create(model);
                    o.Name = name; o.Description = desc;
                    if (!temporary) o.Save();
                    return o;
                }
                case "ExternalObject":
                {
                    var o = ExternalObject.Create(model);
                    o.Name = name; o.Description = desc;
                    if (!temporary) o.Save();
                    return o;
                }
                case "UserControl":
                {
                    var o = UserControl.Create(model);
                    o.Name = name; o.Description = desc;
                    if (!temporary) o.Save();
                    return o;
                }

                case "Folder":
                {
                    var o = Artech.Architecture.Common.Objects.Folder.Create(model);
                    o.Name = name; o.Description = desc;
                    if (!temporary) o.Save();
                    return o;
                }

                case "API":
                {
                    var o = new Artech.Genexus.Common.Objects.API(model);
                    o.Name = name; o.Description = desc;
                    if (!temporary) o.Save();
                    return o;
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
                            if (!temporary) img.Save();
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
                    if (!temporary) mod.Save();
                    return mod;
                }

                default:
                    return null;
            }
        }
    }
}

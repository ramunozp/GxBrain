using System;
using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Interfaces;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using GxBrain.Nexus.Plugin.Mcp.Execution;
using GxBrain.Sentinel.Execution;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    /// <summary>
    /// Atributos en planes: el deshacer borra los atributos que creó el plan (después de las Transactions que
    /// los usan) y nunca uno preexistente; el DryRun valida un cambio sobre un atributo sin "temporal" (antes
    /// fallaba con "Tipo desconocido: 'Attribute'").
    /// </summary>
    [TestFixture]
    public class AttributeRollbackTests
    {
        private static readonly SessionContext Session = new SessionContext("test-attr", "Data Source=test");

        // KB simulada: objetos y atributos por nombre. Una Transaction "usa" sus atributos: delete_object de un
        // atributo falla mientras alguna Transaction viva lo tenga (como GeneXus).
        private sealed class FakeKb : IGxToolsWrapper
        {
            public readonly List<(string tool, Dictionary<string, object> pars)> Calls = new List<(string, Dictionary<string, object>)>();
            public readonly HashSet<string> Objects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly HashSet<string> Attributes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, HashSet<string>> _trnAttrs = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            public string FailTool;
            public readonly HashSet<string> FailOnceDelete = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public Action<string> AfterInvoke;

            public ToolResult Invoke(string toolName, Dictionary<string, object> p, SessionContext session)
            {
                var result = InvokeCore(toolName, p);
                AfterInvoke?.Invoke(toolName);
                return result;
            }

            private ToolResult InvokeCore(string toolName, Dictionary<string, object> p)
            {
                Calls.Add((toolName, new Dictionary<string, object>(p)));
                if (toolName == FailTool) return ToolResult.Fail("falla simulada");
                string name = Get(p, "objectName"), type = Get(p, "objectType");
                switch (toolName)
                {
                    case "create_object":
                        if (type == "Attribute") return ToolResult.Fail("Tipo desconocido: 'Attribute'.");
                        Objects.Add(name);
                        if (type == "Transaction")
                        {
                            Attributes.Add(name + "Id");
                            _trnAttrs[name] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { name + "Id" };
                        }
                        return ToolResult.Ok(new { created = name });
                    case "add_transaction_attribute":
                    {
                        var attr = Get(p, "attributeName");
                        // Como GeneXus: sin dataType, el atributo tiene que existir ya como global.
                        if (string.IsNullOrWhiteSpace(Get(p, "dataType")) && !Attributes.Contains(attr))
                            return ToolResult.Fail($"Atributo global '{attr}' no encontrado en la KB.");
                        bool created = Attributes.Add(attr);
                        if (_trnAttrs.TryGetValue(name, out var set)) set.Add(attr);
                        return ToolResult.Ok(new { attributeName = attr, attributeCreated = created });
                    }
                    case "remove_transaction_attribute":
                        if (p.ContainsKey("checkOnly"))
                            return ToolResult.Ok(new { present = _trnAttrs.TryGetValue(name, out var s3) && s3.Contains(Get(p, "attributeName")) });
                        if (_trnAttrs.TryGetValue(name, out var s2)) s2.Remove(Get(p, "attributeName"));
                        return ToolResult.Ok(new { removed = true });
                    case "delete_object":
                        if (FailOnceDelete.Remove(name)) return ToolResult.Fail($"'{name}' está en uso.");
                        if (type == "Attribute")
                        {
                            if (_trnAttrs.Values.Any(v => v.Contains(name))) return ToolResult.Fail($"'{name}' está en uso.");
                            Attributes.Remove(name);
                        }
                        else { Objects.Remove(name); _trnAttrs.Remove(name); }
                        return ToolResult.Ok(new { deleted = name });
                    case "check_object_exists":
                        bool exists = type == "Attribute" ? Attributes.Contains(name) : (Objects.Contains(name) || Attributes.Contains(name));
                        string resolved = Attributes.Contains(name) && !Objects.Contains(name) ? "Attribute" : "Transaction";
                        return ToolResult.Ok(new { exists, objectType = exists ? resolved : "unknown" });
                    default:
                        return ToolResult.Ok(new { ok = true });
                }
            }

            public void AddExistingTransaction(string trn, params string[] attrs)
            {
                Objects.Add(trn);
                _trnAttrs[trn] = new HashSet<string>(attrs, StringComparer.OrdinalIgnoreCase);
                foreach (var a in attrs) Attributes.Add(a);
            }

            private static string Get(Dictionary<string, object> p, string k) => p.TryGetValue(k, out var v) ? v?.ToString() : null;
            public IEnumerable<string> GetAvailableToolNames() => new[] { "create_object", "add_transaction_attribute", "update_object_property",
                "remove_transaction_attribute", "delete_object", "check_object_exists" };
            public IEnumerable<ToolSchema> GetToolSchemas() => new List<ToolSchema>();
            public bool IsWriteTool(string toolName) => true;
            public IKbTool GetTool(string toolName) => null;
        }

        private static ToolCallEntry A(string tool, params (string k, object v)[] ps)
            => new ToolCallEntry { Tool = tool, Parameters = ps.ToDictionary(x => x.k, x => x.v) };

        private static ToolCallEntry CreateTrn(string n) => A("create_object", ("objectName", n), ("objectType", "Transaction"), ("description", "d"));
        private static ToolCallEntry AddAttr(string trn, string attr) => A("add_transaction_attribute",
            ("objectName", trn), ("objectType", "Transaction"), ("attributeName", attr), ("dataType", "VarChar"), ("description", "d"), ("columnTitle", "t"));

        [Test]
        public void Rollback_DeTransaccionNueva_BorraTambienSusAtributosYLaClave()
        {
            var kb = new FakeKb();
            var rollback = new RollbackManager();
            var r = new ExecutionEngine(kb, rollback).Execute(Session, new List<ToolCallEntry>
                { CreateTrn("Cliente"), AddAttr("Cliente", "ClienteNombre") });
            Assert.That(r.Success, Is.True, r.Error);

            rollback.RollbackAll(Session, kb);

            Assert.That(kb.Objects, Does.Not.Contain("Cliente"));
            Assert.That(kb.Attributes, Does.Not.Contain("ClienteId"), "la clave automática quedó suelta");
            Assert.That(kb.Attributes, Does.Not.Contain("ClienteNombre"), "el atributo agregado quedó suelto");
        }

        [Test]
        public void Rollback_NoBorraAtributosQueYaExistian()
        {
            var kb = new FakeKb();
            kb.Attributes.Add("PaisId");                     // atributo global preexistente
            var rollback = new RollbackManager();
            new ExecutionEngine(kb, rollback).Execute(Session, new List<ToolCallEntry> { CreateTrn("Cliente"), AddAttr("Cliente", "PaisId") });

            rollback.RollbackAll(Session, kb);

            Assert.That(kb.Attributes, Does.Contain("PaisId"));
            Assert.That(kb.Calls.Any(c => c.tool == "delete_object" && Equals(c.pars["objectName"], "PaisId")), Is.False);
        }

        [Test]
        public void Rollback_EnTransaccionExistente_SacaElAtributoYLoBorra()
        {
            var kb = new FakeKb();
            kb.AddExistingTransaction("Pais", "PaisId");
            var rollback = new RollbackManager();
            new ExecutionEngine(kb, rollback).Execute(Session, new List<ToolCallEntry> { AddAttr("Pais", "PaisIso") });

            rollback.RollbackAll(Session, kb);

            Assert.That(kb.Objects, Does.Contain("Pais"));
            Assert.That(kb.Attributes, Does.Not.Contain("PaisIso"));
            Assert.That(kb.Attributes, Does.Contain("PaisId"));
        }

        [Test]
        public void Rollback_AtributoGlobalPreexistente_SeSacaDeLaTransaccionSinBorrarlo()
        {
            var kb = new FakeKb();
            kb.AddExistingTransaction("Pais", "PaisId");
            kb.Attributes.Add("MonedaId");
            var rollback = new RollbackManager();
            new ExecutionEngine(kb, rollback).Execute(Session, new List<ToolCallEntry> { AddAttr("Pais", "MonedaId") });

            rollback.RollbackAll(Session, kb);

            Assert.That(kb.Calls.Any(c => c.tool == "remove_transaction_attribute" && !c.pars.ContainsKey("checkOnly")), Is.True);
            Assert.That(kb.Attributes, Does.Contain("MonedaId"));
        }

        [Test]
        public void Rollback_AtributoQueYaEstabaEnLaTransaccion_NoSeSaca()
        {
            var kb = new FakeKb();
            kb.AddExistingTransaction("Pais", "PaisId", "PaisNombre");
            var rollback = new RollbackManager();
            new ExecutionEngine(kb, rollback).Execute(Session, new List<ToolCallEntry> { AddAttr("Pais", "PaisNombre") });

            rollback.RollbackAll(Session, kb);

            Assert.That(kb.Calls.Any(c => c.tool == "remove_transaction_attribute" && !c.pars.ContainsKey("checkOnly")), Is.False);
        }

        [Test]
        public void FalloAMitadDePlan_ElRollbackLocalNoDejaAtributos()
        {
            var kb = new FakeKb { FailTool = "update_object_property" };
            var r = new ExecutionEngine(kb, new RollbackManager()).Execute(Session, new List<ToolCallEntry>
            {
                CreateTrn("Cliente"), AddAttr("Cliente", "ClienteNombre"),
                A("update_object_property", ("objectName", "ClienteId"), ("propertyName", "Length"), ("propertyValue", "10"))
            });

            Assert.That(r.Success, Is.False);
            Assert.That(kb.Attributes, Is.Empty, "quedaron atributos sueltos: " + string.Join(", ", kb.Attributes));
        }

        [Test]
        public void RollbackManager_EntradasDiferidas_CorrenAlFinal()
        {
            var kb = new FakeKb();
            var rollback = new RollbackManager();
            rollback.Push(new RollbackEntry { Tool = "delete_object", Deferred = true, Parameters = new Dictionary<string, object> { { "objectName", "X" }, { "objectType", "Attribute" } } });
            rollback.Push(new RollbackEntry { Tool = "delete_object", Parameters = new Dictionary<string, object> { { "objectName", "T" }, { "objectType", "Transaction" } } });
            rollback.Push(new RollbackEntry { Tool = "remove_transaction_attribute", Parameters = new Dictionary<string, object> { { "objectName", "T" }, { "attributeName", "X" } } });

            Assert.That(rollback.RollbackAll(Session, kb), Is.EqualTo(3));
            var order = kb.Calls.Select(c => c.tool + ":" + c.pars["objectName"]).ToList();
            Assert.That(order, Is.EqualTo(new[] { "remove_transaction_attribute:T", "delete_object:T", "delete_object:X" }));
        }

        [TestCase("Attribute")]
        [TestCase(null)]
        public void DryRun_CambioDePropiedadEnClaveDeTransaccionNueva_ValidaSinTemporalDeAtributo(string objectType)
        {
            var kb = new FakeKb();
            var update = A("update_object_property", ("objectName", "ClienteId"), ("propertyName", "Length"), ("propertyValue", "10"));
            if (objectType != null) update.Parameters["objectType"] = objectType;

            var r = new DryRunEngine(kb).ValidateStrong(Session, new List<ToolCallEntry> { CreateTrn("Cliente"), update });

            Assert.That(r.Executable, Is.True, string.Join(" | ", r.Errores));
            Assert.That(kb.Calls.Any(c => c.tool == "create_object" && Equals(c.pars["objectType"], "Attribute")), Is.False,
                "el DryRun intentó crear un atributo temporal");
        }

        // Una transacción usa como referencia (sin dataType) la clave de otra transacción NUEVA del mismo plan.
        [Test]
        public void DryRun_ClaveDeOtraTransaccionNuevaDelPlan_SeVeEnElSandbox()
        {
            var kb = new FakeKb();
            var r = new DryRunEngine(kb).ValidateStrong(Session, new List<ToolCallEntry>
            {
                CreateTrn("Grupo"), AddAttr("Grupo", "GrupoNombre"),
                CreateTrn("Item"),
                A("add_transaction_attribute", ("objectName", "Item"), ("objectType", "Transaction"), ("attributeName", "GrupoId")),
                A("add_transaction_attribute", ("objectName", "Item"), ("objectType", "Transaction"), ("attributeName", "GrupoNombre"))
            });

            Assert.That(r.Executable, Is.True, string.Join(" | ", r.Errores));
        }

        // Mover a un módulo un SubType Group que crea el mismo plan: no se arma temporal con create_object.
        [Test]
        public void DryRun_SubtypeGroupDelPlan_SeValidaSinTemporal()
        {
            var kb = new FakeKb();
            var r = new DryRunEngine(kb).ValidateStrong(Session, new List<ToolCallEntry>
            {
                A("create_subtype_group", ("groupName", "Rol"), ("description", "d"), ("subtypes", "RolUsuarioId:UsuarioId")),
                A("move_object_to_folder", ("objectName", "Rol"), ("objectType", "Group"), ("targetFolder", "Modulo"))
            });

            Assert.That(kb.Calls.Any(c => c.tool == "create_object" && Equals(c.pars["objectType"], "Group")), Is.False,
                "el DryRun intentó crear un temporal del SubType Group");
            Assert.That(string.Join(" ", r.Errores), Does.Not.Contain("create_subtype_group("));
        }

        // Un plan que solo borra (por ejemplo, un índice suelto) no arma temporal: basta con que el objeto exista.
        [Test]
        public void DryRun_SoloBorrar_NoCreaTemporal_YExigeQueExista()
        {
            var kb = new FakeKb();
            kb.Objects.Add("IndiceSuelto");
            var del = A("delete_object", ("objectName", "IndiceSuelto"), ("objectType", "Index"), ("confirm", true));

            var ok = new DryRunEngine(kb).ValidateStrong(Session, new List<ToolCallEntry> { del });
            var missing = new DryRunEngine(kb).ValidateStrong(Session, new List<ToolCallEntry>
                { A("delete_object", ("objectName", "NoExiste"), ("objectType", "Index"), ("confirm", true)) });

            Assert.That(ok.Executable, Is.True, string.Join(" | ", ok.Errores));
            Assert.That(kb.Calls.Any(c => c.tool == "create_object"), Is.False, "el DryRun armó un temporal para un borrado");
            Assert.That(missing.Executable, Is.False);
        }

        [Test]
        public void DryRun_AtributoQueNoExisteNiCreaElPlan_SeRechaza()
        {
            var kb = new FakeKb();
            var r = new DryRunEngine(kb).ValidateStrong(Session, new List<ToolCallEntry>
                { A("update_object_property", ("objectName", "NoExiste"), ("objectType", "Attribute"), ("propertyName", "Length"), ("propertyValue", "10")) });

            Assert.That(r.Executable, Is.False);
            Assert.That(string.Join(" ", r.Errores), Does.Contain("NoExiste"));
        }

        private static void AssertSinTemporales(FakeKb kb)
        {
            var restos = kb.Objects.Concat(kb.Attributes).Where(n => n.StartsWith("GxBTmp_", StringComparison.OrdinalIgnoreCase)).ToList();
            Assert.That(restos, Is.Empty, "quedaron temporales: " + string.Join(", ", restos));
        }

        [Test]
        public void DryRun_NoDejaAtributosTemporales()
        {
            var kb = new FakeKb();
            var r = new DryRunEngine(kb).ValidateStrong(Session, new List<ToolCallEntry>
            {
                CreateTrn("Grupo"), AddAttr("Grupo", "GrupoNombre"),
                CreateTrn("Item"),
                A("add_transaction_attribute", ("objectName", "Item"), ("objectType", "Transaction"), ("attributeName", "GrupoId"))
            });

            Assert.That(r.Executable, Is.True, string.Join(" | ", r.Errores));
            AssertSinTemporales(kb);
        }

        [Test]
        public void DryRun_BorradoDeAtributoQueFallaLaPrimeraVez_SeReintenta()
        {
            var kb = new FakeKb();
            // La limpieza proactiva previa también intenta borrar la clave: la falla se arma recién al crear.
            kb.AfterInvoke = tool => { if (tool == "create_object") { kb.FailOnceDelete.Add("GxBTmp_ClienteId"); kb.AfterInvoke = null; } };

            new DryRunEngine(kb).ValidateStrong(Session, new List<ToolCallEntry> { CreateTrn("Cliente"), AddAttr("Cliente", "ClienteNombre") });

            Assert.That(kb.FailOnceDelete, Is.Empty, "la falla simulada no llegó a ejercitarse");
            AssertSinTemporales(kb);
        }

        [Test]
        public void DryRun_AtributoEnTransaccionExistente_NoEscribeElAtributoReal()
        {
            var kb = new FakeKb();
            kb.AddExistingTransaction("Pais", "PaisId");

            var r = new DryRunEngine(kb).ValidateStrong(Session, new List<ToolCallEntry> { AddAttr("Pais", "PaisIso") });

            Assert.That(r.Executable, Is.True, string.Join(" | ", r.Errores));
            Assert.That(kb.Attributes, Does.Not.Contain("PaisIso"), "se escribió el atributo real al validar");
            AssertSinTemporales(kb);
        }

        [Test]
        public void DryRun_ModificacionQueNoValida_NoDejaTemporales()
        {
            var kb = new FakeKb { FailTool = "add_transaction_attribute" };
            kb.AddExistingTransaction("Pais", "PaisId");

            var r = new DryRunEngine(kb).ValidateStrong(Session, new List<ToolCallEntry> { AddAttr("Pais", "PaisIso") });

            Assert.That(r.Executable, Is.False);
            AssertSinTemporales(kb);
        }

        [Test]
        public void DryRun_Cancelado_LimpiaLosTemporalesYRelanza()
        {
            var kb = new FakeKb();
            var cts = new System.Threading.CancellationTokenSource();
            kb.AfterInvoke = tool => { if (tool == "add_transaction_attribute") cts.Cancel(); };
            var plan = new List<ToolCallEntry>
                { CreateTrn("Cliente"), AddAttr("Cliente", "ClienteNombre"), AddAttr("Cliente", "ClienteCorreo") };

            Assert.Throws<OperationCanceledException>(() => new DryRunEngine(kb).ValidateStrong(Session, plan, null, cts.Token));
            AssertSinTemporales(kb);
        }

        [Test]
        public void Attribute_EsUnTipoConocido_YCreateObjectRedirige()
        {
            Assert.That(GxBrain.Nexus.Tools.Tools.Registry.KbObjectPartRegistry.IsKnownType("Attribute"), Is.True);
            var r = new GxBrain.Nexus.Tools.Tools.Crud.CreateObjectTool().Execute(Session, new Dictionary<string, object>
                { { "objectName", "ClienteEmail" }, { "objectType", "Attribute" }, { "description", "Correo" } });
            Assert.That(r.Success, Is.False);
            Assert.That(r.Error, Does.Contain("add_transaction_attribute"));
        }

        [Test]
        public void NamesCreatedByPlan_IncluyeClaveAutomaticaYAtributosAgregados()
        {
            var names = ActionTarget.NamesCreatedByPlan(new[] { CreateTrn("Cliente"), AddAttr("Cliente", "ClienteNombre") });
            Assert.That(names, Is.EquivalentTo(new[] { "Cliente", "ClienteId", "ClienteNombre" }));
        }
    }
}

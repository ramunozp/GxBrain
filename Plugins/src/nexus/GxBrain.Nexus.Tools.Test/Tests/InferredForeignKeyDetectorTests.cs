using System.Collections.Generic;
using System.Linq;
using GxBrain.Core.Models;
using GxBrain.Core.Tools;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    [TestFixture]
    public class InferredForeignKeyDetectorTests
    {
        private static ToolCallEntry Act(string tool, params string[] pairs)
        {
            var p = new Dictionary<string, object>();
            for (int i = 0; i < pairs.Length; i += 2) p[pairs[i]] = pairs[i + 1];
            return new ToolCallEntry { Tool = tool, Parameters = p };
        }

        private static ToolCallEntry Trn(string name)
            => Act("create_object", "objectName", name, "objectType", "Transaction");

        private static ToolCallEntry Attr(string trn, string attr, string key = "false", string level = "0")
            => Act("add_transaction_attribute", "objectName", trn, "objectType", "Transaction",
                "attributeName", attr, "isPrimaryKey", key, "levelIndex", level);

        private static List<InferredForeignKey> Review(FkModel existing, params ToolCallEntry[] actions)
            => InferredForeignKeyReview.Review(existing, actions);

        [TestCase(false, 0)]
        [TestCase(true, 1)]
        public void AtributoExistente_MandaLoQueDiceLaKb(bool inferredInKb, int warnings)
        {
            var existing = new FkModel();
            InferredForeignKeyPlan.Apply(existing, new[]
            {
                Trn("Account"), Trn("Lead"), Attr("Lead", "AccountId"),
                Trn("Deal"), Attr("Deal", "LeadId"), Attr("Deal", "AccountId")
            });
            existing.Transactions["Deal"].Levels[0].Find("AccountId").IsInferred = inferredInKb;

            var result = Review(existing, Attr("Deal", "DealNote"));

            Assert.That(result, Has.Count.EqualTo(warnings));
        }

        [Test]
        public void FkSimple_SinAviso()
        {
            var result = Review(new FkModel(), Trn("Country"), Trn("Customer"), Attr("Customer", "CountryId"));
            Assert.That(result, Is.Empty);
        }

        [Test]
        public void FkRedundantePorOtraFk_Avisa()
        {
            var result = Review(new FkModel(), Trn("Account"), Trn("Lead"), Attr("Lead", "AccountId"),
                Trn("Deal"), Attr("Deal", "LeadId"), Attr("Deal", "AccountId"));

            Assert.That(result.Single().Transaction, Is.EqualTo("Deal"));
            Assert.That(result.Single().Attribute, Is.EqualTo("AccountId"));
            Assert.That(result.Single().ToWarning(), Does.Contain("LeadId → Lead").And.Contain("subtipo"));
        }

        [Test]
        public void CadenaDeDosSaltos_Avisa()
        {
            var result = Review(new FkModel(), Trn("Country"), Trn("City"), Attr("City", "CountryId"),
                Trn("Store"), Attr("Store", "CityId"), Trn("Sale"), Attr("Sale", "StoreId"), Attr("Sale", "CountryId"));

            Assert.That(result.Single().Via, Is.EqualTo("StoreId → Store → CityId → City"));
        }

        [Test]
        public void ConSubtipo_SinAviso()
        {
            var result = Review(new FkModel(), Trn("Account"), Trn("Lead"), Attr("Lead", "AccountId"),
                Act("create_subtype_group", "groupName", "DealAccount", "subtypes", "DealAccountId:AccountId"),
                Trn("Deal"), Attr("Deal", "LeadId"), Attr("Deal", "DealAccountId"));

            Assert.That(result, Is.Empty);
        }

        [Test]
        public void IntermediaExistenteEnLaKb_Avisa()
        {
            var existing = new FkModel();
            InferredForeignKeyPlan.Apply(existing, new[] { Trn("Account"), Trn("Lead"), Attr("Lead", "AccountId") });

            var result = Review(existing, Trn("Deal"), Attr("Deal", "LeadId"), Attr("Deal", "AccountId"));

            Assert.That(result.Single().Attribute, Is.EqualTo("AccountId"));
        }

        [Test]
        public void CambioQueVuelveInferidoUnAtributoDeOtraTransaction_Avisa()
        {
            var existing = new FkModel();
            InferredForeignKeyPlan.Apply(existing, new[]
            {
                Trn("Account"), Trn("Lead"), Trn("Deal"), Attr("Deal", "LeadId"), Attr("Deal", "AccountId")
            });

            var result = Review(existing, Attr("Lead", "AccountId"));

            Assert.That(result.Single().Transaction, Is.EqualTo("Deal"));
        }

        [Test]
        public void RedundanciaPreexistenteAjenaAlPlan_NoSeRepite()
        {
            var existing = new FkModel();
            InferredForeignKeyPlan.Apply(existing, new[]
            {
                Trn("Account"), Trn("Lead"), Attr("Lead", "AccountId"),
                Trn("Deal"), Attr("Deal", "LeadId"), Attr("Deal", "AccountId")
            });

            Assert.That(Review(existing, Trn("Product")), Is.Empty);
        }

        [Test]
        public void SubnivelRepiteFkAlcanzablePorLaCabecera_Avisa()
        {
            var result = Review(new FkModel(), Trn("Account"), Trn("Lead"), Attr("Lead", "AccountId"),
                Trn("Order"), Attr("Order", "LeadId"),
                Act("add_transaction_level", "objectName", "Order", "levelName", "Line", "keyAttributeName", "LineId"),
                Attr("Order", "AccountId", level: "1"));

            Assert.That(result.Single().LevelIndex, Is.EqualTo(1));
        }

        [Test]
        public void FkCompuesta_SusAtributosNoSeMarcan()
        {
            var result = Review(new FkModel(), Trn("Country"),
                Act("add_transaction_level", "objectName", "Country", "levelName", "City", "keyAttributeName", "CityId"),
                Trn("Store"), Attr("Store", "CountryId"), Attr("Store", "CityId"));

            Assert.That(result, Is.Empty);
        }

        private static ToolCallEntry Subtypes(string pairs)
            => Act("create_subtype_group", "groupName", "Grupo", "subtypes", pairs);

        [Test]
        public void CaminoQueEmpiezaEnSubtipo_Avisa()
        {
            // Atributos del plan real (ensayo 17).
            var existing = new FkModel();
            InferredForeignKeyPlan.Apply(existing, new[] { Trn("Cliente"), Trn("Vendedor") });

            var result = Review(existing,
                Trn("Oportunidad"), Attr("Oportunidad", "OportunidadTitulo"), Attr("Oportunidad", "ClienteId"),
                Attr("Oportunidad", "VendedorId"),
                Subtypes("ActOportunidadId:OportunidadId, ActOportunidadTitulo:OportunidadTitulo, ActOportunidadCliId:ClienteId"),
                Trn("Actividad"), Attr("Actividad", "ClienteId"), Attr("Actividad", "ActOportunidadId"),
                Attr("Actividad", "ActOportunidadTitulo"), Attr("Actividad", "ActOportunidadCliId"),
                Attr("Actividad", "VendedorId"));

            Assert.That(result.Select(f => f.Attribute), Is.EquivalentTo(new[] { "ClienteId", "VendedorId" }));
            Assert.That(result.Select(f => f.Via), Is.All.EqualTo("ActOportunidadId → Oportunidad"));
            Assert.That(result[0].ToWarning(), Does.Contain("puede quedar inferido"));
        }

        [Test]
        public void SubtipoDeSubtipo_Avisa()
        {
            var result = Review(new FkModel(), Trn("Seller"), Trn("Deal"), Attr("Deal", "SellerId"),
                Subtypes("TaskDealId:DealId, FollowDealId:TaskDealId"),
                Trn("Follow"), Attr("Follow", "FollowDealId"), Attr("Follow", "SellerId"));

            Assert.That(result.Single().Via, Is.EqualTo("FollowDealId → Deal"));
        }

        [Test]
        public void ClavesPropiasEnSubtipo_SoloAvisaLaQueRepiteElNombre()
        {
            // Diseño del ensayo 16.
            var result = Review(new FkModel(), Trn("Cliente"), Trn("Vendedor"), Trn("Oportunidad"),
                Attr("Oportunidad", "ClienteId"), Attr("Oportunidad", "VendedorId"),
                Subtypes("ActividadClienteId:ClienteId, ActividadVendedorId:VendedorId"),
                Trn("Actividad"), Attr("Actividad", "ActividadClienteId"), Attr("Actividad", "ActividadVendedorId"),
                Attr("Actividad", "OportunidadId"), Attr("Actividad", "ClienteId"));

            var warning = result.Single();
            Assert.That(warning.Attribute, Is.EqualTo("ClienteId"));
            Assert.That(warning.ToWarning(), Does.Contain("quedará inferido"));
        }

        [Test]
        public void DosSubtiposDeLaMismaClaveYLaClaveDirecta_SinAviso()
        {
            var result = Review(new FkModel(), Trn("Airport"),
                Subtypes("OriginAirportId:AirportId, TargetAirportId:AirportId"),
                Trn("Flight"), Attr("Flight", "OriginAirportId"), Attr("Flight", "TargetAirportId"),
                Attr("Flight", "AirportId"));

            Assert.That(result, Is.Empty);
        }

        [Test]
        public void SubtipoRecursivoDeLaPropiaClave_SinAviso()
        {
            var result = Review(new FkModel(), Trn("Area"), Subtypes("BossId:EmployeeId"),
                Trn("Employee"), Attr("Employee", "BossId"), Attr("Employee", "AreaId"),
                Trn("Task"), Attr("Task", "EmployeeId"), Attr("Task", "TaskBossId"));

            Assert.That(result, Is.Empty);
        }

        [Test]
        public void ClaveCompuestaConUnAtributoEnSubtipo_Avisa()
        {
            var result = Review(new FkModel(), Trn("Store"), Trn("Currency"),
                Act("add_transaction_level", "objectName", "Store", "levelName", "Price", "keyAttributeName", "ItemId"),
                Attr("Store", "CurrencyId", level: "1"),
                Subtypes("SaleStoreId:StoreId"),
                Trn("Sale"), Attr("Sale", "SaleStoreId"), Attr("Sale", "ItemId"), Attr("Sale", "CurrencyId"));

            Assert.That(result.Single().Attribute, Is.EqualTo("CurrencyId"));
            Assert.That(result.Single().Via, Is.EqualTo("ItemId+SaleStoreId → Store"));
        }

        [Test]
        public void PlanSinCambiosDeEstructura_NoAplica()
        {
            Assert.That(InferredForeignKeyPlan.ChangesStructure(new[] { Act("add_rule", "objectName", "Deal") }), Is.False);
        }
    }
}

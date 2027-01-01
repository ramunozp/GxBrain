using System.Collections.Generic;
using GxBrain.Nexus.Tools.Tools.Parts;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Tests
{
    /// <summary>Texto pedido para una propiedad de lista -> valor interno.</summary>
    [TestFixture]
    public class PropertyChoiceResolverTests
    {
        // Lista genérica: valor interno y texto visible.
        private static readonly IReadOnlyList<PropertyChoiceResolver.Choice> Choices = new List<PropertyChoiceResolver.Choice>
        {
            new PropertyChoiceResolver.Choice(0, "Combo Box"),
            new PropertyChoiceResolver.Choice(1, "Radio Button"),
            new PropertyChoiceResolver.Choice(2, "Edit")
        };

        [Test]
        public void TextoVisibleExacto_DevuelveValorInterno()
        {
            Assert.That(PropertyChoiceResolver.TryResolve("Combo Box", Choices, out var value), Is.True);
            Assert.That(value, Is.EqualTo(0));
        }

        [Test]
        public void TextoSinEspaciosNiMayusculas_DevuelveValorInterno()
        {
            Assert.That(PropertyChoiceResolver.TryResolve("combobox", Choices, out var value), Is.True);
            Assert.That(value, Is.EqualTo(0));
            Assert.That(PropertyChoiceResolver.TryResolve("  RADIO button ", Choices, out var radio), Is.True);
            Assert.That(radio, Is.EqualTo(1));
        }

        [Test]
        public void Numero_DevuelveValorInterno()
        {
            Assert.That(PropertyChoiceResolver.TryResolve("2", Choices, out var value), Is.True);
            Assert.That(value, Is.EqualTo(2));
        }

        [Test]
        public void TextoInexistente_RechazaYListaLosValoresValidos()
        {
            Assert.That(PropertyChoiceResolver.TryResolve("No existe", Choices, out var value), Is.False);
            Assert.That(value, Is.Null);

            var message = PropertyChoiceResolver.InvalidMessage("ControlType", "No existe", Choices);
            Assert.That(message, Does.Contain("'Combo Box' (0)"));
            Assert.That(message, Does.Contain("'Radio Button' (1)"));
            Assert.That(message, Does.Contain("'Edit' (2)"));
        }

        [Test]
        public void TextoVacio_Rechaza()
        {
            Assert.That(PropertyChoiceResolver.TryResolve("", Choices, out _), Is.False);
            Assert.That(PropertyChoiceResolver.TryResolve("   ", Choices, out _), Is.False);
            Assert.That(PropertyChoiceResolver.TryResolve(null, Choices, out _), Is.False);
        }

        [Test]
        public void ListaVacia_Rechaza()
        {
            Assert.That(PropertyChoiceResolver.TryResolve("Edit", new List<PropertyChoiceResolver.Choice>(), out _), Is.False);
        }
    }
}

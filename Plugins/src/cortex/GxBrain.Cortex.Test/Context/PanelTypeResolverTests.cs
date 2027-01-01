using GxBrain.Core.Models;
using GxBrain.Cortex.Context;
using NUnit.Framework;

namespace GxBrain.Cortex.Test.Context
{
    [TestFixture]
    public class PanelTypeResolverTests
    {
        [TestCase(PlatformKind.Web, "WebPanel")]
        [TestCase(PlatformKind.Win, "WorkPanel")]
        [TestCase(PlatformKind.SmartDevices, "SDPanel")]
        [TestCase(PlatformKind.Other, "WorkPanel")]
        [TestCase(PlatformKind.Unknown, "WorkPanel")]
        public void Resolve_SegunGeneradorPrincipal(PlatformKind primary, string expected)
        {
            var profile = new PlatformProfile(primary);
            Assert.That(PanelTypeResolver.Resolve(profile).TypeName, Is.EqualTo(expected));
        }

        [Test]
        public void Resolve_SinPerfil_ConservaWorkPanel()
        {
            var r = PanelTypeResolver.Resolve(null);
            Assert.That(r.TypeName, Is.EqualTo("WorkPanel"));
            StringAssert.Contains("no se detectó", r.Reason);
        }

        [Test]
        public void Resolve_VariasPlataformas_GanaLaPrincipalYLoDice()
        {
            var profile = new PlatformProfile(PlatformKind.Web, new[] { PlatformKind.Web, PlatformKind.Win, PlatformKind.SmartDevices });
            var r = PanelTypeResolver.Resolve(profile);
            Assert.That(r.TypeName, Is.EqualTo("WebPanel"));
            StringAssert.Contains("Web", r.Reason);
            StringAssert.Contains("Win", r.Reason);
            StringAssert.Contains("Smart Devices", r.Reason);
        }

        [Test]
        public void PlatformProfile_SecundariasSinPrincipalNiDuplicados()
        {
            var profile = new PlatformProfile(PlatformKind.Win,
                new[] { PlatformKind.Win, PlatformKind.Web, PlatformKind.Web, PlatformKind.Unknown });
            Assert.That(profile.Primary, Is.EqualTo(PlatformKind.Win));
            Assert.That(profile.Secondary, Is.EqualTo(new[] { PlatformKind.Web }));
        }

        [Test]
        public void ResolveRequested_Panel_SeResuelveSegunPlataforma()
        {
            string reason;
            var type = PanelTypeResolver.ResolveRequested("panel", new PlatformProfile(PlatformKind.Web), out reason);
            Assert.That(type, Is.EqualTo("WebPanel"));
            Assert.That(reason, Is.Not.Null.And.Not.Empty);
        }

        [TestCase("WebPanel")]
        [TestCase("WorkPanel")]
        [TestCase("SDPanel")]
        [TestCase("Procedure")]
        public void ResolveRequested_TiposExplicitos_NoSeReinterpretan(string requested)
        {
            string reason;
            // Aun con plataforma Smart Devices, un tipo explícito se devuelve tal cual.
            var type = PanelTypeResolver.ResolveRequested(requested, new PlatformProfile(PlatformKind.SmartDevices), out reason);
            Assert.That(type, Is.EqualTo(requested));
            Assert.That(reason, Is.Null);
        }

        [Test]
        public void Describe_IndicaPlataformaYQueEsPanel()
        {
            var line = PanelTypeResolver.Describe(new PlatformProfile(PlatformKind.Web, new[] { PlatformKind.Win }));
            StringAssert.Contains("Plataforma de la KB: Web (principal)", line);
            StringAssert.Contains("también: Win", line);
            StringAssert.Contains("'panel' sin más detalle = Web Panel (WebPanel)", line);
        }

        [Test]
        public void Describe_SinPerfil_EsNull()
        {
            Assert.That(PanelTypeResolver.Describe(null), Is.Null);
        }

        [Test]
        public void SystemPromptBuilder_IncluyePlatformLine()
        {
            var line = PanelTypeResolver.Describe(new PlatformProfile(PlatformKind.SmartDevices));
            var prompt = SystemPromptBuilder.Build(new SystemPromptOptions { PlatformLine = line });
            StringAssert.Contains("Plataforma de la KB: Smart Devices (principal)", prompt);
            StringAssert.Contains("Panel SD", prompt);

            var sin = SystemPromptBuilder.Build(new SystemPromptOptions());
            StringAssert.DoesNotContain("Plataforma de la KB", sin);
        }
    }
}

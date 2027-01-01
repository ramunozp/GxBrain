using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using GxBrain.Nexus.Connect.Update;
using NUnit.Framework;

namespace GxBrain.Nexus.Tools.Test.Mcp
{
    [TestFixture]
    public class UpdateInstallerTests
    {
        private string _root, _packages, _updates;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "gxbrain-update-" + Guid.NewGuid().ToString("N"));
            _packages = Path.Combine(_root, "Packages");
            _updates = Path.Combine(_root, "updates");
            Write(_packages, "GxBrain.dll", "dll vieja");
            Write(_packages, "GxBrain.package", "package viejo");
            Write(_packages, Path.Combine("GxBrain", "Core.dll"), "core viejo");
            Write(_packages, "Ajeno.dll", "de otro plugin");
            Directory.CreateDirectory(_updates);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_root, true);

        [Test]
        public void Apply_ZipCorrecto_InstalaYConservaLoAjeno()
        {
            var code = UpdateApply.Run(Job(GoodZip()), Waiter(), new UpdateInstaller());

            Assert.That(code, Is.EqualTo(0));
            Assert.That(Read("GxBrain.dll"), Is.EqualTo("dll nueva"));
            Assert.That(Read(Path.Combine("GxBrain", "sub", "nuevo.txt")), Is.EqualTo("nuevo"));
            Assert.That(Read("Ajeno.dll"), Is.EqualTo("de otro plugin"));
            var backup = Directory.GetDirectories(_updates, "respaldo-1.0.0.1-*").Single();
            Assert.That(File.ReadAllText(Path.Combine(backup, "GxBrain.dll")), Is.EqualTo("dll vieja"));
        }

        [Test]
        public void Apply_HashDistinto_NoCambiaNada()
        {
            var job = Job(GoodZip());
            job.Sha256 = new string('0', 64);
            var before = Snapshot();

            Assert.Throws<InvalidDataException>(() => UpdateApply.Run(job, Waiter(), new UpdateInstaller()));
            Assert.That(Snapshot(), Is.EqualTo(before));
        }

        [TestCase("../x")]
        [TestCase("GxBrain/../../x")]
        [TestCase("GxBrain\\..\\x")]
        [TestCase("GxBrain/.. /x")]
        [TestCase("/x")]
        [TestCase("C:/x")]
        [TestCase("otro.dll")]
        [TestCase("Otra/GxBrain.dll")]
        public void Extract_EntradaNoPermitida_NoEscribeNada(string entry)
        {
            var zip = Zip(("GxBrain.dll", "a"), ("GxBrain.package", "b"), (entry, "c"));
            var target = Path.Combine(_updates, "contenido");

            Assert.Throws<InvalidDataException>(() => UpdateExtractor.Extract(zip, target));
            Assert.That(Directory.Exists(target), Is.False);
            Assert.That(File.Exists(Path.Combine(_updates, "x")), Is.False);
        }

        [Test]
        public void Extract_SinPackage_Rechazado()
        {
            var zip = Zip(("GxBrain.dll", "a"));

            Assert.Throws<InvalidDataException>(() => UpdateExtractor.Extract(zip, Path.Combine(_updates, "c")));
        }

        [TestCase("https://example.com/GxBrain.zip")]
        [TestCase("http://github.com/ramunozp/GxBrain/releases/download/v/a.zip")]
        [TestCase("https://github.com/otro/GxBrain/releases/download/v/a.zip")]
        [TestCase("https://github.com/ramunozp/GxBrain/releases/download/../../../../otro/a.zip")]
        public void Check_UrlDeOtroSitio_Rechazada(string url)
        {
            Assert.That(UpdateValidator.Check("1.0.0.2", Asset(url, new string('a', 64))), Does.Contain("URL"));
        }

        [Test]
        public void Check_ValidaUrlYHash()
        {
            var url = UpdateValidator.DownloadPrefix + "GxBrain_1.0.0.2/GxBrain-GX18_1.0.0.2.zip";

            Assert.That(UpdateValidator.Check("1.0.0.2", Asset(url, new string('a', 64))), Is.Null);
            Assert.That(UpdateValidator.Check("1.0.0.2", Asset(url, "abc")), Does.Contain("SHA-256"));
            Assert.That(UpdateValidator.Check("..", Asset(url, new string('a', 64))), Is.Not.Null);
        }

        [Test]
        public void Apply_FalloAMitadDeCopia_DejaLoOriginal()
        {
            var before = Snapshot();
            int copies = 0;
            // La última copia escribe a medias y falla, después de pisar y crear archivos.
            var installer = new UpdateInstaller((from, to) =>
            {
                if (++copies < 4) { File.Copy(from, to, true); return; }
                File.WriteAllText(to, "a medias");
                throw new IOException("disco lleno");
            });

            var code = UpdateApply.Run(Job(GoodZip()), Waiter(), installer);

            Assert.That(code, Is.EqualTo(1));
            Assert.That(Snapshot(), Is.EqualTo(before));
            Assert.That(Directory.Exists(Path.Combine(_packages, "GxBrain", "sub")), Is.False);
        }

        [Test]
        public void Apply_ArchivoBloqueado_DejaLoOriginal()
        {
            var before = Snapshot();
            int code;
            using (new FileStream(Path.Combine(_packages, "GxBrain", "Core.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
                code = UpdateApply.Run(Job(GoodZip()), Waiter(), new UpdateInstaller());

            Assert.That(code, Is.EqualTo(1));
            Assert.That(Snapshot(), Is.EqualTo(before));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Apply_GeneXusAbiertoHastaElLimite_NoCambiaNada(bool readablePath)
        {
            var job = Job(GoodZip());
            var process = new ProcessEntry { Id = 7, Path = readablePath ? job.GenexusExe.ToUpperInvariant() : null };
            var before = Snapshot();

            var code = UpdateApply.Run(job, Waiter(process), new UpdateInstaller());

            Assert.That(code, Is.EqualTo(1));
            Assert.That(Snapshot(), Is.EqualTo(before));
            Assert.That(Directory.GetDirectories(_updates), Is.Empty);
        }

        // GeneXus en una unidad de red: Windows informa \\\\servidor\\... y GxBrain conoce X:\\...
        [TestCase(7, null, true)]
        [TestCase(8, @"\\srv\gx\GeneXus.exe", true)]
        [TestCase(8, @"C:\otro\GeneXus.exe", false)]
        public void Waiter_ReconoceGeneXusEnUnidadDeRed(int pid, string image, bool open)
        {
            var entry = ProcessQuery.Describe(pid, image ?? @"\\srv\gx\GeneXus.exe", @"X:\gx\GeneXus.exe", 7,
                image == null ? null : @"\\srv\gx\GeneXus.exe");
            var waiter = new GeneXusWaiter(() => new[] { entry }, () => DateTime.UtcNow, _ => { });
            Assert.That(waiter.IsOpen(@"X:\gx\GeneXus.exe"), Is.EqualTo(open));
        }

        [Test]
        public void Waiter_OtroGeneXus_NoBloquea()
        {
            var other = new ProcessEntry { Id = 8, Path = Path.Combine(_root, "otro", "GeneXus.exe") };

            Assert.That(Waiter(other).IsOpen(Path.Combine(_root, "GeneXus.exe")), Is.False);
        }

        // Reloj simulado: cada espera avanza el tiempo sin dormir.
        private static GeneXusWaiter Waiter(params ProcessEntry[] processes)
        {
            var now = new DateTime(2000, 1, 1);
            return new GeneXusWaiter(() => processes, () => now, t => now += t);
        }

        private static UpdateAsset Asset(string url, string sha) =>
            new UpdateAsset { Name = "a.zip", Url = url, Size = 1, Sha256 = sha };

        private UpdateJob Job(byte[] zip)
        {
            var path = Path.Combine(_root, "v.zip");
            File.WriteAllBytes(path, zip);
            return new UpdateJob
            {
                CurrentVersion = "1.0.0.1", NewVersion = "1.0.0.2", ZipPath = path, Size = zip.Length,
                Sha256 = UpdateValidator.Sha256Of(zip), PackagesDir = _packages,
                GenexusExe = Path.Combine(_root, "GeneXus.exe"), UpdatesDir = _updates
            };
        }

        private static byte[] GoodZip() => Zip(("GxBrain.dll", "dll nueva"), ("GxBrain.package", "package nuevo"),
                                               ("GxBrain/sub/nuevo.txt", "nuevo"), ("GxBrain/Core.dll", "core nuevo"));

        private static byte[] Zip(params (string Name, string Text)[] entries)
        {
            var memory = new MemoryStream();
            using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true))
                foreach (var e in entries)
                    using (var writer = new StreamWriter(zip.CreateEntry(e.Name).Open(), new UTF8Encoding(false)))
                        writer.Write(e.Text);
            return memory.ToArray();
        }

        private static void Write(string dir, string file, string text)
        {
            var path = Path.Combine(dir, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
        }

        private string Read(string file) => File.ReadAllText(Path.Combine(_packages, file));

        private List<string> Snapshot() => Directory.GetFiles(_packages, "*", SearchOption.AllDirectories)
            .OrderBy(f => f, StringComparer.Ordinal)
            .Select(f => f + "|" + Convert.ToBase64String(File.ReadAllBytes(f))).ToList();
    }
}

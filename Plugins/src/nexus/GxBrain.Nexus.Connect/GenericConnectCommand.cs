using System;
using System.IO;

namespace GxBrain.Nexus.Connect
{
    /// <summary>"conectar": datos para agregar GxBrain en cualquier cliente MCP. No escribe nada.</summary>
    public static class GenericConnectCommand
    {
        public static int Run(string dir)
        {
            var portFile = PortLocator.FindPortFile(dir);
            var port = PortLocator.ReadPort(portFile);
            if (port == null)
            {
                Ui.Error("No se encontró GxBrain para esta carpeta (falta web\\GxBrain\\mcp_port.txt).");
                Console.WriteLine("  Ejecuta el comando desde la carpeta Web de la KB con GeneXus abierto.");
                return 1;
            }
            var webDir = Path.GetDirectoryName(Path.GetDirectoryName(portFile));
            Console.WriteLine(Describe(port, webDir));
            return 0;
        }

        public static string Describe(string port, string webDir)
        {
            var url = "http://localhost:" + port + "/";
            return string.Join(Environment.NewLine,
                "",
                "  Nombre:    gxbrain",
                "  Tipo:      HTTP (Streamable HTTP), sin token",
                "  Dirección: " + url,
                "  Skill:     " + Path.Combine(webDir ?? "", ".agents", "skills", "gxbrain", "SKILL.md"),
                "",
                "  En un cliente MCP genérico, agrega en su archivo de servidores:",
                "  { \"mcpServers\": { \"gxbrain\": { \"type\": \"http\", \"url\": \"" + url + "\", \"timeout\": 600000 } } }",
                "  timeout (milisegundos): sin él, algunos clientes cortan a los 60 s mientras apruebas las diferencias.",
                "  Si no carga skills, pídele que lea el archivo de arriba antes de empezar.",
                "  El puerto puede cambiar: vuelve a ejecutar este comando si deja de conectar.",
                "");
        }
    }
}

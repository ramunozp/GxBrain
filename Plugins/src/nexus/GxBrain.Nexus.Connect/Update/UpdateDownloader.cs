using System.IO;
using System.Net;

namespace GxBrain.Nexus.Connect.Update
{
    /// <summary>Descarga el zip de la versión (TLS 1.2) sin pasar del tamaño anunciado.</summary>
    public static class UpdateDownloader
    {
        public static void Download(string url, string destination, long size)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "GxBrain";
            request.Timeout = 60000;
            request.ReadWriteTimeout = 60000;
            using (var response = (HttpWebResponse)request.GetResponse())
            using (var source = response.GetResponseStream())
            using (var file = new FileStream(destination, FileMode.Create, FileAccess.Write))
            {
                var buffer = new byte[81920];
                long total = 0;
                int read;
                while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                {
                    total += read;
                    if (total > size) throw new InvalidDataException("La descarga es más grande que lo publicado.");
                    file.Write(buffer, 0, read);
                }
            }
        }
    }
}

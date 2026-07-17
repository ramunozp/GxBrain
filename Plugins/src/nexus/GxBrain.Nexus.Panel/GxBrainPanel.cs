using System;
using System.Drawing;
using System.Runtime.InteropServices;
using GxBrain.Logging;

namespace GxBrain.Nexus.Panel
{
    public static class GxBrainPanel
    {
        private static readonly GxLogger Log = GxLogger.For(typeof(GxBrainPanel));

        public static readonly Guid PanelGuid = new Guid("1967FD80-4F3F-4361-91F7-4399CBDBA6C3");

        public static bool FormIsClosed;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        internal static Bitmap BuildPanelBitmap()
        {
            var bmp = new Bitmap(16, 16, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (var b = new SolidBrush(Color.FromArgb(203, 166, 247)))
                {
                    g.FillEllipse(b, 1,  2,  7, 9);
                    g.FillEllipse(b, 7,  2,  7, 9);
                    g.FillRectangle(b, 3, 8, 10, 4);
                }
                using (var p = new Pen(Color.FromArgb(100, 30, 30, 60), 1f))
                    g.DrawLine(p, 8, 3, 8, 10);
            }
            return bmp;
        }

        internal static Icon BuildPanelIcon()
        {
            using (var bmp = BuildPanelBitmap())
            {
                var hIcon = bmp.GetHicon();
                try   { return (Icon)Icon.FromHandle(hIcon).Clone(); }
                finally { DestroyIcon(hIcon); }
            }
        }
    }
}

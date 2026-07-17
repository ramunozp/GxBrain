using System.Drawing;
using System.Windows.Forms;

namespace GxBrain.Nexus.Plugin.ToolTester
{
    internal class GxToolTesterForm : Form
    {
        private readonly GxToolTesterPanel _panel;

        internal GxToolTesterForm(string kbPath, string connectionString, string environmentPath)
        {
            var workArea    = Screen.PrimaryScreen.WorkingArea;
            Text            = "GxBrain — Tool Tester";
            Size            = new Size((int)(workArea.Width * 0.85), (int)(workArea.Height * 0.85));
            MinimumSize     = new Size(700, 520);
            StartPosition   = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.Sizable;

            _panel = new GxToolTesterPanel { Dock = DockStyle.Fill };
            Controls.Add(_panel);

            Load += (_, __) => _panel.Initialize(kbPath, connectionString, environmentPath);
        }
    }
}

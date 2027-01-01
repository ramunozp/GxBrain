using System;
using System.Drawing;
using System.Windows.Forms;
using GxBrain.Logging;

namespace GxBrain.Nexus.Plugin
{
    /// <summary>
    /// Diálogo Sí/No para desactivar solo lectura: siempre visible, «No» por defecto, muestra cuánto queda y se
    /// cierra solo al vencer. La respuesta y el plazo los decide <see cref="ReadOnlyConfirmation"/>.
    /// </summary>
    internal sealed class ReadOnlyConfirmDialog : Form
    {
        private static readonly GxLogger Log = GxLogger.For<ReadOnlyConfirmDialog>();

        private readonly ReadOnlyConfirmation _confirmation;
        private readonly Label _remaining = new Label { AutoSize = true, Margin = new Padding(0, 12, 0, 0) };
        private readonly Timer _timer = new Timer { Interval = 200 };

        public ReadOnlyConfirmDialog(ReadOnlyConfirmation confirmation, string title, string message)
        {
            _confirmation = confirmation;

            Text = title;
            Font = SystemFonts.MessageBoxFont;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            TopMost = true;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            StartPosition = FormStartPosition.CenterScreen;

            var yes = new Button { Text = "Sí", DialogResult = DialogResult.Yes, AutoSize = true };
            var no = new Button { Text = "No", DialogResult = DialogResult.No, AutoSize = true };
            AcceptButton = no;
            CancelButton = no;   // Escape = No

            var buttons = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Right, Margin = new Padding(0, 12, 0, 0) };
            buttons.Controls.Add(yes);
            buttons.Controls.Add(no);

            var icon = new PictureBox { Image = SystemIcons.Warning.ToBitmap(), SizeMode = PictureBoxSizeMode.AutoSize, Margin = new Padding(0, 0, 12, 0) };
            var text = new Label { Text = message, AutoSize = true, MaximumSize = new Size(420, 0) };

            var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Padding = new Padding(16) };
            layout.Controls.Add(icon, 0, 0);
            layout.Controls.Add(text, 1, 0);
            layout.Controls.Add(_remaining, 1, 1);
            layout.Controls.Add(buttons, 1, 2);
            Controls.Add(layout);

            ActiveControl = no;
            _timer.Tick += (s, e) => ShowRemaining(_confirmation.Remaining);
            ShowRemaining(_confirmation.Remaining);
        }

        private void ShowRemaining(TimeSpan left)
        {
            if (left == TimeSpan.Zero) { _timer.Stop(); Close(); return; }
            var seconds = (int)Math.Ceiling(left.TotalSeconds);
            _remaining.Text = $"Se cierra en {seconds / 60}:{seconds % 60:00}";
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Activate();
            _timer.Start();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _timer.Stop();
            // Cerrar la ventana cuenta como No; si el plazo venció, la clase de decisión lo descarta.
            if (!_confirmation.TryAnswer(DialogResult == DialogResult.Yes))
                Log.Warn("[Settings] Confirmación de solo lectura cerrada fuera de plazo: no se aplica.");
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _timer.Dispose();
            base.Dispose(disposing);
        }
    }
}

using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using GxBrain.Logging;

namespace GxBrain.Nexus.Plugin.RollbackProbe
{
    /// <summary>
    /// Aviso mientras el hilo de la interfaz valida. Se repinta con Update, sin DoEvents: atender la interfaz
    /// dejaría al usuario guardar dentro de la transacción. Solo aparece si la validación tarda, y sin tomar
    /// el foco: se abre con la transacción ya iniciada. Va centrado sobre GeneXus; sin eso, Windows Forms usa el
    /// monitor donde está el mouse.
    /// </summary>
    internal sealed class ValidationNotice : IDisposable
    {
        private static readonly GxLogger Log = GxLogger.For<ValidationNotice>();
        private const long DelayMs = 3000;
        private readonly Stopwatch _elapsed = Stopwatch.StartNew();
        private readonly Form _ide;
        private Form _form;
        private Label _label;
        private bool _failed;

        public ValidationNotice(Form ide) => _ide = ide;

        public void Progress(int done, int total, string name)
        {
            if (_failed || _elapsed.ElapsedMilliseconds < DelayMs) return;
            Show($"Validando el plan: {done} de {total} acciones. {name}\nGeneXus no responde hasta terminar.");
        }

        private void Show(string text)
        {
            try
            {
                if (_form == null) Open();
                _label.Text = text;
                _form.Update();
                _label.Update();
            }
            catch (Exception ex)
            {
                _failed = true;
                Log.Warn("[validacion-deshacer] No se pudo mostrar el aviso: " + ex.Message);
            }
        }

        private void Open()
        {
            _form = new PassiveForm
            {
                Text = "GxBrain", FormBorderStyle = FormBorderStyle.FixedDialog, ControlBox = false,
                StartPosition = FormStartPosition.CenterScreen, ShowInTaskbar = false,
                ClientSize = new Size(460, 80)
            };
            _label = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter };
            _form.Controls.Add(_label);
            CenterOverIde();
            _form.Show();
        }

        private void CenterOverIde()
        {
            if (_ide == null || _ide.IsDisposed || _ide.WindowState == FormWindowState.Minimized) return;
            var ide = _ide.Bounds;
            var area = Screen.FromControl(_ide).WorkingArea;
            int x = ide.Left + (ide.Width - _form.Width) / 2, y = ide.Top + (ide.Height - _form.Height) / 2;
            _form.StartPosition = FormStartPosition.Manual;
            _form.Location = new Point(
                Math.Max(area.Left, Math.Min(x, area.Right - _form.Width)),
                Math.Max(area.Top, Math.Min(y, area.Bottom - _form.Height)));
        }

        public void Dispose() => _form?.Dispose();

        // Form.TopMost activa la ventana al mostrarla; el estilo extendido no.
        private sealed class PassiveForm : Form
        {
            private const int TopMostStyle = 0x00000008, NoActivateStyle = 0x08000000;

            protected override bool ShowWithoutActivation => true;

            protected override CreateParams CreateParams
            {
                get
                {
                    var cp = base.CreateParams;
                    cp.ExStyle |= TopMostStyle | NoActivateStyle;
                    return cp;
                }
            }
        }
    }
}

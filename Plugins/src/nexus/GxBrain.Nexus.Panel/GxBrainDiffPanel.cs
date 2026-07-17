using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Artech.Architecture.UI.Framework.Controls;
using Artech.Architecture.UI.Framework.Services;
using GxBrain.Core.Models;
using GxBrain.Logging;
using DiffPlex.WindowsForms.Controls;

namespace GxBrain.Nexus.Panel
{
    public class GxBrainDiffPanel : IToolWindow
    {
        private static readonly GxLogger Log = GxLogger.For<GxBrainDiffPanel>();

        private readonly Guid   _instanceId  = Guid.NewGuid();
        private readonly string _objectName;
        private readonly string _objectType;
        private readonly IReadOnlyList<DiffResult> _diffs;
        private readonly bool   _isReadOnly;

        private System.Windows.Forms.Panel _container;
        private bool _disposing;

        public Action OnApproved { get; set; }
        public Action OnRejected { get; set; }

        public GxBrainDiffPanel(string objectName, string objectType,
            IReadOnlyList<DiffResult> diffs, bool isReadOnly = false)
        {
            _objectName = objectName;
            _objectType = objectType;
            _diffs      = diffs ?? new List<DiffResult>().AsReadOnly();
            _isReadOnly = isReadOnly;
        }

        // ── IToolWindow ───────────────────────────────────────────────────────

        private static Icon   _cachedIcon;
        private static Bitmap _cachedBitmap;

        public Guid     Id            => _instanceId;
        public string   ToolName      { get => $"Cambios: {_objectName}"; set { } }
        public Icon     Icon          => _cachedIcon   ?? (_cachedIcon   = GxBrainPanel.BuildPanelIcon());
        public Bitmap   Bitmap        => _cachedBitmap ?? (_cachedBitmap = GxBrainPanel.BuildPanelBitmap());
        public Shortcut Shortcut      => Shortcut.None;
        public bool     ShowInViewMenu => false;

        public Control Control
        {
            get
            {
                if (_container == null)
                {
                    _container = new System.Windows.Forms.Panel
                    {
                        Dock = DockStyle.Fill,
                        BackColor = Color.White
                    };

                    // Header
                    var header = new Label
                    {
                        Text      = $"Cambios propuestos \u2014 {_objectName} ({_objectType}) \u2014 {DateTime.Now:dd/MM/yyyy HH:mm:ss}",
                        Dock      = DockStyle.Top,
                        Height    = 30,
                        BackColor = Color.FromArgb(240, 240, 240),
                        ForeColor = Color.FromArgb(30, 30, 30),
                        Font      = new Font("Segoe UI", 11f, FontStyle.Bold),
                        Padding   = new Padding(12, 6, 0, 0)
                    };
                    _container.Controls.Add(header);

                    // Tabs + diff viewer
                    if (_diffs.Count == 1)
                    {
                        var diff = _diffs[0];
                        var viewer = CreateDiffViewer(
                            diff.ContentBefore ?? "",
                            diff.ContentAfter ?? "");
                        viewer.Dock = DockStyle.Fill;
                        _container.Controls.Add(viewer);
                    }
                    else if (_diffs.Count > 1)
                    {
                        // Antes usaba pestañas — con más de un diff (ej. RulesPart + SourcePart en la
                        // misma fase) terminaron invisibles/imposibles de clickear (ItemSize casi cero) y
                        // el usuario veía solo la primera, pensando que el diff estaba vacío. Ahora se
                        // apilan TODAS, una debajo de la otra, con un encabezado de texto claro para cada
                        // una — todo visible con scroll, sin depender de que un click en una pestaña ande.
                        var scrollPanel = new System.Windows.Forms.Panel
                        {
                            Dock = DockStyle.Fill,
                            AutoScroll = true
                        };
                        const int viewerHeight = 320;
                        const int headerHeight = 28;
                        // Se agrega en orden INVERSO: con Dock=Top, el último control agregado termina
                        // pegado más arriba — así el primer diff de la lista queda arriba de todo.
                        for (int i = _diffs.Count - 1; i >= 0; i--)
                        {
                            var diff = _diffs[i];
                            var viewer = CreateDiffViewer(diff.ContentBefore ?? "", diff.ContentAfter ?? "");
                            viewer.Dock = DockStyle.Top;
                            viewer.Height = viewerHeight;
                            scrollPanel.Controls.Add(viewer);

                            var partHeader = new Label
                            {
                                Text = "── " + FriendlyPartName(diff.PartName) + " ──",
                                Dock = DockStyle.Top,
                                Height = headerHeight,
                                Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                                BackColor = Color.FromArgb(235, 235, 235),
                                ForeColor = Color.FromArgb(40, 40, 40),
                                TextAlign = ContentAlignment.MiddleLeft,
                                Padding = new Padding(8, 0, 0, 0)
                            };
                            scrollPanel.Controls.Add(partHeader);
                        }
                        _container.Controls.Add(scrollPanel);
                    }

                    // Botones
                    var btnPanel = new System.Windows.Forms.Panel
                    {
                        Dock      = DockStyle.Bottom,
                        Height    = 44,
                        Padding   = new Padding(10, 6, 10, 6),
                        BackColor = Color.FromArgb(240, 240, 240)
                    };

                    var btnCopy = new Button
                    {
                        Text      = "Copiar",
                        Width     = 80,
                        Height    = 30,
                        Dock      = DockStyle.Left,
                        BackColor = Color.FromArgb(60, 60, 60),
                        ForeColor = Color.White,
                        FlatStyle = FlatStyle.Flat,
                        Font      = new Font("Segoe UI", 9f, FontStyle.Regular)
                    };
                    btnCopy.FlatAppearance.BorderSize = 0;
                    btnCopy.Click += (s, e) =>
                    {
                        var sb = new System.Text.StringBuilder();
                        foreach (var d in _diffs)
                        {
                            if (!string.IsNullOrEmpty(d.PartName))
                                sb.AppendLine("── " + d.PartName + " ──");
                            if (!string.IsNullOrEmpty(d.ContentAfter))
                                sb.AppendLine(d.ContentAfter);
                            sb.AppendLine();
                        }
                        System.Windows.Forms.Clipboard.SetText(sb.ToString().TrimEnd());
                        btnCopy.Text = "OK";
                        var timer = new System.Windows.Forms.Timer { Interval = 1500 };
                        timer.Tick += (ts, te) => { btnCopy.Text = "Copiar"; timer.Stop(); timer.Dispose(); };
                        timer.Start();
                    };

                    var btnApprove = new Button
                    {
                        Text      = "\u2713 Aprobar cambios",
                        Width     = 150,
                        Height    = 30,
                        Dock      = DockStyle.Right,
                        BackColor = Color.FromArgb(40, 167, 69),
                        ForeColor = Color.White,
                        FlatStyle = FlatStyle.Flat,
                        Font      = new Font("Segoe UI", 9f, FontStyle.Regular),
                        Margin    = new Padding(0, 0, 12, 0)
                    };
                    btnApprove.FlatAppearance.BorderSize = 0;
                    btnApprove.FlatAppearance.MouseOverBackColor = Color.FromArgb(50, 190, 80);
                    btnApprove.FlatAppearance.MouseDownBackColor = Color.FromArgb(30, 140, 55);

                    var btnReject = new Button
                    {
                        Text      = "\u2717 Rechazar",
                        Width     = 120,
                        Height    = 30,
                        Dock      = DockStyle.Right,
                        BackColor = Color.FromArgb(37, 37, 38),
                        ForeColor = Color.FromArgb(220, 53, 69),
                        FlatStyle = FlatStyle.Flat,
                        Font      = new Font("Segoe UI", 9f, FontStyle.Regular),
                        Margin    = new Padding(0, 0, 0, 0)
                    };
                    btnReject.FlatAppearance.BorderColor = Color.FromArgb(220, 53, 69);
                    btnReject.FlatAppearance.BorderSize = 1;
                    btnReject.FlatAppearance.MouseOverBackColor = Color.FromArgb(220, 53, 69);
                    btnReject.FlatAppearance.MouseDownBackColor = Color.FromArgb(180, 40, 55);

                    btnApprove.Click += (s, e) =>
                    {
                        btnApprove.Enabled = false;
                        btnReject.Enabled = false;
                        OnApproved?.Invoke();
                        CloseSelf();
                    };
                    btnReject.Click += (s, e) =>
                    {
                        btnReject.Enabled = false;
                        btnApprove.Enabled = false;
                        OnRejected?.Invoke();
                        CloseSelf();
                    };
                    btnPanel.Controls.Add(btnCopy);
                    btnPanel.Controls.Add(btnApprove);
                    btnPanel.Controls.Add(btnReject);

                    if (_isReadOnly)
                    {
                        btnApprove.Enabled = false;
                        btnApprove.Text = "\U0001F512 Solo lectura";
                    }

                    _container.Controls.Add(btnPanel);
                }
                return _container;
            }
        }

        private static string FriendlyPartName(string partName)
        {
            switch (partName)
            {
                case "SourcePart":    return "Código";
                case "RulesPart":     return "Reglas y parámetros";
                case "VariablesPart": return "Variables";
                case "EventsPart":    return "Eventos";
                case "FormPart":      return "Formulario";
                case "WebFormPart":   return "Formulario web";
                default:              return string.IsNullOrEmpty(partName) ? "Cambio" : partName;
            }
        }

        private static DiffViewer CreateDiffViewer(string oldText, string newText)
        {
            return new DiffViewer
            {
                OldText             = oldText,
                NewText             = newText,
                OldTextHeader       = "Original",
                NewTextHeader       = "Propuesto",
                FontSize            = 13,
                FontFamilyNames     = "Consolas",
                ForeColor           = Color.Black,
                InsertedBackColor   = Color.FromArgb(230, 255, 237),
                DeletedBackColor    = Color.FromArgb(255, 238, 240),
                LineNumberForeColor = Color.FromArgb(150, 150, 150),
                ChangeTypeForeColor = Color.FromArgb(40, 167, 69),
                HeaderBackColor     = Color.FromArgb(240, 240, 240),
                SplitterBackColor   = Color.FromArgb(220, 220, 220),
                ImaginaryBackColor  = Color.FromArgb(245, 245, 245),
                HeaderHeight        = 28,
                LineNumberWidth     = 40
            };
        }

        public void OnToolWindowTabClicked() { }
        public void Reset() { }

        public void CloseWebView(bool synchronous = false)
        {
            CloseSelf();
        }

        private void CloseSelf()
        {
            if (_disposing) return;
            _disposing = true;

            try
            {
                UIServices.ToolWindows.CloseToolWindow(_instanceId);
                Log.Info("[GxBrainDiffPanel] CloseToolWindow ok.");
            }
            catch (Exception ex)
            {
                Log.Warn("[GxBrainDiffPanel] CloseToolWindow error: " + ex.Message);
            }
        }

        public static void DisposeCachedGdiResources() { }
    }
}

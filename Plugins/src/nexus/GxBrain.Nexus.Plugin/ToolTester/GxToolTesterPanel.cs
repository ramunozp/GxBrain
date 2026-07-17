using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Artech.Architecture.UI.Framework.Packages;
using GxBrain.Logging;
using GxBrain.Nexus.Plugin.ToolTester.TestData;

namespace GxBrain.Nexus.Plugin.ToolTester
{
    public class GxToolTesterPanel : UserControl
    {
        private static readonly GxLogger Log = GxLogger.For<GxToolTesterPanel>();

        private ComboBox _cmbPhase;
        private Button _btnRunPhase;
        private Button _btnRunAll;
        private Button _btnComplex;
        private Button _btnCancel;
        private Button _btnDelete;
        private ComboBox _cmbTool;
        private Button _btnRunTool;
        private ProgressBar _progressBar;
        private Label _lblStatus;
        private TextBox _txtLog;
        private TextBox _txtSummary;
        private TabControl _tabControl;
        private TabPage _tabLog;
        private TabPage _tabSummary;
        private GxTestExecutor _executor;
        private string _currentKbPath;
        private string _currentConnectionString;
        private string _currentEnvironmentPath;

        private readonly Color _colorOk = Color.FromArgb(0, 150, 70);
        private readonly Color _colorFail = Color.FromArgb(200, 50, 50);
        private readonly Color _colorRunning = Color.FromArgb(50, 130, 220);
        private readonly Font _fontLog;
        private readonly Font _fontSummary;

        public GxToolTesterPanel()
        {
            _fontLog = new Font("Consolas", 9F);
            _fontSummary = new Font("Segoe UI", 9F);
            InitializeComponents();
        }

        private static readonly string[] ToolNames = new[]
        {
            "create_object", "create_datastore", "delete_object", "rename_object", "move_object_to_folder",
            "get_kb_info", "get_active_environment", "list_open_objects",
            "check_object_exists", "get_object_type", "get_object_context",
            "get_available_parts", "search_kb_objects", "list_objects_by_type",
            "get_object_properties", "open_kb_objects",
            "get_part_content", "get_source_part", "get_rules_part",
            "get_events_part", "get_variables_part", "validate_part_syntax",
            "set_part_content", "add_variable", "add_sdt_variable", "update_variable",
            "add_event", "add_rule", "update_object_property",
            "get_transaction_attributes", "add_transaction_attribute",
            "get_transaction_levels", "add_transaction_level", "table_manage_index",
            "add_external_method",
            "add_dataselector_condition", "add_menu_option", "add_theme_style", "add_theme_color", "add_urlrewrite_rule",
            "set_usercontrol_source", "set_webform_content",
            "get_sdt_structure", "get_sdt_items", "add_sdt_item", "get_domain_values",
            "read_xpz", "export_objects_xpz", "export_refs_xpz", "import_xpz", "open_xpz_objects",
            "list_recycle_bin", "restore_object", "empty_recycle_bin",
            "search_history", "get_recent_history",
            "get_object_history", "get_object_version",
            "create_design", "list_designs", "describe_design", "get_design_class",
            "list_controls", "describe_control", "list_dsos", "dump_dso", "create_masterpage", "apply_design",
            "create_home", "import_template", "cleanup_design",
        };

        private void InitializeComponents()
        {
            SuspendLayout();
            BackColor = Color.FromArgb(240, 240, 240);

            var titleLabel = new Label
            {
                Text = "GxToolTester — 47 Tools MCP",
                Font = new Font("Segoe UI", 12F, FontStyle.Bold),
                Location = new Point(10, 10),
                AutoSize = true
            };

            // ── Fila 1: Fases estándar ────────────────────────────────────────
            _cmbPhase = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(10, 45),
                Width = 240,
                Font = new Font("Segoe UI", 9F)
            };
            _cmbPhase.Items.AddRange(new object[]
            {
                "1 - CREATE",
                "2 - READ",
                "3 - MODIFY",
                "4 - SUMMARY"
            });
            _cmbPhase.SelectedIndex = 0;

            _btnRunPhase = new Button
            {
                Text = "▶ Fase",
                Location = new Point(257, 43),
                Size = new Size(80, 28),
                BackColor = Color.FromArgb(0, 120, 200),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold)
            };
            _btnRunPhase.FlatAppearance.BorderSize = 0;
            _btnRunPhase.Click += BtnRunPhase_Click;

            _btnRunAll = new Button
            {
                Text = "▶▶ Todo",
                Location = new Point(345, 43),
                Size = new Size(80, 28),
                BackColor = Color.FromArgb(20, 130, 60),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold)
            };
            _btnRunAll.FlatAppearance.BorderSize = 0;
            _btnRunAll.Click += BtnRunAll_Click;

            _btnComplex = new Button
            {
                Text = "★ Complex",
                Location = new Point(433, 43),
                Size = new Size(90, 28),
                BackColor = Color.FromArgb(100, 0, 150),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold)
            };
            _btnComplex.FlatAppearance.BorderSize = 0;
            _btnComplex.Click += BtnComplex_Click;

            _btnCancel = new Button
            {
                Text = "■ Cancelar",
                Location = new Point(531, 43),
                Size = new Size(90, 28),
                BackColor = Color.FromArgb(180, 50, 50),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Enabled = false,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold)
            };
            _btnCancel.FlatAppearance.BorderSize = 0;
            _btnCancel.Click += BtnCancel_Click;

            _btnDelete = new Button
            {
                Text = "Limpiar",
                Location = new Point(629, 43),
                Size = new Size(120, 28),
                BackColor = Color.FromArgb(120, 60, 20),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold)
            };
            _btnDelete.FlatAppearance.BorderSize = 0;
            _btnDelete.Click += BtnDelete_Click;

            // ── Fila 2: Tool individual ───────────────────────────────────────
            var lblTool = new Label
            {
                Text = "Tool individual:",
                Location = new Point(10, 82),
                AutoSize = true,
                Font = new Font("Segoe UI", 9F),
                ForeColor = Color.FromArgb(60, 60, 60)
            };

            _cmbTool = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(108, 79),
                Width = 290,
                Font = new Font("Segoe UI", 9F)
            };
            var sortedTools = ToolNames.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
            _cmbTool.Items.AddRange(sortedTools);
            _cmbTool.SelectedIndex = 0;

            _btnRunTool = new Button
            {
                Text = "▶ Run Tool",
                Location = new Point(406, 77),
                Size = new Size(90, 28),
                BackColor = Color.FromArgb(0, 90, 160),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold)
            };
            _btnRunTool.FlatAppearance.BorderSize = 0;
            _btnRunTool.Click += BtnRunTool_Click;

            _progressBar = new ProgressBar
            {
                Location = new Point(10, 115),
                Size = new Size(780, 22),
                Style = ProgressBarStyle.Continuous,
                Minimum = 0,
                Maximum = 100,
                Value = 0,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };

            _lblStatus = new Label
            {
                Text = "Listo. Seleccione una fase, una tool, o ejecute Todo / Complex.",
                Location = new Point(10, 143),
                AutoSize = true,
                Font = new Font("Segoe UI", 9F, FontStyle.Italic),
                ForeColor = Color.FromArgb(80, 80, 80)
            };

            _tabControl = new TabControl
            {
                Location = new Point(10, 166),
                Size = new Size(780, 400),
                Font = new Font("Segoe UI", 9F),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
            };

            _tabLog = new TabPage("Log de ejecucion");
            _tabLog.BackColor = Color.FromArgb(30, 30, 30);

            _txtLog = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                BackColor = Color.FromArgb(30, 30, 30),
                ForeColor = Color.FromArgb(200, 200, 200),
                Font = _fontLog,
                Dock = DockStyle.Fill,
                ScrollBars = ScrollBars.Vertical,
                WordWrap = false
            };
            _tabLog.Controls.Add(_txtLog);

            _tabSummary = new TabPage("Resumen");
            _tabSummary.BackColor = Color.FromArgb(240, 240, 240);

            _txtSummary = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                BackColor = Color.FromArgb(245, 245, 245),
                ForeColor = Color.FromArgb(40, 40, 40),
                Font = _fontSummary,
                Dock = DockStyle.Fill,
                ScrollBars = ScrollBars.Vertical,
                WordWrap = true
            };
            _tabSummary.Controls.Add(_txtSummary);

            _tabControl.TabPages.Add(_tabLog);
            _tabControl.TabPages.Add(_tabSummary);

            Controls.Add(titleLabel);
            Controls.Add(_cmbPhase);
            Controls.Add(_btnRunPhase);
            Controls.Add(_btnRunAll);
            Controls.Add(_btnComplex);
            Controls.Add(_btnCancel);
            Controls.Add(_btnDelete);
            Controls.Add(lblTool);
            Controls.Add(_cmbTool);
            Controls.Add(_btnRunTool);
            Controls.Add(_progressBar);
            Controls.Add(_lblStatus);
            Controls.Add(_tabControl);

            MinimumSize = new Size(700, 520);

            ResumeLayout(false);
            PerformLayout();
        }

        public void Initialize(string kbPath, string connectionString,
            string environmentPath = null)
        {
            _currentKbPath = kbPath;
            _currentConnectionString = connectionString;
            _currentEnvironmentPath = environmentPath;
            Log.Info($"GxToolTesterPanel inicializado. KB: {kbPath}");
            AppendLog($"[{DateTime.Now:HH:mm:ss}] Panel inicializado.");
            AppendLog($"[{DateTime.Now:HH:mm:ss}] KB: {kbPath}");
            if (!string.IsNullOrWhiteSpace(environmentPath))
                AppendLog($"[{DateTime.Now:HH:mm:ss}] Environment: {environmentPath}");
            AppendLog($"[{DateTime.Now:HH:mm:ss}] Objetos estándar: {GxTestObjects.All.Count} | Objetos complejos: {GxTestObjects.Complex.Count}");
            AppendLog($"[{DateTime.Now:HH:mm:ss}] Listo para ejecutar.\n");
        }

        private void BtnRunPhase_Click(object sender, EventArgs e)
        {
            var phaseIndex = _cmbPhase.SelectedIndex;
            var phase = (GxTestPhase)phaseIndex;
            RunPhase(phase);
        }

        private void BtnRunAll_Click(object sender, EventArgs e)
        {
            SetButtonsRunning();
            AppendLog($"\n[{DateTime.Now:HH:mm:ss}] ===== INICIANDO EJECUCION COMPLETA (ALL + COMPLEX) =====\n");

            _executor = new GxTestExecutor(_currentKbPath, _currentConnectionString, _currentEnvironmentPath);
            _executor.OnPhaseProgress += OnPhaseProgress;
            _executor.OnResult += OnResult;
            _executor.OnLog += OnLog;
            _executor.OnComplete += OnComplete;

            System.Threading.Tasks.Task.Run(() => _executor.RunAll());
        }

        private void BtnCancel_Click(object sender, EventArgs e)
        {
            _executor?.Cancel();
            AppendLog($"\n[{DateTime.Now:HH:mm:ss}] Cancelacion solicitada...\n");
            _btnCancel.Enabled = false;
        }

        private void BtnComplex_Click(object sender, EventArgs e)
        {
            SetButtonsRunning();
            AppendLog($"\n[{DateTime.Now:HH:mm:ss}] ===== INICIANDO FASE COMPLEX =====\n");

            _executor = CreateExecutor();
            System.Threading.Tasks.Task.Run(() => _executor.RunComplex());
        }

        private void BtnRunTool_Click(object sender, EventArgs e)
        {
            var toolName = _cmbTool.SelectedItem?.ToString();
            if (string.IsNullOrEmpty(toolName)) return;

            var args = DefaultArgsFor(toolName);

            // import_template: pedir la URL de la plantilla por input (probar distintas plantillas).
            if (toolName == "import_template")
            {
                var url = PromptText("Importar plantilla",
                    "URL de la plantilla a importar:", "https://demo.tailadmin.com/");
                if (string.IsNullOrWhiteSpace(url)) { AppendLog("Import cancelado (sin URL)."); return; }
                args = new System.Collections.Generic.Dictionary<string, object> { { "url", url.Trim() } };
            }

            SetButtonsRunning();
            AppendLog($"\n[{DateTime.Now:HH:mm:ss}] ===== RUN SINGLE TOOL: {toolName} =====\n");

            _executor = CreateExecutor();
            System.Threading.Tasks.Task.Run(() => _executor.RunSingle(toolName, args));
        }

        /// <summary>Diálogo simple de texto (sin referencia a Microsoft.VisualBasic).</summary>
        private static string PromptText(string title, string prompt, string defaultValue)
        {
            using (var form = new Form())
            {
                form.Text = title;
                form.FormBorderStyle = FormBorderStyle.FixedDialog;
                form.StartPosition = FormStartPosition.CenterParent;
                form.MinimizeBox = false; form.MaximizeBox = false;
                form.ClientSize = new System.Drawing.Size(520, 120);

                var lbl = new Label { Left = 12, Top = 12, Width = 496, Text = prompt };
                var txt = new TextBox { Left = 12, Top = 38, Width = 496, Text = defaultValue ?? "" };
                var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Left = 348, Top = 74, Width = 75 };
                var cancel = new Button { Text = "Cancelar", DialogResult = DialogResult.Cancel, Left = 432, Top = 74, Width = 75 };

                form.Controls.Add(lbl); form.Controls.Add(txt); form.Controls.Add(ok); form.Controls.Add(cancel);
                form.AcceptButton = ok; form.CancelButton = cancel;

                return form.ShowDialog() == DialogResult.OK ? txt.Text : null;
            }
        }

        // Args de test por defecto para tools que requieren parámetros y se corren sueltas desde el combo.
        private static System.Collections.Generic.Dictionary<string, object> DefaultArgsFor(string toolName)
        {
            switch (toolName)
            {
                case "create_datastore":
                    return new System.Collections.Generic.Dictionary<string, object>
                    {
                        { "name", GxTestObjects.DataStoreName }, { "serverName", "localhost" },
                        { "databaseName", "prueba" }, { "userId", "rmunoz" },
                        { "userPassword", "123456" }, { "port", "3306" },
                        { "mysqlVersion", "8" }, { "generateComments", true }
                    };
                case "get_part_content":
                    // Dump del WebForm de 'home' (controles que el usuario puso para estudiar).
                    return new System.Collections.Generic.Dictionary<string, object>
                    {
                        { "objectName", "home" },
                        { "partName", "WebFormPart" }
                    };
                case "get_object_properties":
                    // Dump de TODAS las props de 'home' (para descubrir cómo se setea el master page).
                    return new System.Collections.Generic.Dictionary<string, object>
                    {
                        { "objectName", "home" }
                    };
                case "describe_design":
                    return new System.Collections.Generic.Dictionary<string, object> { { "name", "DSO_TailAdmin" } };
                case "describe_control":
                    return new System.Collections.Generic.Dictionary<string, object> { { "controlName", "Grid" } };
                case "get_design_class":
                    return new System.Collections.Generic.Dictionary<string, object> { { "name", "DSO_TailAdmin" }, { "className", "Button" } };
                case "check_object_exists":
                    return new System.Collections.Generic.Dictionary<string, object> { { "objectName", "DSO_TailAdmin" }, { "objectType", "Theme" } };
                case "get_object_type":
                    return new System.Collections.Generic.Dictionary<string, object> { { "objectName", "DSO_TailAdmin" } };
                case "dump_dso":
                    return new System.Collections.Generic.Dictionary<string, object> { { "name", "perueba2" } };
                case "create_design":
                    // Paleta de MARCA GxBrain (teoría del color: índigo marca + slate + cyan).
                    // secondary = toolbar+menú; primary = acción; onSecondary = texto sobre la marca.
                    return new System.Collections.Generic.Dictionary<string, object>
                    {
                        { "name", "DSO_GxBrain" }, { "source", "GxBrain brand" },
                        { "tokensJson", "{\"primary\":\"#4F46E5\",\"secondary\":\"#312E81\",\"onSecondary\":\"#EEF2FF\",\"accent\":\"#06B6D4\",\"success\":\"#16A34A\",\"warning\":\"#D97706\",\"danger\":\"#DC2626\",\"fontFamily\":\"Inter, sans-serif\",\"radius\":\"8px\",\"neutrals\":[\"#1E293B\",\"#FFFFFF\"]}" }
                    };
                case "create_masterpage":
                    return new System.Collections.Generic.Dictionary<string, object> { { "brand", "GxBrain" } };
                case "apply_design":
                    return new System.Collections.Generic.Dictionary<string, object>
                    { { "dsoName", "DSO_GxBrain" }, { "masterName", "GxBrain_WebMasterPanel" } };
                case "create_home":
                    return new System.Collections.Generic.Dictionary<string, object>
                    {
                        { "homeName", "GxBrain_Home" }, { "title", "Dashboard" },
                        { "cards", "Ventas:1.2M:+12%:fas fa-dollar-sign,Usuarios:8.4k:+4%:fas fa-users,Pedidos:320:-2%:fas fa-shopping-cart,Conversión:3.4%:+0.6%:fas fa-chart-line" },
                        { "tableRows", "Factura #1042|Ana Pérez|$1.250|Pagada,Factura #1041|Luis Gómez|$840|Pendiente,Factura #1040|Marta Ruiz|$2.300|Pagada" }
                    };
                default:
                    return null;
            }
        }

        private void BtnDelete_Click(object sender, EventArgs e)
        {
            SetButtonsRunning();
            AppendLog($"\n[{DateTime.Now:HH:mm:ss}] ===== LIMPIANDO TODO (objetos + datastore) =====\n");
            _lblStatus.Text = "Limpiando todo...";

            var executor = new GxTestExecutor(_currentKbPath, _currentConnectionString, _currentEnvironmentPath);
            executor.OnLog += OnLog;

            System.Threading.Tasks.Task.Run(() =>
            {
                // Complejos PRIMERO: referencian objetos de ALL (FK de TrnComplex y &BcTrn de
                // PrcComplex apuntan a GxTest_Transaction) → deben caer antes para liberarlo.
                executor.CleanupComplex();   // objetos de fase COMPLEX (Prc/Wbp/Trn/Dp/ApiComplex)
                executor.RunCleanup();       // objetos de fase ALL
                executor.CleanupImported();  // objetos del importador (DSO_*, *_Home, master, sidebar)
                BeginInvoke(new Action(() =>
                {
                    AppendLog($"[{DateTime.Now:HH:mm:ss}] Limpieza completada.");
                    _lblStatus.Text = "Objetos de prueba eliminados.";
                    _progressBar.Value = 0;
                    SetButtonsIdle();
                }));
            });
        }

        private void RunPhase(GxTestPhase phase)
        {
            SetButtonsRunning();
            AppendLog($"\n[{DateTime.Now:HH:mm:ss}] ===== INICIANDO FASE: {phase.ToDisplayString()} =====\n");

            switch (phase)
            {
                case GxTestPhase.Create:
                    _executor = CreateExecutor();
                    System.Threading.Tasks.Task.Run(() => _executor.RunCreate());
                    break;

                case GxTestPhase.Read:
                    _executor = CreateExecutor();
                    System.Threading.Tasks.Task.Run(() => _executor.RunRead());
                    break;

                case GxTestPhase.Modify:
                    _executor = CreateExecutor();
                    System.Threading.Tasks.Task.Run(() => _executor.RunModify());
                    break;

                case GxTestPhase.Summary:
                    if (_executor != null)
                        OnComplete(_executor.Report);
                    else
                    {
                        AppendLog($"[{DateTime.Now:HH:mm:ss}] No hay ejecución previa. Ejecute otra fase primero.");
                        SetButtonsIdle();
                    }
                    break;
            }
        }

        private GxTestExecutor CreateExecutor()
        {
            var ex = new GxTestExecutor(_currentKbPath, _currentConnectionString, _currentEnvironmentPath);
            ex.OnPhaseProgress += OnPhaseProgress;
            ex.OnResult        += OnResult;
            ex.OnLog           += OnLog;
            ex.OnComplete      += OnComplete;
            return ex;
        }

        private void SetButtonsRunning()
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(SetButtonsRunning));
                return;
            }
            _btnRunPhase.Enabled = false;
            _btnRunAll.Enabled   = false;
            _btnComplex.Enabled  = false;
            _btnRunTool.Enabled  = false;
            _btnDelete.Enabled   = false;
            _btnCancel.Enabled   = true;
        }

        private void SetButtonsIdle()
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(SetButtonsIdle));
                return;
            }
            _btnRunPhase.Enabled = true;
            _btnRunAll.Enabled   = true;
            _btnComplex.Enabled  = true;
            _btnRunTool.Enabled  = true;
            _btnDelete.Enabled   = true;
            _btnCancel.Enabled   = false;
        }

        private void OnPhaseProgress(GxTestPhase phase, int current, int total)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => OnPhaseProgress(phase, current, total)));
                return;
            }

            var pct = total > 0 ? (current * 100 / total) : 0;
            _progressBar.Value = pct;
            _lblStatus.Text = $"Fase: {phase.ToDisplayString()} ({current}/{total}) — {pct}%";
        }

        private void OnResult(GxTestResult result)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => OnResult(result)));
                return;
            }

            if (result.Success)
                AppendLogColor(result.ToLogLine(), _colorOk);
            else
                AppendLogColor(result.ToLogLine(), _colorFail);
        }

        private void OnLog(string message)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => OnLog(message)));
                return;
            }
            AppendLog(message);
        }

        private void OnComplete(GxTestReport report)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => OnComplete(report)));
                return;
            }

            SetButtonsIdle();
            _progressBar.Value = 100;
            _lblStatus.Text = $"Finalizado. OK: {report.OkCount} | FAIL: {report.FailCount}";

            var summary = report.GenerateSummary();
            _txtSummary.Text = summary;

            AppendLog($"\n[{DateTime.Now:HH:mm:ss}] ===== EJECUCION COMPLETADA =====");
            AppendLog($"[{DateTime.Now:HH:mm:ss}] Total: {report.TotalCount} | OK: {report.OkCount} | FAIL: {report.FailCount}");
            AppendLog($"[{DateTime.Now:HH:mm:ss}] Duracion: {report.TotalDuration:hh\\:mm\\:ss\\.fff}");

            if (report.CreatedObjects.Count > 0)
            {
                AppendLog($"\n[{DateTime.Now:HH:mm:ss}] Objetos creados:");
                foreach (var obj in report.CreatedObjects)
                    AppendLog($"[{DateTime.Now:HH:mm:ss}]   - {obj}");
            }

            _tabControl.SelectedTab = _tabSummary;

            Log.Info($"GxToolTester completado. OK={report.OkCount} FAIL={report.FailCount}");
        }

        private void AppendLog(string message)
        {
            _txtLog.AppendText(message + Environment.NewLine);
        }

        private void AppendLogColor(string message, Color color)
        {
            var prefix = color == _colorOk ? "[OK] " : "[FAIL] ";
            AppendLog(prefix + message);
        }
    }
}
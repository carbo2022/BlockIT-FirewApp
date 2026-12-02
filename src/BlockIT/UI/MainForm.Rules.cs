using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using BlockIT.Core;

namespace BlockIT.UI
{
    public partial class MainForm
    {
        private List<FwRuleInfo> _rules = new List<FwRuleInfo>();
        private HashSet<string> _ruleApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private readonly DBListView _lvRules = new DBListView { Dock = DockStyle.Fill };
        private readonly TextBox _rulesFilter = new TextBox { Width = 200, Margin = new Padding(2, 3, 6, 0) };
        // Tres listas: 0 = Todas, 1 = Permitidas, 2 = Bloqueadas
        private int _ruleView;
        private readonly RadioButton _viewAll = ViewButton("Todas");
        private readonly RadioButton _viewAllowed = ViewButton("Permitidas");
        private readonly RadioButton _viewBlocked = ViewButton("Bloqueadas");

        private static RadioButton ViewButton(string text)
        {
            return new RadioButton
            {
                Text = text,
                Appearance = Appearance.Button,
                AutoSize = false,
                Size = new Size(150, 32),
                TextAlign = ContentAlignment.MiddleCenter,
                FlatStyle = FlatStyle.Flat,
                Font = Ui.BoldFont,
                Margin = new Padding(0, 0, 4, 0),
                Cursor = Cursors.Hand
            };
        }

        private readonly CheckBox _showSystem = new CheckBox { Text = "Ver reglas de sistema", AutoSize = true, Margin = new Padding(8, 6, 6, 0) };
        private readonly CheckBox _showExternal = new CheckBox { Text = "Ver reglas de otros programas (FAB...)", AutoSize = true, Checked = true, Margin = new Padding(8, 6, 6, 0) };

        private class RuleExport
        {
            public string Path { get; set; }
            public int Direction { get; set; }
            public int Action { get; set; }
            public bool Enabled { get; set; }
        }

        private void BuildRulesTab(TabPage page)
        {
            _lvRules.AddColumn("Programa", 190);
            _lvRules.AddColumn("Acción", 80);
            _lvRules.AddColumn("Dirección", 75);
            _lvRules.AddColumn("Estado", 80);
            _lvRules.AddColumn("Tipo", 80);
            _lvRules.AddColumn("Firmado por", 170);
            _lvRules.AddColumn("Ruta", 420);

            var bar = Ui.Toolbar();
            bar.Controls.Add(Ui.Btn("Añadir programas...", (s, e) => AddFilesDialog(), G.Add));
            bar.Controls.Add(Ui.Btn("Añadir carpeta...", (s, e) => AddFolderDialog(), G.OpenFolder));
            bar.Controls.Add(Ui.Btn("Bloquear / Permitir", (s, e) => ToggleSelectedAction(), G.Switch));
            bar.Controls.Add(Ui.Btn("Activar / Desactivar", (s, e) => ToggleSelectedEnabled(), G.Power));
            bar.Controls.Add(Ui.Btn("Eliminar", (s, e) => RemoveSelectedRules(), G.Delete, Ui.Red));
            bar.Controls.Add(Ui.Btn("Eliminar todas", (s, e) => RemoveAllRules(), G.Delete, Ui.Red));
            bar.Controls.Add(Ui.Btn("Exportar...", (s, e) => ExportRules(), G.Upload));
            bar.Controls.Add(Ui.Btn("Importar...", (s, e) => ImportRules(), G.Download));
            bar.Controls.Add(Ui.Btn("Refrescar", (s, e) => RefreshRules(), G.Refresh));
            bar.Controls.Add(Ui.Inline("Buscar:"));
            bar.Controls.Add(_rulesFilter);
            // "X" para borrar la búsqueda (también con la tecla Esc)
            var clearSearch = new Button
            {
                Text = Ui.Glyph(G.Cancel, Ui.Gray, 12) == null ? "✕" : "",
                Image = Ui.Glyph(G.Cancel, Ui.Gray, 12),
                Size = new Size(_rulesFilter.Height, _rulesFilter.Height),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.White,
                Cursor = Cursors.Hand,
                Margin = new Padding(0, 3, 6, 0),
                Visible = false,
                TabStop = false
            };
            clearSearch.FlatAppearance.BorderColor = Ui.Border;
            clearSearch.FlatAppearance.MouseOverBackColor = Ui.Hover;
            clearSearch.Click += (s, e) => { _rulesFilter.Clear(); _rulesFilter.Focus(); };
            new ToolTip().SetToolTip(clearSearch, "Borrar la búsqueda");
            _rulesFilter.Margin = new Padding(2, 3, 0, 0);
            _rulesFilter.TextChanged += (s, e) => clearSearch.Visible = _rulesFilter.TextLength > 0;
            _rulesFilter.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape) { _rulesFilter.Clear(); e.SuppressKeyPress = true; }
            };
            bar.Controls.Add(clearSearch);
            bar.Controls.Add(_showSystem);
            bar.Controls.Add(_showExternal);

            var hint = Ui.Hint("Arrastra aquí carpetas o programas: BlockIT buscará todos los .exe (también en subcarpetas) y podrás elegir cuáles bloquear o permitir. Las reglas de tipo \"FAB\" o \"Externa\" las creó otro programa.");

            var menu = new ContextMenuStrip();
            menu.Items.Add("Bloquear / Permitir", null, (s, e) => ToggleSelectedAction());
            menu.Items.Add("Activar / Desactivar", null, (s, e) => ToggleSelectedEnabled());
            menu.Items.Add("Eliminar", null, (s, e) => RemoveSelectedRules());
            menu.Items.Add("Pasar a BlockIT (reglas de otros programas)", null, (s, e) => AdoptSelected());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Abrir ubicación del archivo", null, (s, e) =>
            {
                var r = SelectedRules().FirstOrDefault();
                if (r != null) OpenLocation(r.Path);
            });
            menu.Items.Add("Copiar ruta", null, (s, e) =>
            {
                var r = SelectedRules().FirstOrDefault();
                if (r != null && !string.IsNullOrEmpty(r.Path)) Clipboard.SetText(r.Path);
            });
            _lvRules.ContextMenuStrip = menu;

            _lvRules.KeyDown += (s, e) => { if (e.KeyCode == Keys.Delete) RemoveSelectedRules(); };
            _lvRules.ColumnClick += (s, e) => SortRules(e.Column);
            _rulesFilter.TextChanged += (s, e) => FillRulesList();
            _showSystem.CheckedChanged += (s, e) => FillRulesList();
            _showExternal.CheckedChanged += (s, e) => FillRulesList();

            var views = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 42,
                Padding = new Padding(8, 6, 8, 4),
                WrapContents = false
            };
            views.Controls.Add(_viewAll);
            views.Controls.Add(_viewAllowed);
            views.Controls.Add(_viewBlocked);
            _viewAll.Checked = true;
            foreach (var rb in new[] { _viewAll, _viewAllowed, _viewBlocked })
            {
                rb.FlatAppearance.BorderColor = Color.FromArgb(200, 200, 200);
                rb.FlatAppearance.CheckedBackColor = Ui.HeaderBack;
                rb.CheckedChanged += (s, e) =>
                {
                    var b = (RadioButton)s;
                    b.ForeColor = b.Checked ? Color.White : (b == _viewAllowed ? Ui.Green : b == _viewBlocked ? Ui.Red : Color.Black);
                    if (!b.Checked) return;
                    _ruleView = b == _viewAllowed ? 1 : b == _viewBlocked ? 2 : 0;
                    FillRulesList();
                };
            }
            _viewAll.ForeColor = Color.White;
            _viewAllowed.ForeColor = Ui.Green;
            _viewBlocked.ForeColor = Ui.Red;

            page.Controls.Add(_lvRules);
            page.Controls.Add(views);
            page.Controls.Add(hint);
            page.Controls.Add(bar);
            _lvRules.BringToFront();
        }

        private int _sortColumn;
        private bool _sortDesc;

        private void SortRules(int column)
        {
            if (_sortColumn == column) _sortDesc = !_sortDesc;
            else { _sortColumn = column; _sortDesc = false; }
            FillRulesList();
        }

        private void RefreshRules()
        {
            Task.Run(() => FirewallManager.GetRules(includeSystem: true, includeExternal: true)).ContinueWith(t =>
            {
                if (IsDisposed) return;
                BeginInvoke(new Action(() =>
                {
                    if (t.IsFaulted)
                    {
                        Log.Error("Leer reglas", t.Exception?.GetBaseException());
                        SetStatus("No se pudieron leer las reglas: " + t.Exception?.GetBaseException().Message);
                        return;
                    }
                    _rules = t.Result;
                    _ruleApps = new HashSet<string>(_rules.Where(r => !r.IsPanic && !string.IsNullOrEmpty(r.Path)).Select(r => r.Path),
                        StringComparer.OrdinalIgnoreCase);
                    _panic = _rules.Any(r => r.IsPanic);
                    UpdatePanicUI();
                    FillRulesList();
                    LoadSignersAsync(_rules.Select(r => r.Path));
                    if (_tabs.SelectedTab == _tabLearn) RefreshLearned();
                }));
            });
        }

        private string RuleType(FwRuleInfo r)
        {
            if (r.IsExternal) return r.Origin == "FAB" ? "FAB" : "Externa" + (r.Origin != "Externa" ? " (" + r.Origin + ")" : "");
            if (r.IsPanic) return "Pánico";
            if (r.IsSystem) return "Sistema";
            if (r.IsTemporary)
            {
                var tr = _cfg.TempRules.FirstOrDefault(x => x.Name == r.Name);
                return tr != null ? "Hasta " + tr.Expires.ToString("HH:mm") : "Temporal";
            }
            return "Normal";
        }

        private void FillRulesList()
        {
            string filter = _rulesFilter.Text.Trim();
            IEnumerable<FwRuleInfo> rows = _rules;
            if (!_showSystem.Checked) rows = rows.Where(r => !r.IsSystem);
            if (!_showExternal.Checked) rows = rows.Where(r => !r.IsExternal);
            if (filter.Length > 0)
                rows = rows.Where(r => (r.Path ?? "").IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0);

            // Números de cada lista (con los mismos filtros de sistema/otros programas/búsqueda)
            var visible = rows.ToList();
            _viewAll.Text = "Todas (" + visible.Count + ")";
            _viewAllowed.Text = "Permitidas (" + visible.Count(r => r.Action == FwAction.Permitir) + ")";
            _viewBlocked.Text = "Bloqueadas (" + visible.Count(r => r.Action == FwAction.Bloquear) + ")";
            rows = visible;
            if (_ruleView == 1) rows = rows.Where(r => r.Action == FwAction.Permitir);
            else if (_ruleView == 2) rows = rows.Where(r => r.Action == FwAction.Bloquear);

            Func<FwRuleInfo, string> key;
            switch (_sortColumn)
            {
                case 1: key = r => r.Action.ToString(); break;
                case 2: key = r => r.Direction.ToString(); break;
                case 3: key = r => r.Enabled ? "a" : "b"; break;
                case 4: key = RuleType; break;
                case 5: key = r => { string s; return SignatureInfo.TryGetCached(r.Path, out s) ? s : ""; }; break;
                case 6: key = r => r.Path ?? ""; break;
                default: key = r => DisplayName(r.Path); break;
            }
            rows = _sortDesc ? rows.OrderByDescending(key, StringComparer.OrdinalIgnoreCase) : rows.OrderBy(key, StringComparer.OrdinalIgnoreCase);

            var selected = new HashSet<string>(SelectedRules().Select(RuleKey));
            _lvRules.BeginUpdate();
            _lvRules.Items.Clear();
            foreach (var r in rows)
            {
                string signer;
                SignatureInfo.TryGetCached(r.Path, out signer);
                var it = new ListViewItem(DisplayName(r.Path)) { Tag = r, ImageKey = AppIcons.Key(r.Path) };
                it.SubItems.Add(r.Action == FwAction.Bloquear ? "Bloquear" : "Permitir");
                it.SubItems.Add(r.Direction == FwDirection.Salida ? "Salida" : "Entrada");
                it.SubItems.Add(r.Enabled ? "Activa" : "Desactivada");
                it.SubItems.Add(RuleType(r));
                it.SubItems.Add(signer ?? "...");
                it.SubItems.Add(string.IsNullOrEmpty(r.Path) ? "(todo el tráfico)" : r.Path);
                it.ForeColor = !r.Enabled ? Ui.Gray : r.Action == FwAction.Bloquear ? Ui.Red : Ui.Green;
                if (r.IsPanic) it.Font = Ui.BoldFont;
                if (selected.Contains(RuleKey(r))) it.Selected = true;
                _lvRules.Items.Add(it);
            }
            _lvRules.EndUpdate();

            int blocked = _rules.Count(r => r.Action == FwAction.Bloquear && !r.IsSystem && !r.IsExternal);
            int allowed = _rules.Count(r => r.Action == FwAction.Permitir && !r.IsSystem && !r.IsExternal);
            int external = _rules.Count(r => r.IsExternal);
            _statusRules.Text = blocked + " bloqueadas · " + allowed + " permitidas" + (external > 0 ? " · " + external + " de otros programas" : "");
        }

        private void LoadSignersAsync(IEnumerable<string> paths)
        {
            var list = paths.Where(p => !string.IsNullOrEmpty(p)).Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(p => { string s; return !SignatureInfo.TryGetCached(p, out s); }).ToList();
            if (list.Count == 0) return;
            Task.Run(() =>
            {
                foreach (var p in list) SignatureInfo.GetSigner(p);
            }).ContinueWith(t =>
            {
                if (IsDisposed) return;
                BeginInvoke(new Action(() =>
                {
                    foreach (ListViewItem it in _lvRules.Items)
                    {
                        var r = it.Tag as FwRuleInfo;
                        string s;
                        if (r != null && SignatureInfo.TryGetCached(r.Path, out s)) it.SubItems[5].Text = s;
                    }
                    if (_tabs.SelectedTab == _tabLearn) RefreshLearned();
                }));
            });
        }

        private static string RuleKey(FwRuleInfo r) => r.Name + "|" + r.RawPath + "|" + (int)r.Direction + "|" + (int)r.Action;

        private List<FwRuleInfo> SelectedRules() =>
            _lvRules.SelectedItems.Cast<ListViewItem>().Select(i => i.Tag as FwRuleInfo).Where(r => r != null).ToList();

        // ---------------- Añadir ----------------

        private void AddFilesDialog()
        {
            using (var dlg = new OpenFileDialog
            {
                Title = "Elige los programas",
                Filter = "Programas (*.exe)|*.exe|Todos los archivos|*.*",
                Multiselect = true
            })
            {
                if (dlg.ShowDialog(this) == DialogResult.OK) AddFromPaths(dlg.FileNames);
            }
        }

        private void AddFolderDialog()
        {
            using (var dlg = new FolderBrowserDialog { Description = "Elige la carpeta: se buscarán todos los .exe que contenga" })
            {
                if (dlg.ShowDialog(this) == DialogResult.OK) AddFromPaths(new[] { dlg.SelectedPath });
            }
        }

        private void AddFromPaths(IEnumerable<string> items)
        {
            if (_busy) return;
            ShowMain();
            using (var dlg = new ScanPreviewForm(items, _cfg, _ruleApps))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                ConfigStore.Save(_cfg);
                var paths = dlg.SelectedPaths;
                var dir = dlg.Direction;
                var action = dlg.RuleAction;
                int errors = 0;
                RunBg("Creando " + paths.Count + " reglas...", () =>
                {
                    foreach (var p in paths)
                    {
                        try { FirewallManager.AddRules(p, dir, action); }
                        catch (Exception ex) { errors++; Log.Error("Crear regla " + p, ex); }
                    }
                }, () =>
                {
                    RefreshRules();
                    string msg = paths.Count - errors + " programas " + (action == FwAction.Bloquear ? "bloqueados" : "permitidos") + ".";
                    if (errors > 0) msg += " " + errors + " con error (ver BlockIT.log).";
                    SetStatus(msg);
                    Balloon(Program.AppName, msg, errors > 0 ? ToolTipIcon.Warning : ToolTipIcon.Info);
                });
            }
        }

        /// <summary>Crea una regla de salida para un programa (desde Conexiones, Actividad o Aprendizaje).</summary>
        internal void QuickRule(string path, FwAction action, bool askConfirm = true)
        {
            if (string.IsNullOrEmpty(path) || _busy) return;
            if (path.StartsWith(@"\device\", StringComparison.OrdinalIgnoreCase) || (!File.Exists(path) && path != "System"))
            {
                MessageBox.Show(this, "No se puede crear la regla: no se encuentra el archivo\n" + path, Program.AppName,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (askConfirm && action == FwAction.Bloquear && MessageBox.Show(this,
                    "¿Bloquear " + DisplayName(path) + " (entrada y salida)?\n\n" + path, Program.AppName,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            // Bloquear: entrada y salida (Ambas). Permitir: solo salida, para no abrir conexiones entrantes.
            RunBg((action == FwAction.Bloquear ? "Bloqueando " : "Permitiendo ") + DisplayName(path) + "...",
                () => FirewallManager.AddRules(path, action == FwAction.Bloquear ? RuleDirectionChoice.Ambas : RuleDirectionChoice.Salida, action),
                RefreshRules);
        }

        // ---------------- Modificar ----------------

        private void ToggleSelectedAction()
        {
            var sel = SelectedRules().Where(r => !r.IsPanic).ToList();
            if (sel.Count == 0 || _busy) return;
            int ext = sel.Count(r => r.IsExternal);
            if (ext > 0 && MessageBox.Show(this,
                    ext + " de las reglas seleccionadas las creó otro programa (FAB u otro).\n\n" +
                    "Para cambiarlas, BlockIT creará su propia regla con la acción contraria y borrará la original. ¿Continuar?",
                    Program.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            RunBg("Cambiando " + sel.Count + " reglas...", () =>
            {
                foreach (var r in sel)
                {
                    if (r.IsExternal)
                        FirewallManager.AdoptExternal(r, r.Action == FwAction.Bloquear ? FwAction.Permitir : FwAction.Bloquear);
                    else
                        FirewallManager.ToggleAction(r);
                }
            }, RefreshRules);
        }

        private void ToggleSelectedEnabled()
        {
            var sel = SelectedRules();
            if (sel.Count == 0 || _busy) return;
            RunBg("Cambiando " + sel.Count + " reglas...", () =>
            {
                foreach (var r in sel) FirewallManager.SetEnabledExact(r, !r.Enabled);
            }, RefreshRules);
        }

        private void RemoveSelectedRules()
        {
            var sel = SelectedRules();
            if (sel.Count == 0 || _busy) return;
            int ext = sel.Count(r => r.IsExternal);
            string msg = "¿Eliminar " + sel.Count + " regla(s) del Firewall de Windows?";
            if (ext > 0) msg += "\n\n" + ext + " de ellas las creó otro programa (FAB u otro). También se borrarán.";
            if (MessageBox.Show(this, msg, Program.AppName,
                    MessageBoxButtons.YesNo, ext > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Question) != DialogResult.Yes) return;
            RunBg("Eliminando reglas...", () =>
            {
                foreach (var r in sel)
                {
                    if (r.IsExternal) FirewallManager.RemoveExact(r);
                    else FirewallManager.RemoveByName(r.Name);
                    _cfg.TempRules.RemoveAll(x => x.Name == r.Name);
                }
            }, RefreshRules);
        }

        private void AdoptSelected()
        {
            var sel = SelectedRules().Where(r => r.IsExternal).ToList();
            if (sel.Count == 0 || _busy)
            {
                if (!_busy) MessageBox.Show(this, "Selecciona reglas de tipo \"FAB\" o \"Externa\".", Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (MessageBox.Show(this, "¿Pasar " + sel.Count + " regla(s) a BlockIT?\n\nSe creará la regla equivalente de BlockIT y se borrará la original del otro programa.",
                    Program.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            int errors = 0;
            RunBg("Pasando reglas a BlockIT...", () =>
            {
                foreach (var r in sel)
                {
                    try { FirewallManager.AdoptExternal(r); }
                    catch (Exception ex) { errors++; Log.Error("Pasar a BlockIT " + r.Name, ex); }
                }
            }, () =>
            {
                RefreshRules();
                SetStatus(sel.Count - errors + " reglas pasadas a BlockIT" + (errors > 0 ? ", " + errors + " con error (ver BlockIT.log)" : "") + ".");
            });
        }

        private void RemoveAllRules()
        {
            if (_busy) return;
            int n = _rules.Count(r => !r.IsSystem && !r.IsExternal);
            if (n == 0) return;
            if (MessageBox.Show(this, "¿Eliminar TODAS las reglas creadas por BlockIT (" + n + ")?\n\nLas reglas propias de Windows y de otros programas no se tocan.",
                    Program.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            RunBg("Eliminando todas las reglas...", () =>
            {
                FirewallManager.RemoveAll(includeSystem: _cfg.Mode != AppMode.Protegido);
                _cfg.TempRules.Clear();
                ConfigStore.Save(_cfg);
            }, RefreshRules);
        }

        // ---------------- Exportar / importar ----------------

        private void ExportRules()
        {
            var data = _rules.Where(r => !r.IsSystem && !r.IsPanic && !r.IsTemporary && !r.IsExternal)
                .Select(r => new RuleExport { Path = r.Path, Direction = (int)r.Direction, Action = (int)r.Action, Enabled = r.Enabled })
                .ToList();
            if (data.Count == 0)
            {
                MessageBox.Show(this, "No hay reglas para exportar.", Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            using (var dlg = new SaveFileDialog
            {
                Title = "Exportar reglas de BlockIT",
                Filter = "Reglas de BlockIT (*.json)|*.json",
                FileName = "BlockIT_reglas_" + Environment.MachineName + "_" + DateTime.Now.ToString("yyyyMMdd") + ".json"
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                File.WriteAllText(dlg.FileName, new JavaScriptSerializer().Serialize(data));
                SetStatus(data.Count + " reglas exportadas.");
            }
        }

        private void ImportRules()
        {
            if (_busy) return;
            using (var dlg = new OpenFileDialog { Title = "Importar reglas de BlockIT", Filter = "Reglas de BlockIT (*.json)|*.json" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                List<RuleExport> data;
                try
                {
                    data = new JavaScriptSerializer().Deserialize<List<RuleExport>>(File.ReadAllText(dlg.FileName));
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "El archivo no es válido:\n" + ex.Message, Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                if (data == null || data.Count == 0) return;
                int missing = data.Count(d => d.Path != "System" && !File.Exists(d.Path));
                string msg = "¿Importar " + data.Count + " reglas?";
                if (missing > 0) msg += "\n\n" + missing + " programas no existen en este equipo (la regla se creará igualmente).";
                if (MessageBox.Show(this, msg, Program.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

                RunBg("Importando reglas...", () =>
                {
                    foreach (var d in data)
                    {
                        if (string.IsNullOrEmpty(d.Path)) continue;
                        var dir = d.Direction == (int)FwDirection.Entrada ? FwDirection.Entrada : FwDirection.Salida;
                        var act = d.Action == (int)FwAction.Permitir ? FwAction.Permitir : FwAction.Bloquear;
                        try { FirewallManager.AddRule(d.Path, dir, act, d.Enabled); }
                        catch (Exception ex) { Log.Error("Importar " + d.Path, ex); }
                    }
                }, RefreshRules);
            }
        }
    }
}

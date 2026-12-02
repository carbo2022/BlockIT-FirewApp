using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using BlockIT.Core;

namespace BlockIT.UI
{
    /// <summary>
    /// Vista previa de los .exe encontrados en las carpetas/archivos arrastrados,
    /// para elegir cuáles bloquear o permitir antes de crear las reglas.
    /// </summary>
    public class ScanPreviewForm : Form
    {
        private readonly List<string> _items;
        private readonly AppConfig _cfg;
        private readonly HashSet<string> _withRules;

        private readonly DBListView _list = new DBListView { Dock = DockStyle.Fill, CheckBoxes = true };
        private readonly CheckBox _recursive = new CheckBox { Text = "Incluir subcarpetas", AutoSize = true, Margin = new Padding(6, 6, 12, 0) };
        private readonly TextBox _exclusions = new TextBox { Width = 220, Margin = new Padding(2, 3, 6, 0) };
        private readonly ComboBox _dir = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110, Margin = new Padding(2, 3, 12, 0) };
        private readonly ComboBox _action = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110, Margin = new Padding(2, 3, 12, 0) };
        private readonly Label _status = new Label { Dock = DockStyle.Bottom, Height = 26, Padding = new Padding(10, 4, 0, 0), ForeColor = Ui.Gray };
        private readonly Button _apply;

        public List<string> SelectedPaths { get; private set; } = new List<string>();
        public RuleDirectionChoice Direction { get; private set; }
        public FwAction RuleAction { get; private set; }

        public ScanPreviewForm(IEnumerable<string> items, AppConfig cfg, HashSet<string> pathsWithRules)
        {
            _items = items.ToList();
            _cfg = cfg;
            _withRules = pathsWithRules;

            Text = "Programas encontrados - " + Program.AppName;
            Icon = Icons.Normal;
            Font = Ui.BaseFont;
            AutoScaleMode = AutoScaleMode.Font;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(920, 600);
            MinimumSize = new Size(700, 400);

            _list.AddColumn("Programa", 200);
            _list.AddColumn("Estado", 130);
            _list.AddColumn("Ruta", 540);

            _recursive.Checked = cfg.ScanSubfolders;
            _exclusions.Text = cfg.ScanExclusions ?? "";

            _dir.Items.AddRange(new object[] { "Salida", "Entrada", "Ambas" });
            _dir.SelectedIndex = Math.Max(0, Math.Min(2, cfg.DefaultDirection));
            _action.Items.AddRange(new object[] { "Bloquear", "Permitir" });
            _action.SelectedIndex = cfg.DefaultAction == (int)FwAction.Permitir ? 1 : 0;

            var top = Ui.Toolbar();
            top.Controls.Add(_recursive);
            top.Controls.Add(Ui.Inline("Excluir (separado por comas):"));
            top.Controls.Add(_exclusions);
            top.Controls.Add(Ui.Btn("Volver a buscar", (s, e) => StartScan()));
            top.Controls.Add(Ui.Btn("Marcar todos", (s, e) => SetAll(true)));
            top.Controls.Add(Ui.Btn("Desmarcar todos", (s, e) => SetAll(false)));

            var bottom = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(8, 6, 8, 4),
                FlowDirection = FlowDirection.LeftToRight
            };
            bottom.Controls.Add(Ui.Inline("Acción:"));
            bottom.Controls.Add(_action);
            bottom.Controls.Add(Ui.Inline("Dirección:"));
            bottom.Controls.Add(_dir);
            _apply = Ui.Btn("Aplicar a los marcados", (s, e) => Apply());
            _apply.Font = Ui.BoldFont;
            bottom.Controls.Add(_apply);
            bottom.Controls.Add(Ui.Btn("Cancelar", (s, e) => { DialogResult = DialogResult.Cancel; Close(); }));

            Controls.Add(_list);
            Controls.Add(top);
            Controls.Add(bottom);
            Controls.Add(_status);
            _list.BringToFront();

            _recursive.CheckedChanged += (s, e) => StartScan();
            _list.ItemChecked += (s, e) => UpdateStatus();
            Shown += (s, e) => StartScan();
        }

        private int _skipped;

        private void StartScan()
        {
            _apply.Enabled = false;
            _status.Text = "Buscando ejecutables...";
            _list.Items.Clear();
            Cursor = Cursors.WaitCursor;
            bool rec = _recursive.Checked;
            string excl = _exclusions.Text;
            Task.Run(() =>
            {
                int skipped;
                var found = ExeScanner.Scan(_items, rec, excl, out skipped);
                return Tuple.Create(found, skipped);
            }).ContinueWith(t =>
            {
                if (IsDisposed) return;
                BeginInvoke(new Action(() =>
                {
                    Cursor = Cursors.Default;
                    if (t.IsFaulted)
                    {
                        _status.Text = "Error al buscar: " + t.Exception?.GetBaseException().Message;
                        return;
                    }
                    _skipped = t.Result.Item2;
                    _list.BeginUpdate();
                    foreach (var path in t.Result.Item1)
                    {
                        bool has = _withRules.Contains(path);
                        var it = new ListViewItem(Path.GetFileName(path)) { Checked = true, Tag = path };
                        it.SubItems.Add(has ? "Ya tiene regla" : "Nuevo");
                        it.SubItems.Add(path);
                        if (has) it.ForeColor = Ui.Gray;
                        _list.Items.Add(it);
                    }
                    _list.EndUpdate();
                    _apply.Enabled = _list.Items.Count > 0;
                    UpdateStatus();
                }));
            });
        }

        private void UpdateStatus()
        {
            int total = _list.Items.Count;
            int marked = _list.CheckedItems.Count;
            _status.Text = total == 0
                ? "No se ha encontrado ningún .exe." + (_skipped > 0 ? " (" + _skipped + " carpetas sin acceso)" : "")
                : total + " ejecutables encontrados, " + marked + " marcados." + (_skipped > 0 ? " (" + _skipped + " carpetas sin acceso)" : "");
        }

        private void SetAll(bool value)
        {
            _list.BeginUpdate();
            foreach (ListViewItem it in _list.Items) it.Checked = value;
            _list.EndUpdate();
            UpdateStatus();
        }

        private void Apply()
        {
            SelectedPaths = _list.CheckedItems.Cast<ListViewItem>().Select(i => (string)i.Tag).ToList();
            if (SelectedPaths.Count == 0)
            {
                MessageBox.Show(this, "No hay ningún programa marcado.", Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Direction = (RuleDirectionChoice)_dir.SelectedIndex;
            RuleAction = _action.SelectedIndex == 1 ? FwAction.Permitir : FwAction.Bloquear;

            _cfg.ScanSubfolders = _recursive.Checked;
            _cfg.ScanExclusions = _exclusions.Text;
            _cfg.DefaultDirection = _dir.SelectedIndex;
            _cfg.DefaultAction = (int)RuleAction;

            DialogResult = DialogResult.OK;
            Close();
        }
    }
}

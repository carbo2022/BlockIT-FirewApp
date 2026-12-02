using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using System.Windows.Forms;
using BlockIT.Core;

namespace BlockIT.UI
{
    public partial class MainForm
    {
        // ================================================================ Conexiones activas

        private readonly DBListView _lvConn = new DBListView { Dock = DockStyle.Fill };
        private readonly CheckBox _chkExternal = new CheckBox { Text = "Solo conexiones externas", AutoSize = true, Margin = new Padding(8, 6, 6, 0) };
        private readonly CheckBox _chkDns = new CheckBox { Text = "Resolver nombres (DNS)", AutoSize = true, Margin = new Padding(8, 6, 6, 0) };
        private readonly CheckBox _chkConnPause = new CheckBox { Text = "Pausar", AutoSize = true, Margin = new Padding(8, 6, 6, 0) };
        private readonly ConcurrentDictionary<string, string> _dnsCache = new ConcurrentDictionary<string, string>();
        private readonly ConcurrentDictionary<int, Tuple<string, DateTime>> _pidCache = new ConcurrentDictionary<int, Tuple<string, DateTime>>();
        private bool _connLoading;
        private DateTime _lastConnRefresh = DateTime.MinValue;

        private class ConnRow
        {
            public TcpConnection Conn;
            public string Path;
        }

        private void BuildConnectionsTab(TabPage page)
        {
            _lvConn.AddColumn("Programa", 170);
            _lvConn.AddColumn("PID", 60);
            _lvConn.AddColumn("Destino", 150);
            _lvConn.AddColumn("Nombre del destino", 220);
            _lvConn.AddColumn("Puerto", 60);
            _lvConn.AddColumn("Estado", 100);
            _lvConn.AddColumn("Regla", 80);
            _lvConn.AddColumn("Ruta", 360);

            _chkExternal.Checked = _cfg.OnlyExternalConnections;
            _chkDns.Checked = _cfg.ResolveDns;
            _chkExternal.CheckedChanged += (s, e) => { _cfg.OnlyExternalConnections = _chkExternal.Checked; _configDirty = true; RefreshConnections(); };
            _chkDns.CheckedChanged += (s, e) => { _cfg.ResolveDns = _chkDns.Checked; _configDirty = true; RefreshConnections(); };

            var bar = Ui.Toolbar();
            bar.Controls.Add(Ui.Btn("Bloquear programa", (s, e) => QuickRule(SelectedConnPath(), FwAction.Bloquear), G.Lock, Ui.Red));
            bar.Controls.Add(Ui.Btn("Permitir programa", (s, e) => QuickRule(SelectedConnPath(), FwAction.Permitir), G.Unlock, Ui.Green));
            bar.Controls.Add(Ui.Btn("Refrescar", (s, e) => RefreshConnections(), G.Refresh));
            bar.Controls.Add(_chkExternal);
            bar.Controls.Add(_chkDns);
            bar.Controls.Add(_chkConnPause);

            var hint = Ui.Hint("Conexiones TCP abiertas ahora mismo en este equipo (se actualiza cada 2 segundos mientras esta pestaña está visible).");

            var menu = new ContextMenuStrip();
            menu.Items.Add("Bloquear este programa", null, (s, e) => QuickRule(SelectedConnPath(), FwAction.Bloquear));
            menu.Items.Add("Permitir este programa", null, (s, e) => QuickRule(SelectedConnPath(), FwAction.Permitir));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Abrir ubicación del archivo", null, (s, e) => OpenLocation(SelectedConnPath()));
            menu.Items.Add("Copiar IP de destino", null, (s, e) =>
            {
                var r = SelectedConn();
                if (r != null) Clipboard.SetText(r.Conn.RemoteAddress.ToString());
            });
            _lvConn.ContextMenuStrip = menu;

            page.Controls.Add(_lvConn);
            page.Controls.Add(hint);
            page.Controls.Add(bar);
            _lvConn.BringToFront();
        }

        private ConnRow SelectedConn() => _lvConn.SelectedItems.Count > 0 ? _lvConn.SelectedItems[0].Tag as ConnRow : null;

        private string SelectedConnPath() => SelectedConn()?.Path;

        private string PathForPid(int pid)
        {
            Tuple<string, DateTime> c;
            if (_pidCache.TryGetValue(pid, out c) && (DateTime.Now - c.Item2).TotalSeconds < 30) return c.Item1;
            string p = NativePaths.ProcessPath(pid);
            if (p == null)
            {
                try { p = System.Diagnostics.Process.GetProcessById(pid).ProcessName + " (sin acceso)"; }
                catch { p = "(proceso " + pid + ")"; }
            }
            _pidCache[pid] = Tuple.Create(p, DateTime.Now);
            return p;
        }

        private void RefreshConnections()
        {
            if (_connLoading) return;
            _connLoading = true;
            _lastConnRefresh = DateTime.Now;
            bool external = _chkExternal.Checked;
            Task.Run(() =>
            {
                var rows = new List<ConnRow>();
                foreach (var c in TcpTable.GetAll())
                {
                    if (external && !c.IsExternal) continue;
                    rows.Add(new ConnRow { Conn = c, Path = PathForPid(c.Pid) });
                }
                return rows;
            }).ContinueWith(t =>
            {
                if (IsDisposed) return;
                BeginInvoke(new Action(() =>
                {
                    _connLoading = false;
                    if (t.IsFaulted) return;
                    FillConnections(t.Result);
                }));
            });
        }

        private void FillConnections(List<ConnRow> rows)
        {
            string selectedKey = SelectedConn()?.Conn.Key;
            int top = _lvConn.TopItem?.Index ?? 0;
            bool dns = _chkDns.Checked;

            _lvConn.BeginUpdate();
            _lvConn.Items.Clear();
            foreach (var r in rows.OrderBy(x => DisplayName(x.Path), StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Conn.RemotePort))
            {
                string ip = r.Conn.RemoteAddress.ToString();
                string host = "";
                if (dns && r.Conn.IsExternal)
                {
                    if (!_dnsCache.TryGetValue(ip, out host))
                    {
                        host = "...";
                        ResolveAsync(ip);
                    }
                }
                string rule = "";
                var ruleInfo = _rules.FirstOrDefault(x => x.Direction == FwDirection.Salida && string.Equals(x.Path, r.Path, StringComparison.OrdinalIgnoreCase));
                if (ruleInfo != null) rule = ruleInfo.Action == FwAction.Bloquear ? "Bloqueado" : "Permitido";

                var it = new ListViewItem(DisplayName(r.Path)) { Tag = r, ImageKey = AppIcons.Key(r.Path) };
                it.SubItems.Add(r.Conn.Pid.ToString());
                it.SubItems.Add(ip);
                it.SubItems.Add(host);
                it.SubItems.Add(r.Conn.RemotePort > 0 ? r.Conn.RemotePort.ToString() : (r.Conn.State == 2 ? r.Conn.LocalPort + " (local)" : ""));
                it.SubItems.Add(r.Conn.StateText);
                it.SubItems.Add(rule);
                it.SubItems.Add(r.Path);
                if (rule == "Bloqueado") it.ForeColor = Ui.Red;
                else if (rule == "Permitido") it.ForeColor = Ui.Green;
                if (r.Conn.Key == selectedKey) it.Selected = true;
                _lvConn.Items.Add(it);
            }
            _lvConn.EndUpdate();
            if (_lvConn.Items.Count > 0 && top > 0)
            {
                try { _lvConn.TopItem = _lvConn.Items[Math.Min(top, _lvConn.Items.Count - 1)]; } catch { }
            }
        }

        private void ResolveAsync(string ip)
        {
            if (!_dnsCache.TryAdd(ip, "...")) return;
            Task.Run(() =>
            {
                try
                {
                    var entry = Dns.GetHostEntry(ip);
                    _dnsCache[ip] = string.IsNullOrEmpty(entry.HostName) || entry.HostName == ip ? "" : entry.HostName;
                }
                catch
                {
                    _dnsCache[ip] = "";
                }
            });
        }

        // ================================================================ Actividad

        private readonly DBListView _lvActivity = new DBListView { Dock = DockStyle.Fill };
        private readonly ComboBox _activityFilter = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150, Margin = new Padding(2, 3, 6, 0) };
        private readonly CheckBox _chkActivityPause = new CheckBox { Text = "Pausar", AutoSize = true, Margin = new Padding(8, 6, 6, 0) };
        private readonly Label _activityHint = Ui.Hint("");
        private const int MaxActivity = 1500;

        private void BuildActivityTab(TabPage page)
        {
            _lvActivity.AddColumn("Hora", 75);
            _lvActivity.AddColumn("Resultado", 90);
            _lvActivity.AddColumn("Programa", 180);
            _lvActivity.AddColumn("Destino", 200);
            _lvActivity.AddColumn("Protocolo", 70);
            _lvActivity.AddColumn("PID", 60);
            _lvActivity.AddColumn("Ruta", 380);

            _activityFilter.Items.AddRange(new object[] { "Todo", "Solo bloqueadas", "Solo permitidas" });
            _activityFilter.SelectedIndex = 0;

            var bar = Ui.Toolbar();
            bar.Controls.Add(Ui.Btn("Bloquear programa", (s, e) => QuickRule(SelectedActivityPath(), FwAction.Bloquear), G.Lock, Ui.Red));
            bar.Controls.Add(Ui.Btn("Permitir programa", (s, e) => QuickRule(SelectedActivityPath(), FwAction.Permitir), G.Unlock, Ui.Green));
            bar.Controls.Add(Ui.Btn("Vaciar", (s, e) => _lvActivity.Items.Clear(), G.Delete));
            bar.Controls.Add(Ui.Inline("Mostrar:"));
            bar.Controls.Add(_activityFilter);
            bar.Controls.Add(_chkActivityPause);

            var menu = new ContextMenuStrip();
            menu.Items.Add("Bloquear este programa", null, (s, e) => QuickRule(SelectedActivityPath(), FwAction.Bloquear));
            menu.Items.Add("Permitir este programa", null, (s, e) => QuickRule(SelectedActivityPath(), FwAction.Permitir));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Abrir ubicación del archivo", null, (s, e) => OpenLocation(SelectedActivityPath()));
            _lvActivity.ContextMenuStrip = menu;

            page.Controls.Add(_lvActivity);
            page.Controls.Add(_activityHint);
            page.Controls.Add(bar);
            _lvActivity.BringToFront();
        }

        private string SelectedActivityPath() =>
            _lvActivity.SelectedItems.Count > 0 ? (_lvActivity.SelectedItems[0].Tag as ConnEvent)?.App : null;

        private void UpdateActivityHint()
        {
            switch (_cfg.Mode)
            {
                case AppMode.Desactivado:
                    _activityHint.Text = "El monitor está apagado. Elige el modo Aprendizaje, Solo avisar o Protegido en Ajustes para ver la actividad.";
                    break;
                case AppMode.Protegido:
                    _activityHint.Text = "Modo Protegido: se muestran las conexiones salientes BLOQUEADAS en tiempo real.";
                    break;
                default:
                    _activityHint.Text = "Conexiones salientes en tiempo real (las más recientes arriba).";
                    break;
            }
        }

        private void AddActivity(List<ConnEvent> events)
        {
            if (_chkActivityPause.Checked || events.Count == 0) return;
            int filter = _activityFilter.SelectedIndex;
            var items = new List<ListViewItem>();
            foreach (var e in events)
            {
                if (filter == 1 && !e.Blocked) continue;
                if (filter == 2 && e.Blocked) continue;
                var it = new ListViewItem(e.Time.ToString("HH:mm:ss")) { Tag = e, ImageKey = AppIcons.Key(e.App) };
                it.SubItems.Add(e.Blocked ? "Bloqueada" : "Permitida");
                it.SubItems.Add(DisplayName(e.App));
                it.SubItems.Add(e.DestinationText);
                it.SubItems.Add(e.Protocol);
                it.SubItems.Add(e.Pid > 0 ? e.Pid.ToString() : "");
                it.SubItems.Add(e.App);
                it.ForeColor = e.Blocked ? Ui.Red : Color.Black;
                items.Add(it);
            }
            if (items.Count == 0) return;
            items.Reverse();
            _lvActivity.BeginUpdate();
            for (int i = 0; i < items.Count; i++) _lvActivity.Items.Insert(i, items[i]);
            while (_lvActivity.Items.Count > MaxActivity) _lvActivity.Items.RemoveAt(_lvActivity.Items.Count - 1);
            _lvActivity.EndUpdate();
        }

        // ================================================================ Aprendizaje

        private readonly DBListView _lvLearn = new DBListView { Dock = DockStyle.Fill, CheckBoxes = true };
        private bool _learnedDirty;
        private bool _learnedUiDirty;

        private void BuildLearningTab(TabPage page)
        {
            _lvLearn.AddColumn("Programa", 180);
            _lvLearn.AddColumn("Conexiones", 85);
            _lvLearn.AddColumn("Último destino", 170);
            _lvLearn.AddColumn("Visto por última vez", 130);
            _lvLearn.AddColumn("Firmado por", 170);
            _lvLearn.AddColumn("Regla actual", 90);
            _lvLearn.AddColumn("Ruta", 360);

            var bar = Ui.Toolbar();
            var allow = Ui.Primary("Permitir marcados", (s, e) => LearnedApply(FwAction.Permitir), G.Unlock, Ui.Green);
            var block = Ui.Primary("Bloquear marcados", (s, e) => LearnedApply(FwAction.Bloquear), G.Lock, Ui.Red);
            bar.Controls.Add(allow);
            bar.Controls.Add(block);
            bar.Controls.Add(Ui.Btn("Marcar sin regla", (s, e) => LearnedCheck(onlyWithoutRule: true), G.CheckList));
            bar.Controls.Add(Ui.Btn("Marcar todos", (s, e) => LearnedCheck(onlyWithoutRule: false), G.Accept));
            bar.Controls.Add(Ui.Btn("Quitar de la lista", (s, e) => LearnedRemoveChecked(), G.Cancel));
            bar.Controls.Add(Ui.Btn("Vaciar lista", (s2, e2) =>
            {
                if (MessageBox.Show(this, "¿Vaciar la lista de programas aprendidos?", Program.AppName, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                _cfg.Learned.Clear();
                _learnedDirty = true;
                RefreshLearned();
            }, G.Delete));

            var hint = Ui.Hint("En modo Aprendizaje, BlockIT apunta aquí cada programa que se conecta a internet. Después marca los de confianza y pulsa \"Permitir marcados\" antes de pasar al modo Protegido.");

            var menu = new ContextMenuStrip();
            menu.Items.Add("Abrir ubicación del archivo", null, (s, e) =>
            {
                if (_lvLearn.SelectedItems.Count > 0) OpenLocation((_lvLearn.SelectedItems[0].Tag as LearnedApp)?.Path);
            });
            _lvLearn.ContextMenuStrip = menu;

            page.Controls.Add(_lvLearn);
            page.Controls.Add(hint);
            page.Controls.Add(bar);
            _lvLearn.BringToFront();
        }

        private void Learn(ConnEvent e)
        {
            var app = _cfg.Learned.FirstOrDefault(x => string.Equals(x.Path, e.App, StringComparison.OrdinalIgnoreCase));
            if (app == null)
            {
                app = new LearnedApp { Path = e.App, FirstSeen = e.Time };
                _cfg.Learned.Add(app);
                LoadSignersAsync(new[] { e.App });
            }
            app.Count++;
            app.LastSeen = e.Time;
            app.LastDestination = e.DestinationText;
            _learnedDirty = true;
            _learnedUiDirty = true;
        }

        private void SaveLearnedIfDirty(bool force)
        {
            if (!_learnedDirty && !force) return;
            _learnedDirty = false;
            ConfigStore.Save(_cfg);
        }

        private void RefreshLearned()
        {
            _learnedUiDirty = false;
            var checkedPaths = new HashSet<string>(_lvLearn.CheckedItems.Cast<ListViewItem>().Select(i => ((LearnedApp)i.Tag).Path),
                StringComparer.OrdinalIgnoreCase);
            int top = _lvLearn.TopItem?.Index ?? 0;
            _lvLearn.BeginUpdate();
            _lvLearn.Items.Clear();
            foreach (var a in _cfg.Learned.OrderByDescending(x => x.Count))
            {
                string signer;
                SignatureInfo.TryGetCached(a.Path, out signer);
                var rule = _rules.FirstOrDefault(r => r.Direction == FwDirection.Salida && string.Equals(r.Path, a.Path, StringComparison.OrdinalIgnoreCase));
                string ruleText = rule == null ? "Sin regla" : rule.Action == FwAction.Bloquear ? "Bloqueado" : "Permitido";
                var it = new ListViewItem(DisplayName(a.Path)) { Tag = a, Checked = checkedPaths.Contains(a.Path), ImageKey = AppIcons.Key(a.Path) };
                it.SubItems.Add(a.Count.ToString());
                it.SubItems.Add(a.LastDestination ?? "");
                it.SubItems.Add(a.LastSeen.ToString("dd/MM HH:mm"));
                it.SubItems.Add(signer ?? "...");
                it.SubItems.Add(ruleText);
                it.SubItems.Add(a.Path);
                if (rule != null) it.ForeColor = rule.Action == FwAction.Bloquear ? Ui.Red : Ui.Green;
                _lvLearn.Items.Add(it);
            }
            _lvLearn.EndUpdate();
            if (_lvLearn.Items.Count > 0 && top > 0)
            {
                try { _lvLearn.TopItem = _lvLearn.Items[Math.Min(top, _lvLearn.Items.Count - 1)]; } catch { }
            }
            _tabLearn.Text = _cfg.Learned.Count > 0 ? "Aprendizaje (" + _cfg.Learned.Count + ")" : "Aprendizaje";
        }

        private void LearnedCheck(bool onlyWithoutRule)
        {
            _lvLearn.BeginUpdate();
            foreach (ListViewItem it in _lvLearn.Items)
            {
                var a = (LearnedApp)it.Tag;
                it.Checked = !onlyWithoutRule || !_ruleApps.Contains(a.Path);
            }
            _lvLearn.EndUpdate();
        }

        private void LearnedRemoveChecked()
        {
            var sel = _lvLearn.CheckedItems.Cast<ListViewItem>().Select(i => (LearnedApp)i.Tag).ToList();
            foreach (var a in sel) _cfg.Learned.Remove(a);
            _learnedDirty = true;
            RefreshLearned();
        }

        private void LearnedApply(FwAction action)
        {
            if (_busy) return;
            var sel = _lvLearn.CheckedItems.Cast<ListViewItem>().Select(i => ((LearnedApp)i.Tag).Path)
                .Where(p => p == "System" || File.Exists(p)).ToList();
            if (sel.Count == 0)
            {
                MessageBox.Show(this, "Marca primero los programas (casilla de la izquierda).", Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            RunBg((action == FwAction.Permitir ? "Permitiendo " : "Bloqueando ") + sel.Count + " programas...", () =>
            {
                foreach (var p in sel)
                {
                    try { FirewallManager.AddRules(p, action == FwAction.Bloquear ? RuleDirectionChoice.Ambas : RuleDirectionChoice.Salida, action); }
                    catch (Exception ex) { Log.Error("Regla aprendida " + p, ex); }
                }
            }, () =>
            {
                foreach (ListViewItem it in _lvLearn.Items) it.Checked = false;
                RefreshRules();
            });
        }

        // ================================================================ Procesado de eventos y avisos

        private readonly Queue<ConnEvent> _promptQueue = new Queue<ConnEvent>();
        private readonly Dictionary<string, DateTime> _promptCooldown = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private PromptForm _currentPrompt;
        private static readonly string WindowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        private void OnMonitorEvent(ConnEvent e) => _pending.Enqueue(e);

        /// <summary>Se ejecuta cada 500 ms en el hilo de la interfaz.</summary>
        private void DrainEvents()
        {
            var batch = new List<ConnEvent>();
            ConnEvent ev;
            while (batch.Count < 500 && _pending.TryDequeue(out ev)) batch.Add(ev);

            if (batch.Count > 0)
            {
                var outbound = batch.Where(x => x.Outbound).ToList();
                AddActivity(outbound);
                foreach (var e in outbound) HandleEvent(e);
            }

            // Refrescos periódicos de las pestañas visibles
            if (Visible && _tabs.SelectedTab == _tabConn && !_chkConnPause.Checked && (DateTime.Now - _lastConnRefresh).TotalSeconds >= 2)
                RefreshConnections();
            if (Visible && _tabs.SelectedTab == _tabLearn && _learnedUiDirty)
                RefreshLearned();
            if (_cfg.Learned.Count > 0 && _learnedUiDirty && _tabs.SelectedTab != _tabLearn)
                _tabLearn.Text = "Aprendizaje (" + _cfg.Learned.Count + ")";
        }

        private bool IsOwnApp(string path) => string.Equals(path, _ownExe, StringComparison.OrdinalIgnoreCase);

        private void HandleEvent(ConnEvent e)
        {
            if (string.IsNullOrEmpty(e.App) || IsOwnApp(e.App)) return;

            switch (_cfg.Mode)
            {
                case AppMode.Aprendizaje:
                    if (!e.Blocked) Learn(e);
                    break;

                case AppMode.SoloAvisar:
                    if (e.Blocked) return;
                    if (_ruleApps.Contains(e.App)) return;
                    if (_cfg.KnownApps.Contains(e.App, StringComparer.OrdinalIgnoreCase)) return;
                    // En este modo no molestamos con los componentes de Windows
                    if (e.App == "System" || e.App.StartsWith(WindowsDir + "\\", StringComparison.OrdinalIgnoreCase)) return;
                    QueuePrompt(e);
                    break;

                case AppMode.Protegido:
                    if (!e.Blocked || _panic) return;
                    if (_ruleApps.Contains(e.App)) return;
                    QueuePrompt(e);
                    break;
            }
        }

        private void QueuePrompt(ConnEvent e)
        {
            DateTime until;
            if (_promptCooldown.TryGetValue(e.App, out until) && until > DateTime.Now) return;
            if (_currentPrompt != null && string.Equals(_currentPrompt.Event.App, e.App, StringComparison.OrdinalIgnoreCase)) return;
            if (_promptQueue.Any(x => string.Equals(x.App, e.App, StringComparison.OrdinalIgnoreCase))) return;
            if (_promptQueue.Count >= 20) return;

            _promptCooldown[e.App] = DateTime.Now.AddMinutes(10);
            _promptQueue.Enqueue(e);
            if (string.IsNullOrEmpty(SignatureCached(e.App))) LoadSignersAsync(new[] { e.App });
            ShowNextPrompt();
        }

        private static string SignatureCached(string path)
        {
            string s;
            return SignatureInfo.TryGetCached(path, out s) ? s : null;
        }

        private void ShowNextPrompt()
        {
            if (_currentPrompt != null || _promptQueue.Count == 0 || _exiting) return;
            var e = _promptQueue.Dequeue();
            if (_ruleApps.Contains(e.App)) { ShowNextPrompt(); return; }

            bool blockedMode = _cfg.Mode == AppMode.Protegido;
            string signer = SignatureCached(e.App);
            if (signer == null)
            {
                try { signer = SignatureInfo.GetSigner(e.App); } catch { signer = ""; }
            }
            var form = new PromptForm(e, blockedMode, _cfg.PromptSeconds, signer);
            _currentPrompt = form;
            form.FormClosed += (s, a) =>
            {
                _currentPrompt = null;
                OnPromptAnswered(form);
                form.Dispose();
                // Pequeña pausa entre avisos
                var delay = new System.Windows.Forms.Timer { Interval = 400 };
                delay.Tick += (s2, a2) => { delay.Stop(); delay.Dispose(); ShowNextPrompt(); };
                delay.Start();
            };
            form.Show();
        }

        private void OnPromptAnswered(PromptForm form)
        {
            var e = form.Event;
            bool blockedMode = _cfg.Mode == AppMode.Protegido;
            switch (form.Result)
            {
                case PromptResult.Allow:
                    _ruleApps.Add(e.App);
                    RunBg("Permitiendo " + DisplayName(e.App) + "...",
                        () => FirewallManager.AddRule(e.App, FwDirection.Salida, FwAction.Permitir), RefreshRules);
                    break;

                case PromptResult.AllowTemp:
                    _ruleApps.Add(e.App);
                    RunBg("Permitiendo " + DisplayName(e.App) + " durante 1 hora...", () =>
                    {
                        string name = FirewallManager.AddRule(e.App, FwDirection.Salida, FwAction.Permitir, temporary: true);
                        _cfg.TempRules.RemoveAll(x => x.Name == name);
                        _cfg.TempRules.Add(new TempRule { Name = name, Expires = DateTime.Now.AddHours(1) });
                        ConfigStore.Save(_cfg);
                    }, RefreshRules);
                    break;

                case PromptResult.Block:
                    _ruleApps.Add(e.App);
                    RunBg("Bloqueando " + DisplayName(e.App) + "...",
                        () => FirewallManager.AddRules(e.App, RuleDirectionChoice.Ambas, FwAction.Bloquear), RefreshRules);
                    break;

                default:
                    if (!blockedMode && form.AnsweredByUser)
                    {
                        // "No avisar más" en modo Solo avisar
                        if (!_cfg.KnownApps.Contains(e.App, StringComparer.OrdinalIgnoreCase))
                        {
                            _cfg.KnownApps.Add(e.App);
                            _configDirty = true;
                        }
                    }
                    break;
            }
        }
    }
}

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using BlockIT.Core;
using WinTimer = System.Windows.Forms.Timer;

namespace BlockIT.UI
{
    /// <summary>Ventana principal: cabecera, pestañas, icono de bandeja y lógica de modos.</summary>
    public partial class MainForm : Form
    {
        private readonly AppConfig _cfg;
        private readonly AuditMonitor _monitor = new AuditMonitor();
        private readonly ConcurrentQueue<ConnEvent> _pending = new ConcurrentQueue<ConnEvent>();
        private readonly string _ownExe = Process.GetCurrentProcess().MainModule.FileName;

        private bool _allowVisible;
        private bool _exiting;
        private bool _busy;
        private bool _panic;
        private bool _configDirty;

        private readonly NotifyIcon _tray = new NotifyIcon();
        private ElevatedDrop _drop;
        private readonly TabControl _tabs = new TabControl { Dock = DockStyle.Fill };
        private readonly Label _modeLabel = new Label();
        private readonly Button _panicButton = new Button();
        private readonly Button _updateButton = new Button();
        private readonly ToolStripStatusLabel _statusText = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
        private readonly ToolStripStatusLabel _statusRules = new ToolStripStatusLabel();
        private readonly ToolStripStatusLabel _statusVersion = new ToolStripStatusLabel();

        private readonly WinTimer _uiTimer = new WinTimer { Interval = 500 };
        private readonly WinTimer _slowTimer = new WinTimer { Interval = 30000 };
        private readonly WinTimer _updateTimer = new WinTimer { Interval = 3000 };

        private TabPage _tabRules, _tabConn, _tabActivity, _tabLearn, _tabSettings;
        private ToolStripMenuItem _trayPanic;
        private readonly Dictionary<AppMode, ToolStripMenuItem> _trayModes = new Dictionary<AppMode, ToolStripMenuItem>();

        public MainForm(bool startMinimized)
        {
            _cfg = ConfigStore.Load();
            _allowVisible = !startMinimized;

            // Creamos el handle desde el principio para poder usar BeginInvoke aunque la ventana empiece oculta.
            var unused = Handle;
            AppIcons.SetUiControl(this);

            Text = Program.AppName;
            Icon = Icons.Normal;
            Font = Ui.BaseFont;
            AutoScaleMode = AutoScaleMode.Font;
            Size = new Size(1100, 700);
            MinimumSize = new Size(860, 520);
            StartPosition = FormStartPosition.CenterScreen;

            BuildHeader();
            BuildTabs();
            BuildStatus();
            BuildTray();

            Controls.Add(_tabs);
            _tabs.BringToFront();

            // Arrastrar carpetas/programas desde el Explorador (funciona aunque BlockIT sea administrador)
            _drop = new ElevatedDrop(OnFilesDropped);
            _drop.AttachRecursive(this);

            _monitor.ConnectionEvent += OnMonitorEvent;
            _uiTimer.Tick += (s, e) => DrainEvents();
            _slowTimer.Tick += (s, e) => SlowTick();
            _updateTimer.Tick += (s, e) => UpdateTick();

            Initialize(startMinimized);
        }

        // ------------------------------------------------------------------ Arranque

        private void Initialize(bool startMinimized)
        {
            string fwError;
            if (!FirewallManager.IsAvailable(out fwError))
            {
                MessageBox.Show("No se puede acceder al Firewall de Windows:\n" + fwError +
                                "\n\nComprueba que el servicio 'Firewall de Windows Defender' está en marcha.",
                    Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }

            _statusVersion.Text = "v" + Updater.CurrentVersionText;
            StartShowListener();

            RunBg("Cargando reglas...", () =>
            {
                CleanExpiredTempRules();
                _panic = FirewallManager.IsPanicActive();
            }, () =>
            {
                RefreshRules();
                ApplyMode(_cfg.Mode, initial: true);
                UpdatePanicUI();
                _uiTimer.Start();
                _slowTimer.Start();
                if (_cfg.AutoUpdate) _updateTimer.Start();

                if (Environment.GetCommandLineArgs().Any(a => a == "--updated"))
                    Balloon("BlockIT actualizado", "Ahora tienes la versión " + Updater.CurrentVersionText + ".", ToolTipIcon.Info);
                else if (startMinimized)
                    Balloon(Program.AppName, "BlockIT está activo en la bandeja del sistema (modo " + ModeName(_cfg.Mode) + ").", ToolTipIcon.Info);
            });
        }

        /// <summary>Si se abre BlockIT otra vez, la instancia que ya está en marcha se muestra.</summary>
        private void StartShowListener()
        {
            var t = new Thread(() =>
            {
                try
                {
                    using (var ev = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowEventName))
                    {
                        while (!_exiting)
                        {
                            if (ev.WaitOne(1000) && !_exiting)
                                BeginInvoke(new Action(ShowMain));
                        }
                    }
                }
                catch (Exception ex) { Log.Error("Escucha de instancia", ex); }
            }) { IsBackground = true, Name = "BlockIT-Show" };
            t.Start();
        }

        protected override void SetVisibleCore(bool value)
        {
            if (!_allowVisible)
            {
                value = false;
                if (!IsHandleCreated) CreateHandle();
            }
            base.SetVisibleCore(value);
        }

        private void ShowMain()
        {
            _allowVisible = true;
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
        }

        // ------------------------------------------------------------------ Cabecera

        private void BuildHeader()
        {
            var header = new Panel { Dock = DockStyle.Top, Height = Ui.S(64), BackColor = Ui.HeaderBack };

            var pic = new PictureBox
            {
                Image = new Icon(Icons.Normal, 48, 48).ToBitmap(),
                SizeMode = PictureBoxSizeMode.Zoom,
                Size = new Size(44, 44),
                Location = new Point(12, 10)
            };
            var title = new Label
            {
                Text = "BlockIT FirewApp",
                Font = Ui.TitleFont,
                ForeColor = Color.White,
                AutoSize = true,
                Location = new Point(62, 8)
            };
            _modeLabel.AutoSize = true;
            _modeLabel.Font = Ui.BoldFont;
            _modeLabel.ForeColor = Color.FromArgb(180, 200, 230);
            _modeLabel.Location = new Point(64, 38);

            _panicButton.Text = "CORTAR INTERNET";
            _panicButton.FlatStyle = FlatStyle.Flat;
            _panicButton.FlatAppearance.BorderSize = 0;
            _panicButton.ForeColor = Color.White;
            _panicButton.BackColor = Ui.Red;
            _panicButton.Font = Ui.BoldFont;
            _panicButton.Size = new Size(Ui.S(210), Ui.S(38));
            _panicButton.Image = Ui.Glyph(G.Power, Color.White, 16);
            _panicButton.ImageAlign = ContentAlignment.MiddleLeft;
            _panicButton.TextImageRelation = TextImageRelation.ImageBeforeText;
            _panicButton.Padding = new Padding(8, 0, 8, 0);
            _panicButton.Cursor = Cursors.Hand;
            _panicButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _panicButton.Click += (s, e) => TogglePanic();

            header.Controls.Add(pic);
            header.Controls.Add(title);
            header.Controls.Add(_modeLabel);
            header.Controls.Add(_panicButton);

            _updateButton.Visible = false;
            _updateButton.FlatStyle = FlatStyle.Flat;
            _updateButton.FlatAppearance.BorderSize = 0;
            _updateButton.ForeColor = Color.White;
            _updateButton.BackColor = Ui.Orange;
            _updateButton.Font = Ui.BoldFont;
            _updateButton.Size = new Size(Ui.S(190), Ui.S(38));
            _updateButton.Image = Ui.Glyph(G.Download, Color.White, 16);
            _updateButton.ImageAlign = ContentAlignment.MiddleLeft;
            _updateButton.TextImageRelation = TextImageRelation.ImageBeforeText;
            _updateButton.Padding = new Padding(8, 0, 8, 0);
            _updateButton.Cursor = Cursors.Hand;
            _updateButton.Click += (s, e) => AskUpdate();
            header.Controls.Add(_updateButton);
            _header = header;
            header.Resize += (s, e) => PositionHeaderButtons();

            var tip = new ToolTip();
            tip.SetToolTip(_panicButton, "Bloquea todo el tráfico saliente del equipo al momento. Vuelve a pulsar para restaurarlo.");

            Controls.Add(header);
        }

        private Panel _header;

        private void PositionHeaderButtons()
        {
            if (_header == null) return;
            int y = (_header.ClientSize.Height - _panicButton.Height) / 2;
            _panicButton.Location = new Point(_header.ClientSize.Width - _panicButton.Width - 14, y);
            _updateButton.Location = new Point(_panicButton.Left - _updateButton.Width - 10, y);
        }

        private void BuildTabs()
        {
            _tabRules = new TabPage("Reglas");
            _tabConn = new TabPage("Conexiones activas");
            _tabActivity = new TabPage("Actividad");
            _tabLearn = new TabPage("Aprendizaje");
            _tabSettings = new TabPage("Ajustes");

            BuildRulesTab(_tabRules);
            BuildConnectionsTab(_tabConn);
            BuildActivityTab(_tabActivity);
            BuildLearningTab(_tabLearn);
            BuildSettingsTab(_tabSettings);

            _tabs.TabPages.AddRange(new[] { _tabRules, _tabConn, _tabActivity, _tabLearn, _tabSettings });

            // Iconos de las pestañas y un poco más de aire
            var tabIcons = new ImageList { ColorDepth = ColorDepth.Depth32Bit, ImageSize = new Size(Ui.S(16), Ui.S(16)) };
            string[] glyphs = { G.Shield, G.Network, G.History, G.Lightbulb, G.Settings };
            Color[] colors = { Ui.Blue, Ui.Blue, Ui.Blue, Ui.Orange, Ui.Gray };
            for (int i = 0; i < glyphs.Length; i++)
            {
                var img = Ui.Glyph(glyphs[i], colors[i], 16);
                if (img != null) tabIcons.Images.Add(img);
            }
            if (tabIcons.Images.Count == glyphs.Length)
            {
                _tabs.ImageList = tabIcons;
                for (int i = 0; i < _tabs.TabPages.Count; i++) _tabs.TabPages[i].ImageIndex = i;
            }
            _tabs.Padding = new Point(14, 6);
            foreach (TabPage tp in _tabs.TabPages) tp.BackColor = Color.White;
            _tabs.SelectedIndexChanged += (s, e) =>
            {
                if (_tabs.SelectedTab == _tabConn) RefreshConnections();
                if (_tabs.SelectedTab == _tabLearn) RefreshLearned();
            };
        }

        private void BuildStatus()
        {
            var ss = new StatusStrip();
            ss.Items.Add(_statusText);
            ss.Items.Add(_statusRules);
            ss.Items.Add(new ToolStripSeparator());
            ss.Items.Add(_statusVersion);
            Controls.Add(ss);
        }

        // ------------------------------------------------------------------ Bandeja

        private void BuildTray()
        {
            _tray.Icon = Icons.Normal;
            _tray.Text = Program.AppName;
            _tray.Visible = true;
            _tray.DoubleClick += (s, e) => ShowMain();
            _tray.BalloonTipClicked += (s, e) =>
            {
                if (_pendingUpdate != null && !_installingUpdate) AskUpdate();
                else ShowMain();
            };

            var menu = new ContextMenuStrip();
            var open = new ToolStripMenuItem("Abrir BlockIT", null, (s, e) => ShowMain()) { Font = new Font(menu.Font, FontStyle.Bold) };
            menu.Items.Add(open);
            menu.Items.Add(new ToolStripSeparator());

            var modes = new ToolStripMenuItem("Modo");
            foreach (AppMode m in Enum.GetValues(typeof(AppMode)))
            {
                var mode = m;
                var item = new ToolStripMenuItem(ModeName(m), null, (s, e) => RequestMode(mode));
                _trayModes[m] = item;
                modes.DropDownItems.Add(item);
            }
            menu.Items.Add(modes);

            _trayPanic = new ToolStripMenuItem("Cortar internet (pánico)", null, (s, e) => TogglePanic());
            menu.Items.Add(_trayPanic);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("Salir", null, (s, e) => ExitApp(askUser: true)));
            _tray.ContextMenuStrip = menu;
        }

        private void Balloon(string title, string text, ToolTipIcon icon)
        {
            try { _tray.ShowBalloonTip(4000, title, text, icon); } catch { }
        }

        // ------------------------------------------------------------------ Cerrar / salir

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_exiting && e.CloseReason == CloseReason.UserClosing && _cfg.MinimizeToTray)
            {
                e.Cancel = true;
                Hide();
                if (!_cfg.TrayHintShown)
                {
                    Balloon(Program.AppName, "BlockIT sigue funcionando aquí. Para cerrarlo del todo: clic derecho > Salir.", ToolTipIcon.Info);
                    _cfg.TrayHintShown = true;
                    ConfigStore.Save(_cfg);
                }
                return;
            }
            if (!_exiting && e.CloseReason == CloseReason.UserClosing && _cfg.Mode == AppMode.Protegido)
            {
                if (MessageBox.Show(this,
                        "Estás en modo Protegido: los programas sin permiso seguirán bloqueados aunque cierres BlockIT, pero no te avisará de ninguno.\n\n¿Cerrar BlockIT?",
                        Program.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }
            }
            if (!_exiting)
            {
                // Cierre por apagado de Windows o sin bandeja
                ShutdownCleanup();
            }
            base.OnFormClosing(e);
        }

        private void ExitApp(bool askUser)
        {
            if (askUser)
            {
                string msg = "¿Cerrar BlockIT FirewApp?\n\nLas reglas que has creado siguen funcionando en el Firewall de Windows, pero no recibirás avisos de nuevas conexiones.";
                if (_cfg.Mode == AppMode.Protegido)
                    msg += "\n\nAtención: estás en modo Protegido. Los programas sin permiso seguirán bloqueados aunque cierres BlockIT.";
                if (MessageBox.Show(msg, Program.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    return;
            }
            ShutdownCleanup();
            Application.Exit();
        }

        private void ShutdownCleanup()
        {
            if (_exiting) return;
            _exiting = true;
            try
            {
                _uiTimer.Stop();
                _slowTimer.Stop();
                _updateTimer.Stop();
                _monitor.Stop();
                // Sin BlockIT abierto no hace falta llenar el registro de Seguridad
                if (_cfg.Mode != AppMode.Desactivado)
                {
                    string o;
                    AuditMonitor.SetAuditing(false, false, out o);
                }
                SaveLearnedIfDirty(force: true);
                ConfigStore.Save(_cfg);
                _tray.Visible = false;
                _tray.Dispose();
            }
            catch (Exception ex) { Log.Error("Cierre", ex); }
        }

        // ------------------------------------------------------------------ Tareas en segundo plano

        /// <summary>Ejecuta trabajo pesado (firewall, auditoría...) sin congelar la ventana.</summary>
        private void RunBg(string status, Action work, Action done = null)
        {
            _busy = true;
            SetStatus(status);
            UseWaitCursor = true;
            Task.Run(work).ContinueWith(t =>
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke(new Action(() =>
                {
                    _busy = false;
                    UseWaitCursor = false;
                    if (t.IsFaulted)
                    {
                        var ex = t.Exception?.GetBaseException();
                        Log.Error(status, ex);
                        SetStatus("Error: " + ex?.Message);
                        MessageBox.Show(this, "Se ha producido un error:\n" + ex?.Message, Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                    else
                    {
                        SetStatus("Listo");
                    }
                    try { done?.Invoke(); }
                    catch (Exception ex2) { Log.Error("Tras " + status, ex2); }
                }));
            });
        }

        private void SetStatus(string text) => _statusText.Text = text;

        // ------------------------------------------------------------------ Modos

        public static string ModeName(AppMode m)
        {
            switch (m)
            {
                case AppMode.Aprendizaje: return "Aprendizaje";
                case AppMode.SoloAvisar: return "Solo avisar";
                case AppMode.Protegido: return "Protegido";
                default: return "Solo reglas (sin monitor)";
            }
        }

        private void RequestMode(AppMode m)
        {
            if (_busy) return;
            if (m == _cfg.Mode) { UpdateModeUI(); return; }

            if (m == AppMode.Protegido)
            {
                int allows = _rules.Count(r => r.Action == FwAction.Permitir && r.Direction == FwDirection.Salida && !r.IsSystem);
                string msg =
                    "Modo PROTEGIDO\n\n" +
                    "Windows bloqueará TODAS las conexiones salientes de los programas que no tengan permiso. " +
                    "Cuando un programa nuevo lo intente, te aparecerá un aviso para permitirlo o bloquearlo.\n\n" +
                    "BlockIT añadirá permisos básicos para Windows (actualizaciones, DNS, Defender...).\n\n" +
                    "Programas con permiso ahora mismo: " + allows + ".";
                if (allows == 0)
                    msg += "\nConsejo: usa primero el modo Aprendizaje unos días para crear la lista de programas permitidos.";
                msg += "\n\nTambién se activará la auditoría de conexiones de Windows (registro de Seguridad) para poder avisarte.";
                msg += "\n\n¿Activar el modo Protegido?";
                if (MessageBox.Show(this, msg, Program.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                {
                    UpdateModeUI();
                    return;
                }
            }
            else if ((m == AppMode.Aprendizaje || m == AppMode.SoloAvisar) && _cfg.Mode == AppMode.Desactivado)
            {
                // Aviso antes de cambiar la configuración del sistema
                string msg = "Modo " + ModeName(m).ToUpperInvariant() + "\n\n" +
                             "Para ver qué programas se conectan, BlockIT activará la auditoría de conexiones de Windows " +
                             "(\"Conexión de Plataforma de filtrado\" en el registro de Seguridad).\n\n" +
                             "Se desactiva al cerrar BlockIT o al volver al modo Solo reglas. ¿Continuar?";
                if (MessageBox.Show(this, msg, Program.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes)
                {
                    UpdateModeUI();
                    return;
                }
            }
            ApplyMode(m, initial: false);
        }

        private void ApplyMode(AppMode m, bool initial)
        {
            AppMode previous = _cfg.Mode;
            string error = null;

            RunBg("Aplicando modo " + ModeName(m) + "...", () =>
            {
                _monitor.Stop();

                if (m == AppMode.Protegido)
                {
                    if (_cfg.OriginalOutbound.Count == 0)
                        _cfg.OriginalOutbound = FirewallManager.GetDefaultOutbound();
                    FirewallManager.EnsureSystemRules(_ownExe);
                    string e1;
                    if (!FirewallManager.SetDefaultOutboundAll("Block", out e1))
                        error = "No se pudo activar el bloqueo de salida: " + e1;
                }
                else if (_cfg.OriginalOutbound.Count > 0)
                {
                    string e2;
                    if (FirewallManager.SetDefaultOutbound(_cfg.OriginalOutbound, out e2))
                        _cfg.OriginalOutbound.Clear();
                    else
                        error = "No se pudo restaurar la política de salida: " + e2;
                }

                string e3 = null;
                switch (m)
                {
                    case AppMode.Desactivado:
                        if (!initial && previous != AppMode.Desactivado)
                        {
                            string o;
                            AuditMonitor.SetAuditing(false, false, out o);
                        }
                        break;
                    case AppMode.Aprendizaje:
                    case AppMode.SoloAvisar:
                        _monitor.Start(success: true, failure: false, error: out e3);
                        break;
                    case AppMode.Protegido:
                        _monitor.Start(success: false, failure: true, error: out e3);
                        break;
                }
                if (e3 != null) error = (error == null ? "" : error + "\n") + e3;

                _cfg.Mode = m;
                ConfigStore.Save(_cfg);
            }, () =>
            {
                UpdateModeUI();
                RefreshRules();
                if (error != null)
                    MessageBox.Show(this, error, Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                else if (!initial)
                    Balloon(Program.AppName, "Modo " + ModeName(m) + " activado.", ToolTipIcon.Info);
            });
        }

        private void UpdateModeUI()
        {
            string desc;
            switch (_cfg.Mode)
            {
                case AppMode.Aprendizaje: desc = "Registrando qué programas se conectan (no bloquea nada)"; break;
                case AppMode.SoloAvisar: desc = "Avisa de programas nuevos que se conectan (no bloquea)"; break;
                case AppMode.Protegido: desc = "Bloquea todo lo que no esté permitido y pregunta"; break;
                default: desc = "Solo aplica tus reglas, sin vigilar conexiones"; break;
            }
            _modeLabel.Text = "Modo: " + ModeName(_cfg.Mode) + "  ·  " + desc;

            foreach (var kv in _trayModes) kv.Value.Checked = kv.Key == _cfg.Mode;
            SyncModeRadios();
            UpdateTrayIcon();
        }

        private void UpdateTrayIcon()
        {
            Icon ic = _panic ? Icons.Panic : (_cfg.Mode == AppMode.Desactivado ? Icons.Warn : Icons.Normal);
            _tray.Icon = ic;
            string t = "BlockIT - " + (_panic ? "INTERNET CORTADO" : ModeName(_cfg.Mode));
            _tray.Text = t.Length > 63 ? t.Substring(0, 63) : t;
        }

        // ------------------------------------------------------------------ Pánico

        private void TogglePanic()
        {
            if (_busy) return;
            bool turnOn = !_panic;
            if (turnOn && MessageBox.Show(this,
                    "Se va a bloquear TODO el tráfico saliente de este equipo (incluido el navegador, el correo, el escritorio remoto...).\n\n¿Cortar internet ahora?",
                    Program.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return;

            RunBg(turnOn ? "Cortando internet..." : "Restaurando conexión...", () =>
            {
                FirewallManager.SetPanic(turnOn);
                _panic = FirewallManager.IsPanicActive();
            }, () =>
            {
                UpdatePanicUI();
                RefreshRules();
                Balloon(Program.AppName, _panic ? "Internet cortado. Pulsa de nuevo para restaurarlo." : "Conexión restaurada.",
                    _panic ? ToolTipIcon.Warning : ToolTipIcon.Info);
            });
        }

        private void UpdatePanicUI()
        {
            _panicButton.Text = _panic ? "RESTAURAR INTERNET" : "CORTAR INTERNET";
            _panicButton.BackColor = _panic ? Ui.Green : Ui.Red;
            _trayPanic.Text = _panic ? "Restaurar internet" : "Cortar internet (pánico)";
            _trayPanic.Checked = _panic;
            UpdateTrayIcon();
        }

        // ------------------------------------------------------------------ Temporizadores

        private void SlowTick()
        {
            if (_exiting) return;
            SaveLearnedIfDirty(force: false);
            if (_configDirty)
            {
                _configDirty = false;
                ConfigStore.Save(_cfg);
            }
            if (_cfg.TempRules.Any(r => r.Expires <= DateTime.Now) && !_busy)
                RunBg("Quitando permisos temporales caducados...", CleanExpiredTempRules, RefreshRules);
        }

        private void CleanExpiredTempRules()
        {
            var expired = _cfg.TempRules.Where(r => r.Expires <= DateTime.Now).ToList();
            foreach (var r in expired)
            {
                try { FirewallManager.RemoveByName(r.Name); }
                catch (Exception ex) { Log.Error("Quitar regla temporal", ex); }
                _cfg.TempRules.Remove(r);
            }
            if (expired.Count > 0) ConfigStore.Save(_cfg);
        }

        private bool _checkingUpdate;
        private bool _installingUpdate;
        private UpdateInfo _pendingUpdate;

        private void UpdateTick()
        {
            // Primera comprobación nada más abrir; después cada 6 horas.
            _updateTimer.Interval = 6 * 60 * 60 * 1000;
            if (_cfg.AutoUpdate) CheckForUpdates(manual: false);
        }

        private void CheckForUpdates(bool manual)
        {
            if (_checkingUpdate || _installingUpdate) return;
            _checkingUpdate = true;
            string url = _cfg.UpdateUrl;
            if (manual) SetUpdateStatus("Buscando actualizaciones...");

            Task.Run(() =>
            {
                string err;
                var info = Updater.Check(url, out err);
                return Tuple.Create(info, err);
            }).ContinueWith(t =>
            {
                if (IsDisposed) return;
                BeginInvoke(new Action(() =>
                {
                    _checkingUpdate = false;
                    _cfg.LastUpdateCheck = DateTime.Now;
                    _configDirty = true;
                    var info = t.IsFaulted ? null : t.Result.Item1;
                    string err = t.IsFaulted ? t.Exception?.GetBaseException().Message : t.Result.Item2;

                    if (info == null)
                    {
                        SetUpdateStatus(err != null ? "No se pudo comprobar: " + err : "Tienes la última versión (" + Updater.CurrentVersionText + ").");
                        if (manual && err != null)
                            MessageBox.Show(this, "No se pudo comprobar si hay actualizaciones:\n" + err, Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                        else if (manual)
                            MessageBox.Show(this, "Ya tienes la última versión (" + Updater.CurrentVersionText + ").", Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }

                    bool isNew = _pendingUpdate == null || _pendingUpdate.Version != info.Version;
                    _pendingUpdate = info;
                    ShowUpdateButton();
                    SetUpdateStatus("Hay una versión nueva: " + info.Version.ToString(3) + ".");

                    if (manual || (Visible && isNew))
                        AskUpdate();
                    else if (isNew)
                        Balloon("Nueva versión de BlockIT", "Está disponible la versión " + info.Version.ToString(3) + ". Haz clic aquí para actualizar.", ToolTipIcon.Info);
                }));
            });
        }

        private void ShowUpdateButton()
        {
            if (_pendingUpdate == null) { _updateButton.Visible = false; return; }
            _updateButton.Text = "Actualizar a " + _pendingUpdate.Version.ToString(3);
            _updateButton.Visible = true;
            _updateButton.Enabled = !_installingUpdate;
            _updateButton.Parent?.PerformLayout();
            PositionHeaderButtons();
        }

        /// <summary>Pregunta si actualizar ahora, mostrando las novedades.</summary>
        private void AskUpdate()
        {
            var info = _pendingUpdate;
            if (info == null || _installingUpdate) return;
            ShowMain();

            string notes = CleanNotes(info.Notes);
            string msg = "Hay una versión nueva de BlockIT FirewApp.\n\n" +
                         "Tu versión: " + Updater.CurrentVersionText + "\n" +
                         "Nueva versión: " + info.Version.ToString(3) + "\n";
            if (notes.Length > 0) msg += "\nNovedades:\n" + notes + "\n";
            msg += "\n¿Actualizar ahora? BlockIT se cerrará y se volverá a abrir solo en unos segundos. Tus reglas no se tocan.";

            if (MessageBox.Show(this, msg, "Actualización disponible - " + Program.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                InstallUpdate(info);
        }

        /// <summary>Notas de la versión en texto limpio y corto (sin firmas de commits ni enlaces).</summary>
        private static string CleanNotes(string notes)
        {
            if (string.IsNullOrWhiteSpace(notes)) return "";
            var lines = notes.Replace("\r", "").Split('\n')
                .Select(l => l.Trim())
                .Where(l => l.Length > 0 &&
                            !l.StartsWith("Co-Authored-By", StringComparison.OrdinalIgnoreCase) &&
                            !l.StartsWith("Claude-Session", StringComparison.OrdinalIgnoreCase) &&
                            !l.StartsWith("**Full Changelog", StringComparison.OrdinalIgnoreCase) &&
                            !l.StartsWith("## What's Changed", StringComparison.OrdinalIgnoreCase) &&
                            !l.StartsWith("Descarga:", StringComparison.OrdinalIgnoreCase) &&
                            !l.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                .Select(l => l.TrimStart('#', ' ').Replace("**", ""))
                .ToList();
            string text = string.Join("\n", lines);
            if (text.Length > 700) text = text.Substring(0, 700).TrimEnd() + "...";
            return text;
        }

        private void InstallUpdate(UpdateInfo info)
        {
            if (_installingUpdate) return;
            _installingUpdate = true;
            bool minimized = !Visible;
            _updateButton.Enabled = false;
            _updateButton.Text = "Descargando...";
            SetStatus("Descargando la versión " + info.Version.ToString(3) + "...");
            SetUpdateStatus("Descargando la versión " + info.Version.ToString(3) + "...");
            UseWaitCursor = true;

            Task.Run(() =>
            {
                string err;
                bool ok = Updater.DownloadAndApply(info, minimized, out err);
                return Tuple.Create(ok, err);
            }).ContinueWith(t =>
            {
                if (IsDisposed) return;
                BeginInvoke(new Action(() =>
                {
                    UseWaitCursor = false;
                    bool ok = !t.IsFaulted && t.Result.Item1;
                    if (!ok)
                    {
                        _installingUpdate = false;
                        string err = t.IsFaulted ? t.Exception?.GetBaseException().Message : t.Result.Item2;
                        SetUpdateStatus("Error al actualizar: " + err);
                        SetStatus("Error al actualizar");
                        ShowUpdateButton();
                        MessageBox.Show(this, "No se pudo actualizar:\n" + err + "\n\nPuedes volver a intentarlo más tarde.", Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    // La versión nueva ya está arrancando y espera a que esta se cierre.
                    ShutdownCleanup();
                    Application.Exit();
                }));
            });
        }

        // ------------------------------------------------------------------ Arrastrar y soltar

        private void OnFilesDropped(string[] items)
        {
            if (items == null || items.Length == 0) return;
            // Diferimos para no bloquear al Explorador mientras se muestra el cuadro de selección
            BeginInvoke(new Action(() =>
            {
                ShowMain();
                _tabs.SelectedTab = _tabRules;
                AddFromPaths(items);
            }));
        }

        // ------------------------------------------------------------------ Utilidades

        internal static void OpenLocation(string path)
        {
            if (string.IsNullOrEmpty(path) || path == "System") return;
            try
            {
                if (File.Exists(path))
                {
                    Process.Start("explorer.exe", "/select,\"" + path + "\"");
                    return;
                }
                // El programa ya no existe: abrimos la carpeta más cercana que sí exista
                string dir = Path.GetDirectoryName(path);
                while (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    dir = Path.GetDirectoryName(dir);
                if (!string.IsNullOrEmpty(dir))
                    Process.Start("explorer.exe", "\"" + dir + "\"");
                else
                    MessageBox.Show("No existe el programa ni ninguna de sus carpetas:\n" + path, Program.AppName,
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { Log.Error("Abrir ubicación", ex); }
        }

        internal static string DisplayName(string path)
        {
            if (string.IsNullOrEmpty(path)) return "(todos los programas)";
            if (path == "System") return "System";
            try { return Path.GetFileName(path); } catch { return path; }
        }
    }
}

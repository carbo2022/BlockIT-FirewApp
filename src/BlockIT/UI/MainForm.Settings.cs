using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using BlockIT.Core;

namespace BlockIT.UI
{
    public partial class MainForm
    {
        private readonly Dictionary<AppMode, RadioButton> _modeRadios = new Dictionary<AppMode, RadioButton>();
        private bool _syncingRadios;
        private readonly CheckBox _chkStartup = new CheckBox { Text = "Iniciar BlockIT con Windows (en la bandeja, sin aviso de UAC)", AutoSize = true };
        private readonly CheckBox _chkTray = new CheckBox { Text = "Al cerrar la ventana, seguir funcionando en la bandeja del sistema", AutoSize = true };
        private readonly NumericUpDown _numPrompt = new NumericUpDown { Minimum = 5, Maximum = 300, Width = 60 };
        private readonly CheckBox _chkAutoUpdate = new CheckBox { Text = "Al abrir BlockIT, avisar si hay una versión nueva", AutoSize = true };
        private readonly TextBox _txtUpdateUrl = new TextBox { Width = 560 };
        private readonly Label _lblUpdate = new Label { AutoSize = true, ForeColor = Ui.Gray };

        private void BuildSettingsTab(TabPage page)
        {
            page.AutoScroll = true;
            var root = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                Padding = new Padding(12)
            };

            // ---- Modo
            var gMode = Group("Modo de funcionamiento");
            var modeFlow = InnerFlow();
            AddModeRadio(modeFlow, AppMode.Desactivado, "Solo reglas",
                "Aplica tus reglas de bloquear/permitir. No vigila las conexiones.");
            AddModeRadio(modeFlow, AppMode.Aprendizaje, "Aprendizaje",
                "No bloquea nada: apunta qué programas se conectan a internet para crear después tu lista de permitidos.");
            AddModeRadio(modeFlow, AppMode.SoloAvisar, "Solo avisar",
                "Te avisa cuando un programa nuevo (no de Windows) se conecta, para bloquearlo o permitirlo. No bloquea por sí mismo. Ideal para equipos de clientes.");
            AddModeRadio(modeFlow, AppMode.Protegido, "Protegido",
                "Bloquea la salida de todo lo que no esté permitido y pregunta por cada programa nuevo. Máxima seguridad.");
            gMode.Controls.Add(modeFlow);
            root.Controls.Add(gMode);

            // ---- General
            var gGeneral = Group("General");
            var genFlow = InnerFlow();
            genFlow.Controls.Add(_chkStartup);
            genFlow.Controls.Add(_chkTray);
            var promptRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 0) };
            promptRow.Controls.Add(new Label { Text = "Los avisos de conexión se cierran solos tras", AutoSize = true, Margin = new Padding(0, 5, 4, 0) });
            promptRow.Controls.Add(_numPrompt);
            promptRow.Controls.Add(new Label { Text = "segundos", AutoSize = true, Margin = new Padding(4, 5, 0, 0) });
            genFlow.Controls.Add(promptRow);
            gGeneral.Controls.Add(genFlow);
            root.Controls.Add(gGeneral);

            // ---- Actualizaciones
            var gUpd = Group("Actualizaciones");
            var updFlow = InnerFlow();
            updFlow.Controls.Add(new Label { Text = "Versión instalada: " + Updater.CurrentVersionText, AutoSize = true, Font = Ui.BoldFont, Margin = new Padding(0, 0, 0, 6) });
            updFlow.Controls.Add(_chkAutoUpdate);
            updFlow.Controls.Add(new Label { Text = "Dirección de actualización (GitHub Releases):", AutoSize = true, Margin = new Padding(0, 8, 0, 2) });
            updFlow.Controls.Add(_txtUpdateUrl);
            var updRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 6, 0, 0) };
            updRow.Controls.Add(Ui.Btn("Buscar actualizaciones ahora", (s, e) => CheckForUpdates(manual: true), G.Download));
            updRow.Controls.Add(_lblUpdate);
            _lblUpdate.Margin = new Padding(6, 6, 0, 0);
            updFlow.Controls.Add(updRow);
            gUpd.Controls.Add(updFlow);
            root.Controls.Add(gUpd);

            // ---- Mantenimiento
            var gMaint = Group("Mantenimiento");
            var mFlow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Location = new Point(10, 24), Font = Ui.BaseFont, Padding = new Padding(4, 4, 4, 0) };
            var restore = Ui.Btn("Restaurar Windows (quitar todo lo de BlockIT)", (s, e) => RestoreWindows(), G.Warning, Ui.Red);
            restore.ForeColor = Ui.Red;
            mFlow.Controls.Add(restore);
            mFlow.Controls.Add(Ui.Btn("Abrir Firewall de Windows", (s, e) => StartSafe("wf.msc"), G.Shield));
            mFlow.Controls.Add(Ui.Btn("Abrir carpeta de datos", (s, e) => StartSafe(ConfigStore.DataFolder), G.Folder));
            mFlow.Controls.Add(Ui.Btn("Volver a avisar de todos los programas", (s2, e2) =>
            {
                _cfg.KnownApps.Clear();
                _promptCooldown.Clear();
                ConfigStore.Save(_cfg);
                SetStatus("Se volverá a avisar de todos los programas.");
            }, G.Refresh));
            gMaint.Controls.Add(mFlow);
            root.Controls.Add(gMaint);

            var about = new Label
            {
                Text = "BlockIT FirewApp · SATYCOM · Trabaja sobre el Firewall de Windows: no instala drivers ni servicios.\n" +
                       "Configuración y registro en: " + ConfigStore.DataFolder,
                AutoSize = true,
                ForeColor = Ui.Gray,
                Margin = new Padding(4, 10, 0, 0)
            };
            root.Controls.Add(about);

            page.Controls.Add(root);

            // Valores iniciales
            _chkTray.Checked = _cfg.MinimizeToTray;
            _chkAutoUpdate.Checked = _cfg.AutoUpdate;
            _txtUpdateUrl.Text = _cfg.UpdateUrl;
            _numPrompt.Value = Math.Max(5, Math.Min(300, _cfg.PromptSeconds));
            _lblUpdate.Text = _cfg.LastUpdateCheck > DateTime.MinValue ? "Última comprobación: " + _cfg.LastUpdateCheck.ToString("dd/MM/yyyy HH:mm") : "";

            // El estado real de la tarea programada se lee al arrancar
            _chkStartup.Checked = _cfg.StartWithWindows;
            System.Threading.Tasks.Task.Run(() => StartupManager.IsEnabled()).ContinueWith(t =>
            {
                if (IsDisposed || t.IsFaulted) return;
                BeginInvoke(new Action(() =>
                {
                    _syncingRadios = true;
                    _chkStartup.Checked = t.Result;
                    _cfg.StartWithWindows = t.Result;
                    _syncingRadios = false;
                }));
            });

            _chkTray.CheckedChanged += (s, e) => { _cfg.MinimizeToTray = _chkTray.Checked; ConfigStore.Save(_cfg); };
            _chkAutoUpdate.CheckedChanged += (s, e) =>
            {
                _cfg.AutoUpdate = _chkAutoUpdate.Checked;
                ConfigStore.Save(_cfg);
                if (_cfg.AutoUpdate) _updateTimer.Start(); else _updateTimer.Stop();
            };
            _txtUpdateUrl.Leave += (s, e) =>
            {
                string url = _txtUpdateUrl.Text.Trim();
                if (url.Length == 0) url = new AppConfig().UpdateUrl;
                _txtUpdateUrl.Text = url;
                _cfg.UpdateUrl = url;
                ConfigStore.Save(_cfg);
            };
            _numPrompt.ValueChanged += (s, e) => { _cfg.PromptSeconds = (int)_numPrompt.Value; _configDirty = true; };
            _chkStartup.CheckedChanged += (s, e) =>
            {
                if (_syncingRadios) return;
                bool on = _chkStartup.Checked;
                string output = null;
                bool ok = false;
                RunBg(on ? "Activando inicio con Windows..." : "Quitando inicio con Windows...", () =>
                {
                    ok = on ? StartupManager.Enable(_ownExe, out output) : StartupManager.Disable(out output);
                }, () =>
                {
                    if (!ok)
                    {
                        MessageBox.Show(this, "No se pudo cambiar el inicio con Windows:\n" + output, Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        _syncingRadios = true;
                        _chkStartup.Checked = !on;
                        _syncingRadios = false;
                        return;
                    }
                    _cfg.StartWithWindows = on;
                    ConfigStore.Save(_cfg);
                    if (on)
                        SetStatus("BlockIT se iniciará con Windows desde: " + _ownExe + " (si mueves el .exe, vuelve a activar esta opción).");
                });
            };
        }

        private static GroupBox Group(string title)
        {
            return new GroupBox
            {
                Text = title,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                MinimumSize = new Size(780, 0),
                Padding = new Padding(10, 6, 10, 8),
                Margin = new Padding(0, 0, 0, 12),
                Font = Ui.BoldFont
            };
        }

        private static FlowLayoutPanel InnerFlow()
        {
            return new FlowLayoutPanel
            {
                Location = new Point(10, 24),
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Font = Ui.BaseFont,
                Padding = new Padding(4, 4, 4, 0)
            };
        }

        private void AddModeRadio(FlowLayoutPanel parent, AppMode mode, string title, string description)
        {
            var rb = new RadioButton { Text = title, AutoSize = true, Font = Ui.BoldFont, Margin = new Padding(0, 6, 0, 0) };
            var lbl = new Label { Text = description, AutoSize = true, MaximumSize = new Size(740, 0), ForeColor = Ui.Gray, Margin = new Padding(18, 0, 0, 2) };
            rb.CheckedChanged += (s, e) =>
            {
                if (_syncingRadios || !rb.Checked) return;
                RequestMode(mode);
            };
            _modeRadios[mode] = rb;
            parent.Controls.Add(rb);
            parent.Controls.Add(lbl);
        }

        private void SyncModeRadios()
        {
            _syncingRadios = true;
            foreach (var kv in _modeRadios) kv.Value.Checked = kv.Key == _cfg.Mode;
            _syncingRadios = false;
            UpdateActivityHint();
        }

        private void SetUpdateStatus(string text) => _lblUpdate.Text = text;

        private static void StartSafe(string target)
        {
            try { Process.Start(target); }
            catch (Exception ex) { Log.Error("Abrir " + target, ex); }
        }

        private void RestoreWindows()
        {
            if (_busy) return;
            if (MessageBox.Show(this,
                    "Se van a quitar TODAS las reglas de BlockIT, se restaurará la política de salida del firewall, " +
                    "se desactivará la auditoría de conexiones y el inicio con Windows.\n\n" +
                    "El Firewall de Windows quedará como estaba antes de usar BlockIT. ¿Continuar?",
                    Program.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return;

            string problems = "";
            RunBg("Restaurando Windows...", () =>
            {
                _monitor.Stop();
                string o;
                AuditMonitor.SetAuditing(false, false, out o);
                FirewallManager.RemoveAll(includeSystem: true);
                if (_cfg.OriginalOutbound.Count > 0)
                {
                    string err;
                    if (FirewallManager.SetDefaultOutbound(_cfg.OriginalOutbound, out err)) _cfg.OriginalOutbound.Clear();
                    else problems += "No se pudo restaurar la política de salida: " + err + "\n";
                }
                else
                {
                    // Si por cualquier motivo la salida quedó bloqueada, la dejamos en el valor por defecto de Windows (permitir)
                    var current = FirewallManager.GetDefaultOutbound();
                    if (current.Contains("Block"))
                    {
                        string err;
                        if (!FirewallManager.SetDefaultOutboundAll("NotConfigured", out err))
                            problems += "No se pudo restaurar la política de salida: " + err + "\n";
                    }
                }
                if (StartupManager.IsEnabled())
                {
                    string so;
                    StartupManager.Disable(out so);
                }
                _cfg.Mode = AppMode.Desactivado;
                _cfg.StartWithWindows = false;
                _cfg.TempRules.Clear();
                _cfg.KnownApps.Clear();
                ConfigStore.Save(_cfg);
            }, () =>
            {
                _panic = false;
                _syncingRadios = true;
                _chkStartup.Checked = false;
                _syncingRadios = false;
                UpdateModeUI();
                UpdatePanicUI();
                RefreshRules();
                MessageBox.Show(this, problems.Length == 0 ? "Windows restaurado. BlockIT queda en modo Solo reglas, sin reglas." : problems,
                    Program.AppName, MessageBoxButtons.OK, problems.Length == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            });
        }
    }
}

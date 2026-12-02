using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using BlockIT.Core;

namespace BlockIT.UI
{
    public enum PromptResult { Ignore, Allow, AllowTemp, Block }

    /// <summary>
    /// Aviso que aparece en la esquina inferior derecha cuando un programa intenta conectarse.
    /// No roba el foco: el usuario puede seguir trabajando.
    /// </summary>
    public class PromptForm : Form
    {
        public ConnEvent Event { get; }
        public PromptResult Result { get; private set; } = PromptResult.Ignore;

        private readonly Timer _timer = new Timer { Interval = 1000 };
        private int _secondsLeft;
        private readonly Label _countdown;
        private readonly bool _blockedMode;

        public PromptForm(ConnEvent ev, bool blockedMode, int seconds, string signer)
        {
            Event = ev;
            _blockedMode = blockedMode;
            _secondsLeft = Math.Max(5, seconds);

            Text = Program.AppName;
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            Font = Ui.BaseFont;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(480, 214);
            BackColor = Color.White;

            var stripe = new Panel { Dock = DockStyle.Left, Width = 6, BackColor = blockedMode ? Ui.Red : Ui.Orange };

            string name = ev.App == "System" ? "System" : Path.GetFileName(ev.App);
            var title = new Label
            {
                Text = blockedMode ? "Conexión bloqueada" : "Nueva conexión saliente",
                Font = Ui.BigFont,
                ForeColor = blockedMode ? Ui.Red : Ui.Orange,
                Location = new Point(58, 10),
                AutoSize = true
            };
            var app = new Label
            {
                Text = name,
                Font = Ui.TitleFont,
                Location = new Point(56, 32),
                Size = new Size(410, 30),
                AutoEllipsis = true
            };
            var appIcon = new PictureBox
            {
                Location = new Point(16, 16),
                Size = new Size(36, 36),
                SizeMode = PictureBoxSizeMode.Zoom,
                Image = AppIcons.Large(ev.App) ?? Ui.Glyph(G.App, Ui.Gray, 32)
            };
            var details = new Label
            {
                Text = (blockedMode ? "Ha intentado conectarse a " : "Se ha conectado a ") + ev.DestinationText + " (" + ev.Protocol + ")" +
                       Environment.NewLine + "Firmado por: " + (string.IsNullOrEmpty(signer) ? "..." : signer) +
                       Environment.NewLine + ev.App,
                Location = new Point(18, 66),
                Size = new Size(450, 58),
                ForeColor = Color.FromArgb(60, 60, 60),
                AutoEllipsis = true
            };
            var tip = new ToolTip();
            tip.SetToolTip(details, ev.App);

            var buttons = new FlowLayoutPanel
            {
                Location = new Point(16, 130),
                Size = new Size(460, 40),
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false
            };

            if (blockedMode)
            {
                buttons.Controls.Add(MakeButton("Permitir siempre", Ui.Green, PromptResult.Allow, G.Unlock));
                buttons.Controls.Add(MakeButton("Permitir 1 hora", Ui.Blue, PromptResult.AllowTemp, G.History));
                buttons.Controls.Add(MakeButton("Bloquear siempre", Ui.Red, PromptResult.Block, G.Lock));
            }
            else
            {
                buttons.Controls.Add(MakeButton("Permitir", Ui.Green, PromptResult.Allow, G.Unlock));
                buttons.Controls.Add(MakeButton("Bloquear", Ui.Red, PromptResult.Block, G.Lock));
                buttons.Controls.Add(MakeButton("No avisar más", Ui.Gray, PromptResult.Ignore, G.Cancel));
            }

            _countdown = new Label
            {
                Location = new Point(18, 182),
                Size = new Size(450, 20),
                ForeColor = Ui.Gray
            };

            Controls.Add(_countdown);
            Controls.Add(buttons);
            Controls.Add(details);
            Controls.Add(app);
            Controls.Add(appIcon);
            Controls.Add(title);
            Controls.Add(stripe);

            UpdateCountdown();
            _timer.Tick += (s, e) =>
            {
                _secondsLeft--;
                if (_secondsLeft <= 0)
                {
                    Result = _blockedMode ? PromptResult.Ignore : PromptResult.Ignore;
                    Close();
                }
                else UpdateCountdown();
            };
        }

        /// <summary>Al cerrar sin responder: en Protegido sigue bloqueado; en Solo avisar se volverá a avisar más tarde.</summary>
        public bool AnsweredByUser { get; private set; }

        private void UpdateCountdown()
        {
            _countdown.Text = _blockedMode
                ? "Si no respondes, seguirá bloqueado (se cerrará en " + _secondsLeft + " s)."
                : "Si no respondes, se permitirá y te volveré a avisar más tarde (" + _secondsLeft + " s).";
        }

        private Button MakeButton(string text, Color color, PromptResult result, string glyph)
        {
            var b = new Button
            {
                Text = text,
                Size = new Size(146, 34),
                FlatStyle = FlatStyle.Flat,
                BackColor = color,
                ForeColor = Color.White,
                Font = Ui.BoldFont,
                Margin = new Padding(0, 0, 6, 0)
            };
            b.FlatAppearance.BorderSize = 0;
            b.Cursor = Cursors.Hand;
            var img = Ui.Glyph(glyph, Color.White, 16);
            if (img != null)
            {
                b.Image = img;
                b.ImageAlign = ContentAlignment.MiddleLeft;
                b.TextImageRelation = TextImageRelation.ImageBeforeText;
                b.Padding = new Padding(6, 0, 4, 0);
            }
            b.Click += (s, e) =>
            {
                Result = result;
                AnsweredByUser = true;
                Close();
            };
            return b;
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
                return cp;
            }
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            var wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Right - Width - 12, wa.Bottom - Height - 12);
            _timer.Start();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _timer.Stop();
            _timer.Dispose();
            base.OnFormClosed(e);
        }
    }
}

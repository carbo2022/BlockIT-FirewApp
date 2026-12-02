using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BlockIT.UI
{
    /// <summary>ListView con doble búfer (sin parpadeo al refrescar) e iconos de programa.</summary>
    public class DBListView : ListView
    {
        public DBListView()
        {
            DoubleBuffered = true;
            View = View.Details;
            FullRowSelect = true;
            HideSelection = false;
            GridLines = false;
            BorderStyle = BorderStyle.None;
            SmallImageList = AppIcons.List;
            AppIcons.Register(this);
        }

        public ColumnHeader AddColumn(string text, int width)
        {
            var c = Columns.Add(text, width);
            return c;
        }
    }

    /// <summary>Iconos de la fuente de símbolos de Windows (Segoe Fluent Icons en Windows 11, Segoe MDL2 Assets en Windows 10).</summary>
    internal static class G
    {
        public const string Add = "";
        public const string Cancel = "";
        public const string Settings = "";
        public const string Search = "";
        public const string Refresh = "";
        public const string Lock = "";
        public const string Unlock = "";
        public const string Delete = "";
        public const string Globe = "";
        public const string Warning = "";
        public const string Power = "";
        public const string History = "";
        public const string Lightbulb = "";
        public const string Download = "";
        public const string Upload = "";
        public const string Switch = "";
        public const string Folder = "";
        public const string Copy = "";
        public const string Accept = "";
        public const string Info = "";
        public const string Network = "";
        public const string Shield = "";
        public const string OpenFolder = "";
        public const string App = "";
        public const string CheckList = "";
    }

    internal static class Ui
    {
        public static readonly Font BaseFont = new Font("Segoe UI", 9f);
        public static readonly Font BoldFont = new Font("Segoe UI", 9f, FontStyle.Bold);
        public static readonly Font TitleFont = new Font("Segoe UI Semibold", 14f);
        public static readonly Font BigFont = new Font("Segoe UI", 10.5f, FontStyle.Bold);

        public static readonly Color Blue = Color.FromArgb(30, 110, 220);
        public static readonly Color Red = Color.FromArgb(200, 40, 40);
        public static readonly Color Green = Color.FromArgb(20, 140, 60);
        public static readonly Color Orange = Color.FromArgb(220, 130, 10);
        public static readonly Color Gray = Color.FromArgb(120, 120, 120);
        public static readonly Color Dark = Color.FromArgb(50, 50, 50);
        public static readonly Color HeaderBack = Color.FromArgb(24, 38, 64);
        public static readonly Color Border = Color.FromArgb(210, 214, 220);
        public static readonly Color Hover = Color.FromArgb(232, 240, 252);
        public static readonly Color PageBack = Color.FromArgb(246, 247, 249);

        private static float? _scale;

        /// <summary>Escala de pantalla (1 = 100 %, 1.25 = 125 %...).</summary>
        public static float Scale
        {
            get
            {
                if (_scale == null)
                {
                    try
                    {
                        using (var g = Graphics.FromHwnd(IntPtr.Zero)) _scale = g.DpiX / 96f;
                    }
                    catch { _scale = 1f; }
                }
                return _scale.Value;
            }
        }

        public static int S(int px) => (int)Math.Round(px * Scale);

        private static bool _fontChecked;
        private static string _iconFont;

        private static string IconFont
        {
            get
            {
                if (_fontChecked) return _iconFont;
                _fontChecked = true;
                try
                {
                    using (var fonts = new InstalledFontCollection())
                    {
                        foreach (var f in fonts.Families)
                        {
                            if (f.Name == "Segoe Fluent Icons") { _iconFont = f.Name; break; }
                            if (f.Name == "Segoe MDL2 Assets") _iconFont = f.Name;
                        }
                    }
                }
                catch { }
                return _iconFont;
            }
        }

        private static readonly Dictionary<string, Bitmap> GlyphCache = new Dictionary<string, Bitmap>();

        /// <summary>Dibuja un icono de la fuente de símbolos de Windows. Devuelve null si la fuente no está.</summary>
        public static Bitmap Glyph(string glyph, Color color, int size = 16)
        {
            if (glyph == null || IconFont == null) return null;
            int px = S(size);
            string key = glyph + "|" + color.ToArgb() + "|" + px;
            lock (GlyphCache)
            {
                Bitmap cached;
                if (GlyphCache.TryGetValue(key, out cached)) return cached;
                var bmp = new Bitmap(px, px);
                try
                {
                    using (var g = Graphics.FromImage(bmp))
                    using (var font = new Font(IconFont, px * 0.78f, GraphicsUnit.Pixel))
                    using (var brush = new SolidBrush(color))
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    {
                        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.DrawString(glyph, font, brush, new RectangleF(0, 0, px, px), sf);
                    }
                }
                catch { }
                GlyphCache[key] = bmp;
                return bmp;
            }
        }

        public static Button Btn(string text, EventHandler onClick, string glyph = null, Color? glyphColor = null)
        {
            var b = new Button
            {
                Text = text,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(8, 4, 8, 4),
                Margin = new Padding(0, 0, 6, 6),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.White,
                ForeColor = Dark,
                Cursor = Cursors.Hand,
                UseVisualStyleBackColor = false
            };
            b.FlatAppearance.BorderColor = Border;
            b.FlatAppearance.MouseOverBackColor = Hover;
            b.FlatAppearance.MouseDownBackColor = Color.FromArgb(210, 225, 248);
            var img = Glyph(glyph, glyphColor ?? Blue);
            if (img != null)
            {
                b.Image = img;
                b.ImageAlign = ContentAlignment.MiddleLeft;
                b.TextImageRelation = TextImageRelation.ImageBeforeText;
            }
            if (onClick != null) b.Click += onClick;
            return b;
        }

        /// <summary>Botón principal (fondo de color).</summary>
        public static Button Primary(string text, EventHandler onClick, string glyph, Color back)
        {
            var b = Btn(text, onClick, glyph, Color.White);
            b.BackColor = back;
            b.ForeColor = Color.White;
            b.Font = BoldFont;
            b.FlatAppearance.BorderColor = back;
            b.FlatAppearance.MouseOverBackColor = ControlPaint.Light(back, 0.2f);
            b.FlatAppearance.MouseDownBackColor = ControlPaint.Dark(back, 0.1f);
            return b;
        }

        public static FlowLayoutPanel Toolbar()
        {
            return new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = true,
                Padding = new Padding(8, 8, 8, 2)
            };
        }

        public static Label Hint(string text)
        {
            return new Label
            {
                Text = text,
                Dock = DockStyle.Top,
                AutoSize = false,
                Height = S(34),
                ForeColor = Gray,
                Padding = new Padding(10, 2, 10, 2),
                TextAlign = ContentAlignment.MiddleLeft
            };
        }

        public static Label Inline(string text)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                Margin = new Padding(6, 8, 2, 0)
            };
        }
    }

    /// <summary>
    /// Iconos reales de los programas (los del propio .exe) para las listas.
    /// Se cargan en segundo plano y se comparten entre todas las listas.
    /// </summary>
    internal static class AppIcons
    {
        public static readonly ImageList List = new ImageList
        {
            ColorDepth = ColorDepth.Depth32Bit,
            ImageSize = new Size(Ui.S(20), Ui.S(20))
        };

        private static readonly List<WeakReference> Views = new List<WeakReference>();
        private static readonly ConcurrentDictionary<string, bool> Loading = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<string, Icon> LargeCache = new ConcurrentDictionary<string, Icon>(StringComparer.OrdinalIgnoreCase);
        private static Control _ui;

        public static void Register(ListView lv)
        {
            lock (Views) Views.Add(new WeakReference(lv));
        }

        /// <summary>Control usado para volver al hilo de la interfaz (la ventana principal).</summary>
        public static void SetUiControl(Control c) => _ui = c;

        /// <summary>Clave del icono para un programa. Lo empieza a cargar si aún no está.</summary>
        public static string Key(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            string key = path.ToLowerInvariant();
            if (List.Images.ContainsKey(key)) return key;
            if (Loading.TryAdd(key, true))
            {
                Task.Run(() =>
                {
                    Bitmap bmp = null;
                    try
                    {
                        Icon ic = null;
                        if (path == "System") ic = SystemIcons.WinLogo;
                        else if (File.Exists(path)) ic = Icon.ExtractAssociatedIcon(path);
                        if (ic != null)
                        {
                            LargeCache[key] = ic;
                            int s = List.ImageSize.Width;
                            bmp = new Bitmap(s, s);
                            using (var g = Graphics.FromImage(bmp))
                            {
                                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                                using (var src = ic.ToBitmap()) g.DrawImage(src, 0, 0, s, s);
                            }
                        }
                    }
                    catch { }
                    if (bmp == null) bmp = Ui.Glyph(G.App, Ui.Gray, 20);
                    var ui = _ui;
                    if (bmp == null || ui == null || ui.IsDisposed || !ui.IsHandleCreated) return;
                    try
                    {
                        ui.BeginInvoke(new Action(() =>
                        {
                            if (!List.Images.ContainsKey(key)) List.Images.Add(key, bmp);
                            InvalidateViews();
                        }));
                    }
                    catch { }
                });
            }
            return key;
        }

        /// <summary>Icono grande (32 px) para los avisos.</summary>
        public static Image Large(string path)
        {
            try
            {
                Icon ic;
                if (LargeCache.TryGetValue((path ?? "").ToLowerInvariant(), out ic)) return ic.ToBitmap();
                if (path == "System") return SystemIcons.WinLogo.ToBitmap();
                if (File.Exists(path)) return Icon.ExtractAssociatedIcon(path).ToBitmap();
            }
            catch { }
            return null;
        }

        private static void InvalidateViews()
        {
            lock (Views)
            {
                Views.RemoveAll(w => !w.IsAlive);
                foreach (var w in Views)
                    if (w.Target is ListView lv && !lv.IsDisposed && lv.Visible) lv.Invalidate();
            }
        }
    }
}

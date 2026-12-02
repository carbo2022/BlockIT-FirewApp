using System;
using System.Drawing;
using System.Windows.Forms;

namespace BlockIT.UI
{
    /// <summary>ListView con doble búfer (sin parpadeo al refrescar).</summary>
    public class DBListView : ListView
    {
        public DBListView()
        {
            DoubleBuffered = true;
            View = View.Details;
            FullRowSelect = true;
            HideSelection = false;
            GridLines = false;
        }

        public ColumnHeader AddColumn(string text, int width)
        {
            var c = Columns.Add(text, width);
            return c;
        }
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
        public static readonly Color HeaderBack = Color.FromArgb(24, 38, 64);

        public static Button Btn(string text, EventHandler onClick)
        {
            var b = new Button
            {
                Text = text,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(6, 2, 6, 2),
                Margin = new Padding(0, 0, 6, 6),
                UseVisualStyleBackColor = true
            };
            if (onClick != null) b.Click += onClick;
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
                Height = 34,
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
                Margin = new Padding(6, 6, 2, 0)
            };
        }
    }
}

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace A9Tray
{
    static class Theme
    {
        public static readonly Color Back = Color.FromArgb(14, 14, 14), Card = Color.FromArgb(26, 26, 26);
        public static readonly Color Control = Color.FromArgb(44, 44, 44), Hover = Color.FromArgb(58, 58, 58);
        public static readonly Color Text = Color.FromArgb(238, 238, 238), Muted = Color.FromArgb(165, 165, 165);
        public static readonly Color Good = Color.FromArgb(92, 214, 132), Bad = Color.FromArgb(255, 107, 107);
        public static float Scale = 1;
        public static int S(int v) { return (int)Math.Round(v * Scale); }
        // Pixel sizes, so text scales by the same factor as the layout.
        public static Font Font(float px, bool bold)
        {
            return new Font(bold ? "Segoe UI Semibold" : "Segoe UI", px * Scale, GraphicsUnit.Pixel);
        }

        public static void Fill(Graphics g, Rectangle r, int radius, Color c)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Round(r, radius)) using (var b = new SolidBrush(c)) g.FillPath(b, p);
        }

        public static GraphicsPath Round(Rectangle r, int radius)
        {
            var p = new GraphicsPath();
            int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d < 2) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    sealed class Card : Panel
    {
        public Card() { DoubleBuffered = true; BackColor = Theme.Back; ResizeRedraw = true; }
        protected override void OnPaint(PaintEventArgs e) { Theme.Fill(e.Graphics, ClientRectangle, Theme.S(10), Theme.Card); }
    }

    /// <summary>A row of options with one selected. Arrow keys move the selection.</summary>
    sealed class Segmented : Control
    {
        string[] labels = new string[0];
        int selected = -1, hover = -1;
        public event Action<int> Picked;

        public Segmented(string name, params string[] items)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                | ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
            TabStop = true; labels = items; Cursor = Cursors.Hand;
            AccessibleName = name; AccessibleRole = AccessibleRole.PageTabList;
        }

        public void SetItems(string[] items)
        {
            if (string.Join("|", items) == string.Join("|", labels)) return;
            labels = items; Invalidate();
        }

        public int Selected
        {
            get { return selected; }
            set
            {
                if (selected == value) return;
                selected = value;
                AccessibleDescription = value >= 0 && value < labels.Length ? labels[value] : "";
                Invalidate();
            }
        }

        void Pick(int i)
        {
            if (i < 0 || i >= labels.Length || i == selected) return;
            Selected = i;
            if (Picked != null) Picked(i);
        }

        Rectangle Cell(int i)
        {
            int gap = Theme.S(6), w = Width + gap;
            int x0 = w * i / labels.Length, x1 = w * (i + 1) / labels.Length - gap;
            return new Rectangle(x0, 0, x1 - x0, Height);
        }

        int Hit(int x) { return labels.Length == 0 ? -1 : Math.Max(0, Math.Min(labels.Length - 1, x * labels.Length / Math.Max(1, Width))); }

        protected override void OnMouseDown(MouseEventArgs e) { Focus(); if (e.Button == MouseButtons.Left) Pick(Hit(e.X)); base.OnMouseDown(e); }
        protected override void OnMouseMove(MouseEventArgs e) { int h = Hit(e.X); if (h != hover) { hover = h; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left) Pick(selected - 1);
            else if (e.KeyCode == Keys.Right) Pick(selected + 1);
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.Card);
            for (int i = 0; i < labels.Length; i++)
            {
                var r = Cell(i);
                bool on = i == selected;
                Color fill = on ? (Enabled ? Color.White : Color.FromArgb(120, 120, 120)) : i == hover && Enabled ? Theme.Hover : Theme.Control;
                Theme.Fill(e.Graphics, r, Theme.S(7), fill);
                TextRenderer.DrawText(e.Graphics, labels[i], Font, r, on ? Color.Black : Enabled ? Theme.Text : Theme.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                if (on && Focused && ShowFocusCues)
                {
                    r.Inflate(-Theme.S(3), -Theme.S(3));
                    using (var p = Theme.Round(r, Theme.S(5))) using (var pen = new Pen(Color.Black, Theme.Scale)) e.Graphics.DrawPath(pen, p);
                }
            }
        }
    }

    /// <summary>A CheckBox drawn as a switch, so keyboard and screen reader behaviour come for free.</summary>
    sealed class Toggle : CheckBox
    {
        public Color Surface = Theme.Card;
        public Toggle(string text) { Text = text; AutoSize = false; Cursor = Cursors.Hand; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Surface);
            int w = Theme.S(38), h = Theme.S(20), y = (Height - h) / 2;
            var track = new Rectangle(Width - w - 1, y, w, h);
            Theme.Fill(g, track, h / 2, Checked ? (Enabled ? Color.White : Theme.Muted) : Theme.Hover);
            int k = h - Theme.S(6);
            Theme.Fill(g, new Rectangle(Checked ? track.Right - k - Theme.S(3) : track.X + Theme.S(3), y + Theme.S(3), k, k), k / 2,
                Checked ? Color.Black : Theme.Muted);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width - w - Theme.S(8), Height), Enabled ? Theme.Text : Theme.Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle, Theme.Text, Surface);
        }
    }

    /// <summary>Label without the built-in side padding, so text lines up with the controls below it.</summary>
    sealed class PlainLabel : Label
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            var f = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis
                | (TextAlign == ContentAlignment.MiddleRight ? TextFormatFlags.Right : TextFormatFlags.Left);
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor, f);
        }
    }

    sealed class FlatBtn : Button
    {
        public FlatBtn(string text)
        {
            Text = text; FlatStyle = FlatStyle.Flat; BackColor = Theme.Control; ForeColor = Theme.Text; Cursor = Cursors.Hand;
            FlatAppearance.BorderSize = 0; FlatAppearance.MouseOverBackColor = Theme.Hover;
        }
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            using (var p = Theme.Round(ClientRectangle, Theme.S(7))) Region = new Region(p);
        }
    }

    sealed class BatteryBar : Control
    {
        int level; Color color = Color.White;
        public BatteryBar() { DoubleBuffered = true; AccessibleRole = AccessibleRole.ProgressBar; AccessibleName = "Battery"; }
        public void Set(int v, Color c)
        {
            v = Math.Max(0, Math.Min(100, v));
            if (v == level && c == color) return;
            level = v; color = c; AccessibleDescription = v + "%"; Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.Back);
            Theme.Fill(e.Graphics, ClientRectangle, Height / 2, Theme.Control);
            if (level > 0) Theme.Fill(e.Graphics, new Rectangle(0, 0, Math.Max(Height, Width * level / 100), Height), Height / 2, color);
        }
    }
}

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
        public static readonly Color Text = Color.FromArgb(238, 238, 238), Muted = Color.FromArgb(165, 165, 165), Faint = Color.FromArgb(105, 105, 105);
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

        public static void Focus(Graphics g, Rectangle r)
        {
            r.Inflate(-S(2), -S(2));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Round(r, S(5))) using (var pen = new Pen(Muted, Scale)) g.DrawPath(pen, p);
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

    static class Ui
    {
        public static T Put<T>(Control parent, T c, int x, int y, int w, int h) where T : Control
        {
            c.SetBounds(Theme.S(x), Theme.S(y), Theme.S(w), Theme.S(h));
            parent.Controls.Add(c);
            return c;
        }

        public static Label Lbl(Control parent, string text, Font f, Color c, int x, int y, int w, int h, ContentAlignment a)
        {
            return Put(parent, new PlainLabel { Text = text, Font = f, ForeColor = c, TextAlign = a, BackColor = parent is Form ? Theme.Back : Theme.Card,
                UseMnemonic = false, AutoEllipsis = true }, x, y, w, h);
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
        public bool Tabs { get; set; } // drawn as page tabs on the window background instead of buttons on a card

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
            if (Tabs) // as wide as their text needs, sharing out what is left
            {
                int left = Width, x = 0;
                var wide = new int[labels.Length];
                for (int n = 0; n < wide.Length; n++) left -= wide[n] = TextRenderer.MeasureText(labels[n], Font, Size.Empty, TextFormatFlags.NoPadding).Width;
                for (int n = 0; n < i; n++) x += wide[n] + left / wide.Length;
                return new Rectangle(x, 0, wide[i] + left / wide.Length, Height);
            }
            int gap = Theme.S(6), w = Width + gap;
            int x0 = w * i / labels.Length, x1 = w * (i + 1) / labels.Length - gap;
            return new Rectangle(x0, 0, x1 - x0, Height);
        }

        int Hit(int x)
        {
            if (Tabs) for (int i = 0; i < labels.Length; i++) if (x < Cell(i).Right) return i;
            return labels.Length == 0 ? -1 : Math.Max(0, Math.Min(labels.Length - 1, x * labels.Length / Math.Max(1, Width)));
        }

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
            e.Graphics.Clear(Tabs ? Theme.Back : Theme.Card);
            if (Tabs) Theme.Fill(e.Graphics, new Rectangle(0, Height - 1, Width, 1), 0, Theme.Control);
            for (int i = 0; i < labels.Length; i++)
            {
                var r = Cell(i);
                bool on = i == selected;
                if (Tabs)
                {
                    TextRenderer.DrawText(e.Graphics, labels[i], Font, r, on || i == hover ? Theme.Text : Theme.Muted,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    if (on) Theme.Fill(e.Graphics, new Rectangle(r.X, Height - Theme.S(3), r.Width, Theme.S(3)), Theme.S(1), Color.White);
                    if (on && Focused && ShowFocusCues) Theme.Focus(e.Graphics, new Rectangle(r.X, 0, r.Width, Height - Theme.S(4)));
                    continue;
                }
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
        readonly Font small = Theme.Font(12, false);
        string hint = "";
        public Toggle(string text, string hint) { Text = text; Hint = hint; AutoSize = false; Cursor = Cursors.Hand; }
        public string Hint { get { return hint; } set { if (hint == value) return; hint = value; AccessibleDescription = value; Invalidate(); } }
        protected override void Dispose(bool disposing) { base.Dispose(disposing); if (disposing) small.Dispose(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Card);
            int w = Theme.S(38), h = Theme.S(20), y = (Height - h) / 2;
            var track = new Rectangle(Width - w - 1, y, w, h);
            Theme.Fill(g, track, h / 2, Checked ? (Enabled ? Color.White : Theme.Muted) : Theme.Hover);
            int k = h - Theme.S(6);
            Theme.Fill(g, new Rectangle(Checked ? track.Right - k - Theme.S(3) : track.X + Theme.S(3), y + Theme.S(3), k, k), k / 2,
                Checked ? Color.Black : Theme.Muted);
            int tw = Width - w - Theme.S(12), mid = Height / 2, th = Theme.S(20);
            var f = TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
            TextRenderer.DrawText(g, Text, Font, new Rectangle(0, mid - th, tw, th), Enabled ? Theme.Text : Theme.Muted, f);
            TextRenderer.DrawText(g, hint, small, new Rectangle(0, mid, tw, th), Theme.Muted, f);
            if (Focused && ShowFocusCues) Theme.Focus(g, new Rectangle(track.X - Theme.S(5), y - Theme.S(5), w + Theme.S(6), h + Theme.S(10)));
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
        bool over, down;
        public FlatBtn(string text)
        {
            Text = text; Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }
        protected override void OnMouseEnter(EventArgs e) { over = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { over = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Card);
            Theme.Fill(g, ClientRectangle, Theme.S(7), Enabled && over && !down ? Theme.Hover : Theme.Control);
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, Enabled ? Theme.Text : Theme.Faint,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            if (Focused && ShowFocusCues) Theme.Focus(g, ClientRectangle);
        }
    }

    /// <summary>Battery symbol filled to the current level, with a bolt while charging.</summary>
    sealed class BatteryIcon : Control
    {
        int level = -1; bool charging; Color color = Color.White;
        public BatteryIcon() { DoubleBuffered = true; AccessibleRole = AccessibleRole.Graphic; AccessibleName = "Battery"; }
        public void Set(int percent, bool isCharging, Color c)
        {
            if (percent == level && isCharging == charging && c == color) return;
            level = percent; charging = isCharging; color = c;
            AccessibleDescription = percent < 0 ? "unknown" : percent + "%" + (isCharging ? ", charging" : "");
            Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Back);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int line = Theme.S(2), nub = Theme.S(3), gap = Theme.S(2);
            var body = new Rectangle(line / 2, line / 2, Width - nub - gap - line, Height - line);
            Color edge = level < 0 ? Theme.Faint : color;
            using (var p = Theme.Round(body, Theme.S(5))) using (var pen = new Pen(edge, line)) g.DrawPath(pen, p);
            Theme.Fill(g, new Rectangle(Width - nub, Height / 2 - Theme.S(4), nub, Theme.S(8)), Theme.S(1), edge);
            var inner = Rectangle.Inflate(body, -(line / 2 + gap), -(line / 2 + gap));
            if (level > 0) Theme.Fill(g, new Rectangle(inner.X, inner.Y, Math.Max(Theme.S(3), inner.Width * level / 100), inner.Height), Theme.S(2), color);
            if (!charging) return;
            float x = body.X + body.Width / 2f, y = body.Y + body.Height / 2f, u = Theme.Scale;
            var bolt = new[] { new PointF(x + 2 * u, y - 8 * u), new PointF(x - 5 * u, y + 1.5f * u), new PointF(x - 0.5f * u, y + 1.5f * u),
                new PointF(x - 2 * u, y + 8 * u), new PointF(x + 5 * u, y - 1.5f * u), new PointF(x + 0.5f * u, y - 1.5f * u) };
            using (var pen = new Pen(Theme.Back, 3 * u) { LineJoin = LineJoin.Round }) g.DrawPolygon(pen, bolt);
            using (var b = new SolidBrush(Color.White)) g.FillPolygon(b, bolt);
        }
    }

    /// <summary>DPI slider. Each step to the right multiplies the DPI, so everyday values get most of the track.</summary>
    sealed class DpiSlider : Control
    {
        const int Min = 50, Max = 50000;
        int value = Min; bool over;
        public bool Dragging { get; private set; }
        public event Action<int> Moved;
        public event Action Released;

        public DpiSlider()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                | ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
            TabStop = true; Cursor = Cursors.Hand; AccessibleRole = AccessibleRole.Slider; AccessibleName = "DPI slider";
        }

        public int Value { get { return value; } set { this.value = value; AccessibleDescription = value.ToString(); Invalidate(); } }

        int Knob { get { return Theme.S(18); } }
        int ToX(int v) { return Knob / 2 + (int)((Width - Knob) * Math.Log((double)v / Min) / Math.Log((double)Max / Min)); }
        public static int Snap(double v)
        {
            int step = v < 2000 ? 50 : v < 10000 ? 100 : 500;
            return Math.Max(Min, Math.Min(Max, (int)Math.Round(v / step) * step));
        }

        void MoveTo(int x)
        {
            double t = Math.Max(0, Math.Min(1, (x - Knob / 2) / (double)(Width - Knob)));
            int v = Snap(Min * Math.Pow((double)Max / Min, t));
            if (v == value) return;
            Value = v;
            if (Moved != null) Moved(v);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            if (e.Button == MouseButtons.Left) { Dragging = true; MoveTo(e.X); }
            base.OnMouseDown(e);
        }
        protected override void OnMouseMove(MouseEventArgs e) { if (Dragging) MoveTo(e.X); base.OnMouseMove(e); }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            // Fires on release and also if Windows takes the drag away.
            if (Dragging && !Capture) { Dragging = false; Invalidate(); if (Released != null) Released(); }
            base.OnMouseCaptureChanged(e);
        }
        protected override void OnMouseEnter(EventArgs e) { over = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { over = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Card);
            int h = Theme.S(6), y = (Height - h) / 2, x = ToX(value), k = Knob;
            Color on = Enabled ? Color.White : Theme.Faint;
            Theme.Fill(g, new Rectangle(0, y, Width, h), h / 2, Theme.Control);
            Theme.Fill(g, new Rectangle(0, y, x, h), h / 2, on);
            if (Enabled && (over || Dragging || Focused && ShowFocusCues))
                Theme.Fill(g, new Rectangle(x - k / 2, (Height - k) / 2, k, k), k / 2, Theme.Muted);
            int d = k - Theme.S(4);
            Theme.Fill(g, new Rectangle(x - d / 2, (Height - d) / 2, d, d), d / 2, on);
        }
    }

    /// <summary>Edits one DPI value: type it, step it, or drag it. Reports the value once the user has settled on it.</summary>
    sealed class DpiEditor : Panel
    {
        readonly FlatBtn less = new FlatBtn("−") { AccessibleName = "Lower DPI" }, more = new FlatBtn("+") { AccessibleName = "Raise DPI" };
        readonly TextBox box = new TextBox { BorderStyle = BorderStyle.None, BackColor = Theme.Control, ForeColor = Theme.Text,
            TextAlign = HorizontalAlignment.Center, MaxLength = 5, AccessibleName = "DPI of the active stage" };
        readonly DpiSlider slider = new DpiSlider();
        readonly Timer settle = new Timer { Interval = 500 };
        readonly Font number = Theme.Font(28, true), sign = Theme.Font(20, false), small = Theme.Font(12, false);
        int value = 50, saved = 50;
        public event Action<int> Committed;

        public DpiEditor()
        {
            DoubleBuffered = true; BackColor = Theme.Card;
            box.Font = number; less.Font = more.Font = sign;
            Controls.AddRange(new Control[] { less, box, more, slider });
            less.Click += delegate { Step(-1); };
            more.Click += delegate { Step(1); };
            slider.Moved += delegate(int v) { Display(v); };
            slider.Released += Flush;
            settle.Tick += delegate { Flush(); };
            box.Leave += delegate { Flush(); };
            box.MouseWheel += delegate(object s, MouseEventArgs e) { Step(Math.Sign(e.Delta)); };
            box.KeyPress += delegate(object s, KeyPressEventArgs e) { if (!char.IsControl(e.KeyChar) && (e.KeyChar < '0' || e.KeyChar > '9')) e.Handled = true; };
            box.KeyDown += delegate(object s, KeyEventArgs e) { Keyed(e); if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Flush(); box.SelectAll(); } };
            slider.PreviewKeyDown += delegate(object s, PreviewKeyDownEventArgs e)
            {
                if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right || e.KeyCode == Keys.Up || e.KeyCode == Keys.Down) e.IsInputKey = true;
            };
            slider.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Left) Step(-1); else if (e.KeyCode == Keys.Right) Step(1); else Keyed(e);
            };
        }

        void Keyed(KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Up && e.KeyCode != Keys.Down) return;
            Step(e.KeyCode == Keys.Up ? 1 : -1);
            e.Handled = true;
        }

        bool Typed { get { return box.Modified; } }
        bool Editing { get { return settle.Enabled || slider.Dragging || Typed; } }

        /// <summary>Shows what the mouse reports, unless the user is halfway through a change.</summary>
        public void ShowSaved(int v) { if (!Editing) { saved = Protocol.ClampDpi(v); Display(saved); } }

        /// <summary>Switches to another stage's value. Finish the current edit with Flush first.</summary>
        public void Load(int v) { settle.Stop(); saved = Protocol.ClampDpi(v); Display(saved); }

        void Display(int v)
        {
            value = v;
            string t = v.ToString();
            if (box.Text != t) box.Text = t;
            box.Modified = false;
            slider.Value = v;
        }

        void TakeTyped()
        {
            int v;
            if (Typed) Display(int.TryParse(box.Text, out v) ? Protocol.ClampDpi(v) : saved);
        }

        void Step(int by)
        {
            if (by == 0) return;
            TakeTyped();
            Display(Protocol.ClampDpi(by > 0 ? (value / 50 + 1) * 50 : (value - 1) / 50 * 50));
            settle.Stop(); settle.Start();
        }

        public void Flush()
        {
            settle.Stop();
            TakeTyped();
            if (value == saved) return;
            value = Protocol.ClampDpi(value);
            saved = value;
            if (Committed != null) Committed(value);
        }

        Rectangle Field { get { int w = Theme.S(150); return new Rectangle((Width - w) / 2, 0, w, Theme.S(52)); } }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            var f = Field;
            int b = Theme.S(44), y = (f.Height - b) / 2;
            less.SetBounds(f.X - b - Theme.S(10), y, b, b);
            more.SetBounds(f.Right + Theme.S(10), y, b, b);
            box.SetBounds(f.X + Theme.S(8), f.Y + (f.Height - box.PreferredHeight) / 2, f.Width - Theme.S(16), box.PreferredHeight);
            slider.SetBounds(0, Theme.S(70), Width, Theme.S(24));
        }

        protected override void OnMouseDown(MouseEventArgs e) { if (Field.Contains(e.Location)) box.Focus(); base.OnMouseDown(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme.Fill(e.Graphics, Field, Theme.S(9), Theme.Control);
            var r = new Rectangle(0, Theme.S(96), Width, Theme.S(18));
            var f = TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter;
            TextRenderer.DrawText(e.Graphics, "50", small, r, Theme.Muted, f | TextFormatFlags.Left);
            TextRenderer.DrawText(e.Graphics, "1600", small, r, Theme.Muted, f | TextFormatFlags.HorizontalCenter); // the middle of the scale
            TextRenderer.DrawText(e.Graphics, "50000", small, r, Theme.Muted, f | TextFormatFlags.Right);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) { settle.Dispose(); number.Dispose(); sign.Dispose(); small.Dispose(); }
        }
    }

    /// <summary>List with roomy dark rows.</summary>
    sealed class DarkList : ListBox
    {
        public Func<object, string> Title = delegate(object o) { return o.ToString(); };
        public Func<object, string> Detail { get; set; } // shown on the right
        public DarkList()
        {
            DrawMode = DrawMode.OwnerDrawFixed; ItemHeight = Theme.S(36); BorderStyle = BorderStyle.None; IntegralHeight = false;
            BackColor = Theme.Card; ForeColor = Theme.Text;
        }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.SetWindowTheme(Handle, "DarkMode_Explorer", null); // dark scroll bar
        }
        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            using (var b = new SolidBrush(Theme.Card)) e.Graphics.FillRectangle(b, e.Bounds);
            if (e.Index < 0 || e.Index >= Items.Count) return;
            var r = new Rectangle(e.Bounds.X, e.Bounds.Y + Theme.S(2), e.Bounds.Width, e.Bounds.Height - Theme.S(4));
            if ((e.State & DrawItemState.Selected) != 0) Theme.Fill(e.Graphics, r, Theme.S(7), Theme.Hover);
            r.Inflate(-Theme.S(10), 0);
            var f = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
            if (Detail != null)
            {
                string d = Detail(Items[e.Index]);
                TextRenderer.DrawText(e.Graphics, d, Font, r, Theme.Muted, f | TextFormatFlags.Right);
                r.Width -= TextRenderer.MeasureText(e.Graphics, d, Font, Size.Empty, f).Width + Theme.S(12);
            }
            TextRenderer.DrawText(e.Graphics, Title(Items[e.Index]), Font, r, Theme.Text, f);
        }
    }

    /// <summary>Dark colours for right-click and drop-down menus.</summary>
    sealed class DarkMenu : ToolStripProfessionalRenderer
    {
        sealed class Colors : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return Theme.Card; } }
            public override Color ImageMarginGradientBegin { get { return Theme.Card; } }
            public override Color ImageMarginGradientMiddle { get { return Theme.Card; } }
            public override Color ImageMarginGradientEnd { get { return Theme.Card; } }
            public override Color MenuBorder { get { return Theme.Hover; } }
            public override Color MenuItemBorder { get { return Theme.Hover; } }
            public override Color MenuItemSelected { get { return Theme.Hover; } }
            public override Color SeparatorDark { get { return Theme.Hover; } }
            public override Color SeparatorLight { get { return Theme.Card; } }
        }
        DarkMenu() : base(new Colors()) { }
        public static ContextMenuStrip Create() { return new ContextMenuStrip { Renderer = new DarkMenu(), ForeColor = Theme.Text }; }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            TextRenderer.DrawText(e.Graphics, "✓", e.Item.Font, e.ImageRectangle, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }
}

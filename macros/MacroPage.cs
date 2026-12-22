using System;
using System.Drawing;
using System.Windows.Forms;

namespace A9Tray
{
    /// <summary>Text box in a rounded field.</summary>
    sealed class TextField : Panel
    {
        public readonly TextBox Box = new TextBox { BorderStyle = BorderStyle.None, BackColor = Theme.Control, ForeColor = Theme.Text, MaxLength = 40 };
        public TextField(string name) { DoubleBuffered = true; BackColor = Theme.Card; Box.AccessibleName = name; Controls.Add(Box); }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            Box.SetBounds(Theme.S(10), (Height - Box.PreferredHeight) / 2, Width - Theme.S(20), Box.PreferredHeight);
        }
        protected override void OnMouseDown(MouseEventArgs e) { Box.Focus(); base.OnMouseDown(e); }
        protected override void OnPaint(PaintEventArgs e) { Theme.Fill(e.Graphics, ClientRectangle, Theme.S(7), Theme.Control); }
    }

    /// <summary>Click it, then press the shortcut.</summary>
    sealed class HotkeyBox : Control
    {
        Keys keys;
        public event Action<Keys> Picked;
        public HotkeyBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable, true);
            TabStop = true; Cursor = Cursors.Hand; AccessibleName = "Macro shortcut"; AccessibleRole = AccessibleRole.HotkeyField;
        }
        public Keys Value { get { return keys; } set { keys = value; AccessibleDescription = value == Keys.None ? "None" : Macro.HotkeyText(value); Invalidate(); } }
        protected override void OnMouseDown(MouseEventArgs e) { Focus(); base.OnMouseDown(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            if (k == Keys.Tab || k == (Keys.Shift | Keys.Tab)) return base.ProcessCmdKey(ref msg, k);
            if (k == Keys.Back || k == Keys.Delete) k = Keys.None;
            else if (!Macro.HotkeyAllowed(k)) return true;
            if (k != keys) { Value = k; if (Picked != null) Picked(k); }
            return true;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.Card);
            Theme.Fill(e.Graphics, ClientRectangle, Theme.S(7), Focused ? Theme.Hover : Theme.Control);
            string t = keys != Keys.None ? Macro.HotkeyText(keys) : Focused ? "Press keys…" : "None";
            TextRenderer.DrawText(e.Graphics, t, Font, ClientRectangle, Enabled && (keys != Keys.None || Focused) ? Theme.Text : Theme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }
    }

    sealed class MacroPage : Panel
    {
        static readonly int[] Repeats = { 1, 5, 20, 0 };
        static bool moves = true;
        readonly MacroHost host;
        readonly Font strong = Theme.Font(14, true), small = Theme.Font(12, false);
        readonly Label status, empty;
        readonly FlatBtn record, play, delete;
        readonly DarkList list;
        readonly Card details;
        readonly TextField name;
        readonly HotkeyBox hotkey;
        readonly Segmented repeat;
        bool loading;

        public MacroPage(MacroHost host)
        {
            this.host = host;
            BackColor = Theme.Back; ForeColor = Theme.Text; Size = new Size(Theme.S(520), Theme.S(386));
            const ContentAlignment L = ContentAlignment.MiddleLeft;

            var c = Ui.Put(this, new Card(), 20, 0, 480, 212);
            Ui.Lbl(c, "Your macros", strong, Theme.Text, 16, 14, 96, 28, L);
            status = Ui.Lbl(c, "", small, Theme.Muted, 118, 15, 214, 28, L);
            record = Ui.Put(c, new FlatBtn("Record"), 344, 14, 120, 30);
            var move = Ui.Put(c, new Toggle("Record mouse movement", "Off: clicks happen wherever the pointer is."), 16, 50, 448, 46);
            move.Checked = moves;
            move.CheckedChanged += delegate { moves = move.Checked; };
            empty = Ui.Lbl(c, "No macros yet. Choose Record to make one.", small, Theme.Muted, 16, 102, 448, 24, L);
            list = Ui.Put(c, new DarkList { AccessibleName = "Your macros", Detail = delegate(object o) { return ((Macro)o).Summary(); }, Title = delegate(object o) { return ((Macro)o).Name; } }, 16, 98, 448, 108);

            details = Ui.Put(this, new Card(), 20, 222, 480, 164);
            name = Ui.Put(details, new TextField("Macro name"), 16, 14, 262, 30);
            play = Ui.Put(details, new FlatBtn("Play"), 288, 14, 84, 30);
            delete = Ui.Put(details, new FlatBtn("Delete"), 380, 14, 84, 30);
            Ui.Lbl(details, "Shortcut", small, Theme.Muted, 16, 60, 60, 30, L);
            hotkey = Ui.Put(details, new HotkeyBox(), 78, 60, 150, 30);
            Ui.Lbl(details, "Starts and stops it. Backspace clears.", small, Theme.Muted, 240, 60, 224, 30, L);
            Ui.Lbl(details, "Repeat", small, Theme.Muted, 16, 96, 100, 18, L);
            repeat = Ui.Put(details, new Segmented("Repeat", "Once", "5 times", "20 times", "Until stopped"), 16, 117, 448, 32);

            record.Click += delegate { if (host.Recording) host.StopRecording(); else host.StartRecording(moves); };
            list.SelectedIndexChanged += delegate { if (!loading) ShowSelected(); };
            play.Click += delegate { if (host.Current != null) host.StopPlaying(); else if (Selected != null) host.Toggle(Selected, 2000); };
            delete.Click += delegate
            {
                var m = Selected;
                if (m == null || MessageBox.Show(FindForm(), "Delete \"" + m.Name + "\"? This cannot be undone.", "Claude-A9", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
                host.Delete(m);
                Fill(null);
            };
            name.Box.Leave += delegate { Rename(); };
            name.Box.KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Rename(); } };
            hotkey.GotFocus += delegate { host.PauseHotkeys(true); };
            hotkey.LostFocus += delegate { host.PauseHotkeys(false); };
            hotkey.Picked += PickHotkey;
            repeat.Picked += delegate(int i) { if (Selected != null) { Selected.Repeat = Repeats[i]; host.Save(); } };

            host.Changed += ShowStatus;
            host.Recorded += Fill;
            Fill(null);
            ShowStatus();
        }

        Macro Selected { get { return list.SelectedItem as Macro; } }

        void Fill(Macro select)
        {
            loading = true;
            list.Items.Clear();
            foreach (var m in host.Macros) list.Items.Add(m);
            list.Visible = list.Items.Count > 0;
            empty.Visible = !list.Visible;
            if (list.Visible) list.SelectedItem = select ?? host.Macros[0];
            loading = false;
            ShowSelected();
        }

        void ShowSelected()
        {
            var m = Selected;
            name.Box.Text = m == null ? "" : m.Name;
            name.Box.Modified = false;
            hotkey.Value = m == null ? Keys.None : m.Hotkey;
            repeat.Selected = m == null ? -1 : Array.IndexOf(Repeats, m.Repeat);
            ShowStatus();
        }

        void ShowStatus()
        {
            status.Text = host.Status != "" ? host.Status : "Never record a password.";
            record.Text = host.Recording ? "Stop (F10)" : "Record";
            play.Text = host.Current != null ? "Stop" : "Play";
            record.Enabled = host.Current == null;
            list.Enabled = !host.Recording && host.Current == null;
            details.Enabled = Selected != null && !host.Recording;
            name.Enabled = delete.Enabled = hotkey.Enabled = repeat.Enabled = host.Current == null;
        }

        void Rename()
        {
            if (Selected == null || !name.Box.Modified) return;
            string n = name.Box.Text.Trim();
            name.Box.Modified = false;
            if (n.Length == 0) { name.Box.Text = Selected.Name; return; }
            Selected.Name = n;
            host.Save();
            list.Invalidate();
        }

        void PickHotkey(Keys k)
        {
            var m = Selected;
            if (m == null) return;
            var old = m.Hotkey;
            m.Hotkey = k;
            // Try it for real, then pause again while the box still has the focus.
            host.PauseHotkeys(false);
            bool refused = host.Register().Contains(m);
            if (refused) { m.Hotkey = old; hotkey.Value = old; }
            host.PauseHotkeys(hotkey.Focused);
            host.Status = refused ? Macro.HotkeyText(k) + " is already in use." : "";
            ShowStatus();
            if (!refused) host.Save();
            list.Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                host.Changed -= ShowStatus; host.Recorded -= Fill;
                Rename();
                host.StopRecording(); // closing the window ends and keeps a recording
                host.PauseHotkeys(false);
            }
            base.Dispose(disposing);
            if (disposing) { strong.Dispose(); small.Dispose(); }
        }
    }
}

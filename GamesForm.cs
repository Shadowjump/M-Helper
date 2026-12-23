using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using MHelper.Hardware;

namespace MHelper
{
    /// <summary>
    /// Small list of detected games: tick = use game mode, untick = never. Per program "as soon as it starts" (GitHub #25),
    /// and a switch for detecting other fullscreen programs. Saves on every change.
    /// </summary>
    internal sealed class GamesForm : Form
    {
        private static readonly Color BgWindow = Color.FromArgb(24, 26, 31);
        private static readonly Color BgCard = Color.FromArgb(34, 38, 46);
        private static readonly Color BgButton = Color.FromArgb(46, 51, 62);
        private static readonly Color BgButtonHover = Color.FromArgb(58, 64, 78);
        private static readonly Color BorderSubtle = Color.FromArgb(56, 62, 74);
        private static readonly Color TextPrimary = Color.FromArgb(242, 244, 248);
        private static readonly Color TextMuted = Color.FromArgb(156, 163, 175);

        private readonly AppSettings _settings;
        private readonly float _dpi;
        private readonly GameList _list;
        private readonly CheckBox _chkLaunch, _chkFullscreen;
        private readonly ToolTip _tips = new ToolTip();
        private bool _loading;
        private readonly HashSet<string> _fromAlways = new HashSet<string>();   // entries that were in the Always list this session

        /// <summary>A list row: the program and whether it counts as soon as it starts.</summary>
        private sealed class Entry
        {
            public string Exe;
            public bool Launch;
            public override string ToString() { return Launch ? Exe + "  ·  " + L.T("as soon as it starts") : Exe; }
        }

        /// <summary>A click on the box ticks, a click on the name only selects (to set its option or forget it).</summary>
        private sealed class GameList : CheckedListBox
        {
            public bool NameClicked;   // the click being handled is on a name

            protected override void WndProc(ref Message m)
            {
                const int WM_KEYDOWN = 0x0100, WM_LBUTTONDOWN = 0x0201, WM_LBUTTONDBLCLK = 0x0203;
                if (m.Msg == WM_LBUTTONDOWN || m.Msg == WM_LBUTTONDBLCLK) NameClicked = (short)(m.LParam.ToInt64() & 0xFFFF) > ItemHeight;
                else if (m.Msg == WM_KEYDOWN) NameClicked = false;
                base.WndProc(ref m);
            }
        }

        private int S(int px) { return (int)Math.Round(px * _dpi); }

        public GamesForm(AppSettings settings)
        {
            UiFit.Hook(this);
            _settings = settings;
            AutoScaleMode = AutoScaleMode.None;
            _dpi = UiDpi.GetScale(this);
            Text = L.T("M-Helper — Games");
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            TopMost = true;
            BackColor = BgWindow;
            ForeColor = TextPrimary;
            Font = UiFonts.DialogBody;
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
            ClientSize = new Size(S(360), S(388));
            Disposed += delegate { _tips.Dispose(); };

            int pad = S(14), w = ClientSize.Width - pad * 2;
            var title = new Label { Text = L.T("Games"), Font = UiFonts.CardHeader, ForeColor = TextMuted, Location = new Point(pad, S(12)), AutoSize = true, UseMnemonic = false };
            title.MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            var hint = new Label
            {
                Text = L.T("Ticked = game mode turns on for it. Untick a program that isn't a game."),
                ForeColor = TextMuted, Font = UiFonts.Regular80,
                Location = new Point(pad, S(34)), Size = new Size(w, S(32)), UseMnemonic = false
            };
            _list = new GameList
            {
                Location = new Point(pad, S(70)), Size = new Size(w, S(204)),
                BackColor = BgCard, ForeColor = TextPrimary, BorderStyle = BorderStyle.FixedSingle,
                CheckOnClick = true, IntegralHeight = false
            };
            _list.ItemCheck += OnItemCheck;
            _list.SelectedIndexChanged += delegate { ShowSelected(); };

            _chkLaunch = MakeCheck(L.T("Selected program: turn on as soon as it starts"), pad, S(280), w);
            _chkLaunch.CheckedChanged += delegate { SetLaunch(); };
            _tips.SetToolTip(_chkLaunch, L.T("No game or fullscreen window needed, e.g. for Steam. Game mode stays on until the program closes."));
            _chkFullscreen = MakeCheck(L.T("Also detect fullscreen programs that are not on this list"), pad, S(306), w);
            _chkFullscreen.Checked = _settings.GetExtraBool(GameWatcher.KeyAutoFullscreen, true);
            _chkFullscreen.CheckedChanged += delegate { _settings.SetExtra(GameWatcher.KeyAutoFullscreen, _chkFullscreen.Checked); Save(); };
            _tips.SetToolTip(_chkFullscreen, L.T("Off: only games from the Steam, Epic, GOG… folders and the programs ticked here."));

            int by = ClientSize.Height - S(44);
            var btnAdd = MakeButton(L.T("Add a game…"), pad, by, S(110));
            btnAdd.Click += delegate { AddGame(); };
            var btnRemove = MakeButton(L.T("Forget"), btnAdd.Right + S(6), by, S(76));
            btnRemove.Click += delegate { RemoveSelected(); };
            var btnClose = MakeButton(L.T("Close"), ClientSize.Width - pad - S(76), by, S(76));
            btnClose.Click += delegate { Close(); };

            Controls.AddRange(new Control[] { title, hint, _list, _chkLaunch, _chkFullscreen, btnAdd, btnRemove, btnClose });
            LoadList(null);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            UiChrome.ApplyRoundedDarkBorder(Handle, BorderSubtle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var pen = new Pen(BorderSubtle, 1)) e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }

        private Button MakeButton(string text, int x, int y, int w)
        {
            var b = new DarkButton
            {
                Text = text, Location = new Point(x, y), Size = new Size(w, S(30)),
                FlatStyle = FlatStyle.Flat, BackColor = BgButton, ForeColor = TextPrimary,
                Font = UiFonts.Semibold84, Cursor = Cursors.Hand, TabStop = false, UseMnemonic = false
            };
            b.FlatAppearance.BorderColor = BorderSubtle;
            b.FlatAppearance.MouseOverBackColor = BgButtonHover;
            return b;
        }

        private CheckBox MakeCheck(string text, int x, int y, int w)
        {
            return new DarkCheckBox
            {
                Text = text, Location = new Point(x, y), Size = new Size(w, S(22)), AutoEllipsis = true,
                ForeColor = TextPrimary, Font = UiFonts.Regular83, Cursor = Cursors.Hand, TabStop = false, UseMnemonic = false
            };
        }

        private Entry Selected { get { return _list.Enabled && _list.SelectedIndex >= 0 ? _list.Items[_list.SelectedIndex] as Entry : null; } }

        /// <summary>Shows the selected program's option; only a ticked one can use it.</summary>
        private void ShowSelected()
        {
            Entry e = Selected;
            bool was = _loading;
            _loading = true;
            _chkLaunch.Enabled = e != null && _list.GetItemChecked(_list.SelectedIndex);
            _chkLaunch.Checked = e != null && e.Launch;
            _loading = was;
        }

        private void SetLaunch()
        {
            Entry e = Selected;
            if (_loading || e == null) return;
            List<string> launch = GameWatcher.GetList(_settings, GameWatcher.KeyLaunch);
            launch.Remove(e.Exe);
            if (_chkLaunch.Checked) launch.Add(e.Exe);
            GameWatcher.SetList(_settings, GameWatcher.KeyLaunch, launch);
            Save();
            LoadList(e.Exe);
        }

        private void LoadList(string select)
        {
            _loading = true;
            int top = _list.TopIndex;
            _list.Items.Clear();
            List<string> launch = GameWatcher.GetList(_settings, GameWatcher.KeyLaunch);
            List<string> never = GameWatcher.GetList(_settings, GameWatcher.KeyNever);
            var all = new List<string>(GameWatcher.GetList(_settings, GameWatcher.KeyAlways));
            foreach (string x in all) _fromAlways.Add(x);
            foreach (string x in GameWatcher.GetList(_settings, GameWatcher.KeySeen)) if (!all.Contains(x)) all.Add(x);
            foreach (string x in launch) if (!all.Contains(x)) all.Add(x);
            foreach (string x in never) if (!all.Contains(x)) all.Add(x);
            foreach (string x in all) _list.Items.Add(new Entry { Exe = x, Launch = launch.Contains(x) }, !never.Contains(x));
            if (all.Count == 0) _list.Items.Add(L.T("(no games seen yet)"), false);
            _list.Enabled = all.Count > 0;
            int at = select == null ? -1 : all.IndexOf(select);
            if (at >= 0) { _list.TopIndex = top; _list.SelectedIndex = at; }
            _loading = false;
            ShowSelected();
        }

        private void OnItemCheck(object sender, ItemCheckEventArgs e)
        {
            if (_loading || e.Index < 0) return;
            if (_list.NameClicked) { e.NewValue = e.CurrentValue; return; }
            string exe = ((Entry)_list.Items[e.Index]).Exe;
            List<string> never = GameWatcher.GetList(_settings, GameWatcher.KeyNever);
            List<string> always = GameWatcher.GetList(_settings, GameWatcher.KeyAlways);
            if (e.NewValue == CheckState.Checked)
            {
                never.Remove(exe);
                if (_fromAlways.Contains(exe) && !always.Contains(exe)) always.Add(exe);   // a manually added game un-ticked and re-ticked
            }
            else { if (!never.Contains(exe)) never.Add(exe); always.Remove(exe); }
            GameWatcher.SetList(_settings, GameWatcher.KeyNever, never);
            GameWatcher.SetList(_settings, GameWatcher.KeyAlways, always);
            Save();
            _chkLaunch.Enabled = e.NewValue == CheckState.Checked && e.Index == _list.SelectedIndex;   // GetItemChecked still has the old value here
        }

        private void AddGame()
        {
            using (var dlg = new OpenFileDialog { Filter = L.T("Programs (*.exe)") + "|*.exe", Title = L.T("Pick the game's .exe") })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                string exe = GameWatcher.ExeId(dlg.FileName);
                if (exe.Length == 0) return;
                List<string> always = GameWatcher.GetList(_settings, GameWatcher.KeyAlways);
                List<string> never = GameWatcher.GetList(_settings, GameWatcher.KeyNever);
                if (!always.Contains(exe)) always.Insert(0, exe);
                never.Remove(exe);
                GameWatcher.SetList(_settings, GameWatcher.KeyAlways, always);
                GameWatcher.SetList(_settings, GameWatcher.KeyNever, never);
                Save();
                LoadList(exe);
            }
        }

        private void RemoveSelected()
        {
            Entry sel = Selected;
            if (sel == null) return;
            string exe = sel.Exe;
            foreach (string key in new[] { GameWatcher.KeyAlways, GameWatcher.KeyNever, GameWatcher.KeySeen, GameWatcher.KeyLaunch })
            {
                List<string> l = GameWatcher.GetList(_settings, key);
                if (l.Remove(exe)) GameWatcher.SetList(_settings, key, l);
            }
            Save();
            LoadList(null);
        }

        private void Save() { string err; _settings.Save(out err); }
    }
}

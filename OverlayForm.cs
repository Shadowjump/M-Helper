using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using MHelper.Hardware;

namespace MHelper
{
    // Settings window for the in-game stats overlay. Every change is saved and applied to the running overlay at once.
    public sealed class OverlayForm : Form
    {
        private static readonly Color BgWindow = Color.FromArgb(24, 26, 31);
        private static readonly Color BgCard = Color.FromArgb(34, 38, 46);
        private static readonly Color BgButton = Color.FromArgb(46, 51, 62);
        private static readonly Color BgButtonHover = Color.FromArgb(58, 64, 78);
        private static readonly Color BorderSubtle = Color.FromArgb(56, 62, 74);
        private static readonly Color TextPrimary = Color.FromArgb(242, 244, 248);
        private static readonly Color TextMuted = Color.FromArgb(156, 163, 175);
        private static readonly Color AccentBlue = Color.FromArgb(59, 130, 246);
        private static readonly Color AccentGreen = Color.FromArgb(16, 185, 129);
        private static readonly Color AccentAmber = Color.FromArgb(245, 158, 11);

        private readonly AppSettings _settings;
        private readonly Action _onChanged;
        private readonly OverlayService _service;
        private readonly float _dpi;
        private bool _loading;
        private bool _recording;
        private Button _btnHotkey;
        private bool _dirty;

        private CheckBox _chkEnabled, _chkHotkey, _chkPerItem, _chkApi;
        private CheckBox[] _chkItem = new CheckBox[OvlConfig.ItemCount];
        private Button[] _swItem = new Button[OvlConfig.ItemCount];
        private Button[] _swRow = new Button[3];
        private Button _btnLeft, _btnRight, _btnHalf, _btnOne;
        private ModernSlider _sliderFont, _sliderOpacity;
        private readonly Button[] _btnFont = new Button[3];
        private PictureBox _preview;
        private OvlPainter _prevPainter;
        private Label _lblFont, _lblOpacity, _lblStatus;

        private int S(int px) { return (int)Math.Round(px * _dpi); }

        /// <summary>onChanged runs after every change (MainForm calls OverlayService.ApplySettings there).</summary>
        public OverlayForm(AppSettings settings, Action onChanged) : this(settings, onChanged, null) { }

        /// <summary>Same, but applies the changes to the service directly and can show its status (FPS/hotkey problems).</summary>
        internal OverlayForm(AppSettings settings, OverlayService service) : this(settings, null, service) { }

        private OverlayForm(AppSettings settings, Action onChanged, OverlayService service)
        {
            UiFit.Hook(this);
            _settings = settings;
            _onChanged = onChanged;
            _service = service;

            AutoScaleMode = AutoScaleMode.None;
            _dpi = UiDpi.GetScale(this);

            Text = L.T("M-Helper — Overlay");
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            BackColor = BgWindow;
            ForeColor = TextPrimary;
            Font = UiFonts.DialogBody;
            DoubleBuffered = true;
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape && !_recording) Close(); };
            ClientSize = new Size(S(480), S(400));

            BuildUi();
            Shown += delegate { ShowStatus("", false); };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            UiChrome.ApplyRoundedDarkBorder(Handle, BorderSubtle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var pen = new Pen(BorderSubtle, 1))
                e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_recording) { _recording = false; if (_service != null) _service.ApplySettings(); }
            if (_dirty) { string err; _settings.Save(out err); _dirty = false; }
            if (_prevPainter != null) _prevPainter.Dispose();
            base.OnFormClosed(e);
        }

        private void BuildUi()
        {
            OvlConfig cfg = OvlConfig.Read(_settings);
            int pad = S(14);
            int cpad = S(12);
            int w = ClientSize.Width - pad * 2;
            int inner = w - cpad * 2;
            _loading = true;

            var hdr = new Panel { Location = new Point(1, 1), Size = new Size(ClientSize.Width - 2, S(40)), BackColor = BgWindow };
            var lblHdr = new Label
            {
                Text = L.T("In-game overlay"),
                Font = UiFonts.SubWindowTitle,
                ForeColor = TextPrimary,
                Location = new Point(pad - 1, S(10)),
                AutoSize = true,
                UseMnemonic = false
            };
            var btnClose = new Button
            {
                Text = "✕",
                FlatStyle = FlatStyle.Flat,
                ForeColor = TextMuted,
                BackColor = BgWindow,
                Size = new Size(S(28), S(26)),
                Location = new Point(hdr.Width - pad - S(26), S(7)),
                Cursor = Cursors.Hand,
                TabStop = false,
                UseMnemonic = false
            };
            btnClose.FlatAppearance.BorderSize = 0;
            btnClose.FlatAppearance.MouseOverBackColor = BgCard;
            btnClose.Click += delegate { Close(); };
            hdr.MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            lblHdr.MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            hdr.Controls.AddRange(new Control[] { lblHdr, btnClose });
            Controls.Add(hdr);

            int y = hdr.Bottom + S(4);

            // --- CARD 1: ON / POSITION ---
            var c1 = CreateCard(pad, y, w, S(160), L.T("OVERLAY"));
            _chkEnabled = CreateCheck(L.T("Show the stats overlay"), cpad, S(30));
            _chkEnabled.Checked = cfg.Enabled;
            _chkEnabled.CheckedChanged += delegate { if (!_loading) Change("Ovl.Enabled", _chkEnabled.Checked, _chkEnabled.Checked ? L.T("Overlay on.") : L.T("Overlay off.")); };
            _chkHotkey = CreateCheck(L.T("Show / hide with a hotkey"), cpad, S(56));
            _chkHotkey.Checked = cfg.Hotkey;
            _chkHotkey.CheckedChanged += delegate { if (!_loading) Change("Ovl.Hotkey", _chkHotkey.Checked, _chkHotkey.Checked ? L.T("Hotkey on.") : L.T("Hotkey off.")); };
            _btnHotkey = CreateButton(OvlConfig.HotkeyText(cfg.HotkeyMods, cfg.HotkeyVk), S(250), S(52), inner - S(250) + cpad, S(28));
            _btnHotkey.Click += delegate { StartRecording(); };
            c1.Controls.AddRange(new Control[] { _chkEnabled, _chkHotkey, _btnHotkey });

            c1.Controls.Add(MutedLabel(L.T("Position"), cpad, S(92)));
            _btnLeft = CreateButton(L.T("Top left"), S(110), S(86), S(100), S(28));
            _btnRight = CreateButton(L.T("Top right"), S(216), S(86), S(100), S(28));
            _btnLeft.Click += delegate { SetPosition(false); };
            _btnRight.Click += delegate { SetPosition(true); };
            c1.Controls.Add(MutedLabel(L.T("Update every"), cpad, S(126)));
            _btnHalf = CreateButton("0.5 s", S(110), S(120), S(100), S(28));
            _btnOne = CreateButton("1 s", S(216), S(120), S(100), S(28));
            _btnHalf.Click += delegate { SetInterval(500); };
            _btnOne.Click += delegate { SetInterval(1000); };
            c1.Controls.AddRange(new Control[] { _btnLeft, _btnRight, _btnHalf, _btnOne });
            Controls.Add(c1);
            y += c1.Height + S(10);

            // --- CARD 2: LOOK ---
            var c2 = CreateCard(pad, y, w, S(236), L.T("LOOK"));
            c2.Controls.Add(MutedLabel(L.T("Font"), cpad, S(38)));
            for (int i = 0; i < _btnFont.Length; i++)
            {
                int fi = i;
                _btnFont[i] = CreateButton(OvlFonts.Titles[i], S(110) + i * S(106), S(32), S(100), S(28));
                _btnFont[i].Click += delegate { SetFont(OvlFonts.Keys[fi]); };
                c2.Controls.Add(_btnFont[i]);
            }
            c2.Controls.Add(MutedLabel(L.T("Text size"), cpad, S(72)));
            _sliderFont = new ModernSlider(9, 24, cfg.FontPt, 1, AccentBlue) { Location = new Point(S(110), S(66)), Size = new Size(S(250), S(26)) };
            _lblFont = new Label { Font = UiFonts.Semibold85, ForeColor = TextPrimary, Location = new Point(S(370), S(72)), AutoSize = true, UseMnemonic = false, Text = cfg.FontPt + " pt" };
            _sliderFont.ValueChanged += delegate
            {
                _lblFont.Text = _sliderFont.Value + " pt";
                if (!_loading) Change("Ovl.FontSize", _sliderFont.Value, null);
            };
            _sliderFont.ValueCommitted += delegate { CommitSave(L.F("Text size {0} pt.", _sliderFont.Value)); };
            c2.Controls.Add(MutedLabel(L.T("Background"), cpad, S(104)));
            _sliderOpacity = new ModernSlider(0, 80, cfg.Opacity, 5, AccentBlue) { Location = new Point(S(110), S(98)), Size = new Size(S(250), S(26)) };
            _lblOpacity = new Label { Font = UiFonts.Semibold85, ForeColor = TextPrimary, Location = new Point(S(370), S(104)), AutoSize = true, UseMnemonic = false, Text = cfg.Opacity + " %" };
            _sliderOpacity.ValueChanged += delegate
            {
                _lblOpacity.Text = _sliderOpacity.Value + " %";
                if (!_loading) Change("Ovl.Opacity", _sliderOpacity.Value, null);
            };
            _sliderOpacity.ValueCommitted += delegate { CommitSave(L.F("Background {0} %.", _sliderOpacity.Value)); };
            c2.Controls.AddRange(new Control[] { _sliderFont, _lblFont, _sliderOpacity, _lblOpacity });
            // Live preview, drawn by the same painter as the in-game overlay.
            _prevPainter = new OvlPainter { Scale = OvlWindow.SystemScale() };   // same size as the real overlay (no large-text factor)
            _preview = new PictureBox { Location = new Point(cpad, S(136)), Size = new Size(inner, S(90)), BackColor = Color.FromArgb(70, 84, 104) };
            _preview.Paint += PaintPreview;
            c2.Controls.Add(_preview);
            Controls.Add(c2);
            y += c2.Height + S(10);

            // --- CARD 3: ITEMS + COLOURS ---
            var c3 = CreateCard(pad, y, w, S(166), L.T("ROWS, ITEMS AND COLOURS"));
            int cellW = S(124), cellX0 = cpad + S(42);
            string[] rowNames = { "CPU", "GPU", "FPS" };
            for (int r = 0; r < 3; r++)
            {
                int ry = S(30) + r * S(32);
                c3.Controls.Add(new Label { Text = rowNames[r], Font = UiFonts.Semibold85, ForeColor = TextMuted, Location = new Point(cpad, ry + S(5)), AutoSize = true, UseMnemonic = false });
                int row = r;
                _swRow[r] = CreateSwatch(inner + cpad - S(26), ry + S(2));
                _swRow[r].Click += delegate { PickRowColor(row); };
                c3.Controls.Add(_swRow[r]);
            }
            for (int i = 0; i < OvlConfig.ItemCount; i++)
            {
                int row = OvlConfig.RowOf(i);
                int col = i < 3 ? i : (i < 6 ? i - 3 : 0);
                int cx = cellX0 + col * cellW, cy = S(30) + row * S(32) + S(2);
                int item = i;
                _chkItem[i] = CreateCheck(OvlConfig.ItemTitles[i], cx, cy + S(2));
                Size pref = _chkItem[i].PreferredSize;
                if (pref.Width > cellW - S(32))
                {
                    _chkItem[i].AutoSize = false;
                    _chkItem[i].Size = new Size(cellW - S(32), pref.Height);
                }
                _chkItem[i].Checked = cfg.On[i];
                _chkItem[i].CheckedChanged += delegate { if (!_loading) Change("Ovl." + OvlConfig.ItemNames[item], _chkItem[item].Checked, null); };
                _swItem[i] = CreateSwatch(cx + cellW - S(30), cy);
                _swItem[i].Click += delegate { PickItemColor(item); };
                c3.Controls.Add(_chkItem[i]);
                c3.Controls.Add(_swItem[i]);
            }
            _chkApi = CreateCheck(L.T("Graphics API name"), cellX0 + cellW, S(30) + 2 * S(32) + S(4));
            _chkApi.Checked = cfg.ShowApi;
            _chkApi.CheckedChanged += delegate { if (!_loading) Change("Ovl.ShowApi", _chkApi.Checked, null); };
            c3.Controls.Add(_chkApi);
            _chkPerItem = CreateCheck(L.T("A different colour for each item"), cpad, S(30) + 3 * S(32) + S(4));
            _chkPerItem.Checked = cfg.PerItem;
            _chkPerItem.CheckedChanged += delegate
            {
                if (_loading) return;
                Change("Ovl.PerItemColor", _chkPerItem.Checked, null);
                RefreshColors();
            };
            c3.Controls.Add(_chkPerItem);
            Controls.Add(c3);
            y += c3.Height + S(10);

            _lblStatus = new Label
            {
                Text = "",
                Font = UiFonts.Regular82,
                ForeColor = TextMuted,
                AutoSize = false,
                Location = new Point(pad, y),
                Size = new Size(w, S(20)), AutoEllipsis = true,
                UseMnemonic = false
            };
            Controls.Add(_lblStatus);
            y += S(28);

            _loading = false;
            RefreshColors();
            RefreshSegments();
            ClientSize = new Size(ClientSize.Width, y);
        }

        // ---- hotkey recorder: click the button, press the combo (Esc cancels) ----

        private void StartRecording()
        {
            if (_recording) return;
            _recording = true;
            if (_service != null) _service.SuspendHotkey();   // so pressing the current combo reaches this window
            _btnHotkey.Text = L.T("Press keys...  (Esc = cancel)");
            _btnHotkey.ForeColor = AccentAmber;
            ShowStatus(L.T("Press the key combination you want, e.g. Ctrl+Alt+O or F10."), false);
        }

        private void StopRecording(string msg)
        {
            _recording = false;
            OvlConfig c = OvlConfig.Read(_settings);
            _btnHotkey.Text = OvlConfig.HotkeyText(c.HotkeyMods, c.HotkeyVk);
            _btnHotkey.ForeColor = TextPrimary;
            if (msg == null) { Apply(); ShowStatus("", false); }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (_recording)
            {
                Keys key = keyData & Keys.KeyCode;
                Keys mods = keyData & Keys.Modifiers;
                if (key == Keys.ShiftKey || key == Keys.ControlKey || key == Keys.Menu || key == Keys.LWin || key == Keys.RWin || key == Keys.None)
                    return true;   // wait for the real key
                if (key == Keys.Escape && mods == Keys.None) { StopRecording(null); return true; }
                bool fKey = key >= Keys.F1 && key <= Keys.F24;
                // Shift+letter would swallow that capital letter in every app: non-F-keys need Ctrl or Alt.
                if (!fKey && (mods & (Keys.Control | Keys.Alt)) == Keys.None)
                {
                    ShowStatus(L.T("Add Ctrl or Alt (only F-keys work alone or with Shift)."), true);
                    return true;
                }
                int m = ((mods & Keys.Alt) != 0 ? 1 : 0) | ((mods & Keys.Control) != 0 ? 2 : 0) | ((mods & Keys.Shift) != 0 ? 4 : 0);
                _settings.SetExtra("Ovl.HotkeyMods", m);
                _settings.SetExtra("Ovl.HotkeyVk", (int)key);
                if (!_chkHotkey.Checked) { _loading = true; _chkHotkey.Checked = true; _loading = false; _settings.SetExtra("Ovl.Hotkey", true); }
                string text = OvlConfig.HotkeyText(m, (int)key);
                StopRecording(text);
                CommitSave(L.F("Hotkey set to {0}.", text));
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // ---- changes ----

        private void Change(string key, bool value, string msg)
        {
            _settings.SetExtra(key, value);
            CommitSave(msg);
        }

        private void Change(string key, int value, string msg)
        {
            _settings.SetExtra(key, value);
            if (msg != null) CommitSave(msg); else Apply();
        }

        // Applies to the running overlay; for sliders the file is written on release (and when the window closes).
        private void Apply()
        {
            _dirty = true;
            if (_preview != null) _preview.Invalidate();
            if (_service != null) _service.ApplySettings();
            else if (_onChanged != null) _onChanged();
        }

        private void CommitSave(string okMsg)
        {
            Apply();
            string err;
            bool ok = _settings.Save(out err);
            if (ok) _dirty = false;
            ShowStatus(ok ? okMsg : L.F("Could not save: {0}", err), !ok);
        }

        private void ShowStatus(string msg, bool warn)
        {
            string svc = _service != null ? _service.Status : "";
            if (svc.Length > 0 && !warn) { _lblStatus.Text = svc; _lblStatus.ForeColor = AccentAmber; return; }
            _lblStatus.Text = msg;
            _lblStatus.ForeColor = warn ? AccentAmber : AccentGreen;
        }

        private void SetFont(string key)
        {
            _settings.SetExtra("Ovl.Font", key);
            RefreshSegments();
            CommitSave(L.F("Font: {0}.", OvlFonts.Titles[Array.IndexOf(OvlFonts.Keys, key)]));
        }

        // A game-like backdrop (sky, ground) so the outline can be judged on light and dark areas.
        private void PaintPreview(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Rectangle r = _preview.ClientRectangle;
            using (var sky = new System.Drawing.Drawing2D.LinearGradientBrush(r, Color.FromArgb(150, 190, 225), Color.FromArgb(60, 70, 60), 90f))
                g.FillRectangle(sky, r);
            using (var sun = new SolidBrush(Color.FromArgb(235, 240, 245))) g.FillEllipse(sun, r.Width * 2 / 3, -r.Height / 3, r.Height, r.Height);
            OvlConfig c = OvlConfig.Read(_settings);
            var snap = new OvlSnapshot { CpuPercent = 37, GpuTempC = 68, GpuPowerW = 112, VramGB = 6.4, CpuPowerW = 54, Fps = 144, Api = "DX12" };
            List<List<OvlSeg>> rows = OverlayService.Compose(c, snap, 78, 54);
            if (rows.Count == 0) return;
            using (Bitmap b = _prevPainter.Draw(rows, c, 0))
            {
                int x = c.Right ? r.Width - b.Width - S(8) : S(8);
                g.DrawImageUnscaled(b, x, S(6));
            }
        }

        private void SetPosition(bool right)
        {
            _settings.SetExtra("Ovl.Position", right ? "TopRight" : "TopLeft");
            RefreshSegments();
            CommitSave(right ? L.T("Top right.") : L.T("Top left."));
        }

        private void SetInterval(int ms)
        {
            _settings.SetExtra("Ovl.Interval", ms);
            RefreshSegments();
            CommitSave(ms == 500 ? L.T("Updating every 0.5 s.") : L.T("Updating every 1 s."));
        }

        private void RefreshSegments()
        {
            OvlConfig c = OvlConfig.Read(_settings);
            Mark(_btnLeft, !c.Right); Mark(_btnRight, c.Right);
            Mark(_btnHalf, c.IntervalMs == 500); Mark(_btnOne, c.IntervalMs != 500);
            for (int i = 0; i < _btnFont.Length; i++) Mark(_btnFont[i], OvlFonts.Keys[i] == c.FontKey);
            if (_preview != null) _preview.Invalidate();
        }

        private static void Mark(Button b, bool on)
        {
            b.BackColor = on ? AccentBlue : BgButton;
            b.ForeColor = on ? Color.White : TextPrimary;
        }

        // ---- colours ----

        private void RefreshColors()
        {
            OvlConfig c = OvlConfig.Read(_settings);
            for (int r = 0; r < 3; r++)
            {
                _swRow[r].BackColor = c.RowColor[r];
                _swRow[r].Visible = !c.PerItem;
            }
            for (int i = 0; i < OvlConfig.ItemCount; i++)
            {
                _swItem[i].BackColor = c.ColorOf(i);
                _swItem[i].Visible = c.PerItem;
            }
        }

        private Color? Pick(Color current)
        {
            using (ColorDialog dlg = new ColorDialog())
            {
                dlg.AnyColor = true;
                dlg.FullOpen = true;
                dlg.Color = current;
                if (dlg.ShowDialog(this) != DialogResult.OK) return null;
                return dlg.Color;
            }
        }

        private void PickRowColor(int row)
        {
            OvlConfig c = OvlConfig.Read(_settings);
            Color? picked = Pick(c.RowColor[row]);
            if (!picked.HasValue) return;
            _settings.SetExtra("Ovl.ColRow" + (row + 1), OvlConfig.ToHex(picked.Value));
            RefreshColors();
            CommitSave(L.T("Colour set."));
        }

        private void PickItemColor(int item)
        {
            OvlConfig c = OvlConfig.Read(_settings);
            Color? picked = Pick(c.ColorOf(item));
            if (!picked.HasValue) return;
            _settings.SetExtra("Ovl.Col" + OvlConfig.ItemNames[item], OvlConfig.ToHex(picked.Value));
            RefreshColors();
            CommitSave(L.T("Colour set."));
        }

        // ---- widgets (same look as the other sub-windows) ----

        private Label MutedLabel(string text, int x, int y)
        {
            return new Label { Text = text, Font = UiFonts.Regular85, ForeColor = TextMuted, Location = new Point(x, y), AutoSize = true, UseMnemonic = false };
        }

        private CheckBox CreateCheck(string text, int x, int y)
        {
            return new CheckBox { Text = text, ForeColor = TextPrimary, Location = new Point(x, y), AutoSize = true, UseMnemonic = false };
        }

        private Button CreateSwatch(int x, int y)
        {
            var b = new Button
            {
                Location = new Point(x, y), Size = new Size(S(26), S(22)),
                FlatStyle = FlatStyle.Flat, BackColor = Color.Gray, Cursor = Cursors.Hand, TabStop = false, UseMnemonic = false
            };
            b.FlatAppearance.BorderColor = BorderSubtle;
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.MouseOverBackColor = Color.Gray;
            b.BackColorChanged += delegate { b.FlatAppearance.MouseOverBackColor = b.BackColor; };
            return b;
        }

        private Panel CreateCard(int x, int y, int w, int h, string heading)
        {
            var p = new Panel { Location = new Point(x, y), Size = new Size(w, h), BackColor = BgCard };
            p.Paint += (s, e) => { using (var pen = new Pen(BorderSubtle, 1)) e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1); };
            p.Controls.Add(new Label { Text = heading, Font = UiFonts.CardHeader, ForeColor = TextMuted, Location = new Point(S(12), S(9)), AutoSize = true, UseMnemonic = false });
            return p;
        }

        private Button CreateButton(string text, int x, int y, int w, int h)
        {
            var btn = new Button
            {
                Text = text, Location = new Point(x, y), Size = new Size(w, h),
                FlatStyle = FlatStyle.Flat, BackColor = BgButton, ForeColor = TextPrimary,
                Font = UiFonts.Semibold84, Cursor = Cursors.Hand, TabStop = false, UseMnemonic = false
            };
            btn.FlatAppearance.BorderColor = BorderSubtle;
            btn.FlatAppearance.BorderSize = 1;
            btn.FlatAppearance.MouseOverBackColor = BgButtonHover;
            return btn;
        }
    }
}

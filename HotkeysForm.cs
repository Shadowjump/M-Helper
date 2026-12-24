using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using MHelper.Hardware;

namespace MHelper
{
    // Sub-window for the MSI Fn hotkeys (mic key, mode key, MSI Center key, ...).
    public sealed class HotkeysForm : Form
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
        private readonly HotkeyService _service;
        private readonly Action _onChanged;
        private readonly float _dpi;

        private Dictionary<string, HotkeyAction> _map;
        private readonly List<string> _order = new List<string>();
        private CheckBox _chkEnabled;
        private CheckBox _chkOsd;
        private CheckBox _chkMicLed;
        private Label _lblMsi;
        private Panel _cardKeys;
        private Button _btnAdd;
        private Button _btnReset;
        private Label _lblLast;
        private Label _lblStatus;
        private Panel _hdr;
        private string _flashId;
        private bool _learning;
        private bool _loading;
        private System.Windows.Forms.Timer _learnTimer;

        private int S(int px) { return (int)Math.Round(px * _dpi); }

        private readonly bool _micLedDefault;
        private bool _micLedTouched;

        internal HotkeysForm(AppSettings settings, HotkeyService service, Action onChanged, bool micLedDefault)
        {
            UiFit.Hook(this);
            _micLedDefault = micLedDefault;
            _settings = settings;
            _service = service;
            _onChanged = onChanged;

            AutoScaleMode = AutoScaleMode.None;
            _dpi = UiDpi.GetScale(this);

            Text = L.T("M-Helper — Hotkeys");
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            BackColor = BgWindow;
            ForeColor = TextPrimary;
            Font = UiFonts.DialogBody;
            DoubleBuffered = true;
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
            ClientSize = new Size(S(452), S(400));

            HotkeySettings hs = _settings.GetHotkeySettings();
            _map = hs.Map;
            foreach (string id in _map.Keys) _order.Add(id);

            BuildUi(hs);
            if (_service != null) _service.KeyPressed += OnKeyPressed;
            Shown += delegate { RefreshMsiState(); };
        }

        // True while "Add a key" waits for a press: MainForm then skips the key's action.
        internal bool IsLearning { get { return _learning; } }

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
            if (_service != null) _service.KeyPressed -= OnKeyPressed;
            if (_learnTimer != null) { _learnTimer.Stop(); _learnTimer.Dispose(); _learnTimer = null; }
            _learning = false;
            base.OnFormClosed(e);
        }

        private void BuildUi(HotkeySettings hs)
        {
            int pad = S(14);
            int cpad = S(12);
            int w = ClientSize.Width - pad * 2;

            _hdr = new Panel { Location = new Point(1, 1), Size = new Size(ClientSize.Width - 2, S(40)), BackColor = BgWindow };
            var lblHdr = new Label
            {
                Text = L.T("Hotkeys"),
                Font = UiFonts.SubWindowTitle,
                ForeColor = TextPrimary,
                Location = new Point(pad - 1, S(10)),
                AutoSize = true,
                UseMnemonic = false
            };
            var btnClose = new DarkButton
            {
                Text = "✕",
                FlatStyle = FlatStyle.Flat,
                ForeColor = TextMuted,
                BackColor = BgWindow,
                Size = new Size(S(28), S(26)),
                Location = new Point(_hdr.Width - pad - S(26), S(7)),
                Cursor = Cursors.Hand,
                TabStop = false,
                UseMnemonic = false
            };
            btnClose.FlatAppearance.BorderSize = 0;
            btnClose.FlatAppearance.MouseOverBackColor = BgCard;
            btnClose.Click += delegate { Close(); };
            _hdr.MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            lblHdr.MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            _hdr.Controls.AddRange(new Control[] { lblHdr, btnClose });
            Controls.Add(_hdr);

            int y = _hdr.Bottom + S(4);

            // --- CARD 1: ON / OFF ---
            var cardMain = CreateCard(pad, y, w, S(138), L.T("MSI FN KEYS"));
            _loading = true;
            _chkEnabled = CreateCheck(L.T("Let M-Helper handle the MSI Fn keys"), cpad, S(30));
            _chkEnabled.Checked = hs.Enabled;
            _chkEnabled.CheckedChanged += delegate { if (!_loading) SaveAll(_chkEnabled.Checked ? L.T("Hotkeys on.") : L.T("Hotkeys off.")); };
            _chkOsd = CreateCheck(L.T("Show a small popup when a key is used"), cpad, S(56));
            _chkOsd.Checked = hs.ShowOsd;
            _chkOsd.CheckedChanged += delegate { if (!_loading) SaveAll(_chkOsd.Checked ? L.T("Popup on.") : L.T("Popup off.")); };
            _chkMicLed = CreateCheck(L.T("Light the mute keys while muted"), cpad, S(82));
            _chkMicLed.Checked = hs.MicLed.HasValue ? hs.MicLed.Value : _micLedDefault;
            _micLedTouched = hs.MicLed.HasValue;
            _chkMicLed.CheckedChanged += delegate { if (_loading) return; _micLedTouched = true; SaveAll(_chkMicLed.Checked ? L.T("Mute key lights on.") : L.T("Mute key lights off.")); };
            _loading = false;
            _lblMsi = new Label
            {
                Text = L.T("Checking MSI Center..."),
                Font = UiFonts.Regular80,
                ForeColor = TextMuted,
                Location = new Point(cpad, S(110)),
                Size = new Size(w - cpad * 2, S(18)),
                AutoEllipsis = true,   // long translations: "..." and the full text on hover, not a cut-off line
                UseMnemonic = false
            };
            cardMain.Controls.AddRange(new Control[] { _chkEnabled, _chkOsd, _chkMicLed, _lblMsi });
            Controls.Add(cardMain);
            y += cardMain.Height + S(10);

            // --- CARD 2: KEYS (rows built in RebuildRows) ---
            _cardKeys = CreateCard(pad, y, w, S(100), L.T("KEYS"));
            Controls.Add(_cardKeys);

            _btnAdd = CreateButton(L.T("Add a key..."), pad, 0, S(120), S(30));
            _btnAdd.Click += delegate { StartLearning(); };
            _btnReset = CreateButton(L.T("Reset to defaults"), pad + S(128), 0, S(140), S(30));
            _btnReset.Click += delegate
            {
                _map = HotkeyCatalog.Defaults();
                _order.Clear();
                foreach (string id in _map.Keys) _order.Add(id);
                RebuildRows();
                SaveAll(L.T("Keys reset to defaults."));
            };
            _lblLast = new Label
            {
                Text = L.T("Press an MSI Fn key to see it here."),
                Font = UiFonts.Regular80,
                ForeColor = TextMuted,
                AutoSize = false,
                Size = new Size(w, S(18)),
                UseMnemonic = false
            };
            _lblStatus = new Label
            {
                Text = "",
                Font = UiFonts.Regular82,
                ForeColor = TextMuted,
                AutoSize = false,
                Size = new Size(w, S(20)), AutoEllipsis = true,
                UseMnemonic = false
            };
            Controls.AddRange(new Control[] { _btnAdd, _btnReset, _lblLast, _lblStatus });

            RebuildRows();
        }

        private void RebuildRows()
        {
            int pad = S(14);
            int cpad = S(12);
            int w = S(452) - pad * 2;   // not ClientSize.Width: a scroll bar (UiScroll) changes that
            int rowH = S(32);

            SuspendLayout();
            for (int i = _cardKeys.Controls.Count - 1; i >= 1; i--)   // keep the heading label
            {
                Control c = _cardKeys.Controls[i];
                _cardKeys.Controls.RemoveAt(i);
                c.Dispose();
            }

            int y = S(30);
            if (_order.Count == 0)
            {
                _cardKeys.Controls.Add(new Label
                {
                    Text = L.T("No keys. Use \"Add a key\" and press the key."),
                    Font = UiFonts.Regular83,
                    ForeColor = TextMuted,
                    Location = new Point(cpad, y + S(6)),
                    AutoSize = true,
                    UseMnemonic = false
                });
                y += rowH;
            }

            int actW = S(212);
            foreach (string id in _order)
            {
                string keyId = id;
                bool flash = keyId == _flashId;
                var lbl = new Label
                {
                    Text = HotkeyCatalog.KeyLabel(keyId),
                    Font = UiFonts.Regular85,
                    ForeColor = flash ? AccentGreen : TextPrimary,
                    Location = new Point(cpad, y + S(7)),
                    Size = new Size(w - cpad * 2 - actW - S(36), S(18)),
                    AutoEllipsis = true,
                    UseMnemonic = false
                };
                HotkeyAction act;
                if (!_map.TryGetValue(keyId, out act)) act = HotkeyAction.None;
                var btnAct = CreateButton(HotkeyCatalog.ActionLabel(act) + "  ▾", w - cpad - S(30) - actW, y + S(2), actW, S(28));
                btnAct.Font = UiFonts.Regular83;
                btnAct.TextAlign = ContentAlignment.MiddleLeft;
                if (act == HotkeyAction.None) btnAct.ForeColor = TextMuted;
                btnAct.Click += delegate { ShowActionMenu(keyId, btnAct); };
                var btnDel = CreateButton("✕", w - cpad - S(26), y + S(2), S(26), S(28));
                btnDel.ForeColor = TextMuted;
                btnDel.Click += delegate
                {
                    _map.Remove(keyId);
                    _order.Remove(keyId);
                    BeginInvoke((Action)RebuildRows);
                    SaveAll(L.F("{0} removed.", HotkeyCatalog.KeyLabel(keyId)));
                };
                _cardKeys.Controls.AddRange(new Control[] { lbl, btnAct, btnDel });
                y += rowH;
            }
            _cardKeys.Height = y + S(8);

            int fy = _cardKeys.Bottom + S(10);
            _btnAdd.Location = new Point(pad, fy);
            _btnReset.Location = new Point(_btnAdd.Right + S(8), fy);
            _btnAdd.Enabled = _order.Count < HotkeyCatalog.MaxKeys;
            fy += S(38);
            _lblLast.Location = new Point(pad, fy);
            fy += S(22);
            _lblStatus.Location = new Point(pad, fy);
            fy += S(28);
            UiScroll.SetHeight(this, fy, null);
            UiFit.Apply(this);   // the rows were just rebuilt: fit their (translated) text again
            ResumeLayout(true);
            Invalidate();
        }

        private void ShowActionMenu(string keyId, Button anchor)
        {
            var menu = new ModernDarkMenuStrip();
            HotkeyAction cur;
            if (!_map.TryGetValue(keyId, out cur)) cur = HotkeyAction.None;
            foreach (HotkeyAction a in HotkeyCatalog.ActionOrder)
            {
                HotkeyAction pick = a;
                var item = new ToolStripMenuItem((a == cur ? "✓  " : "     ") + HotkeyCatalog.ActionLabel(a));
                item.Click += delegate
                {
                    _map[keyId] = pick;
                    BeginInvoke((Action)RebuildRows);
                    SaveAll(L.F("{0}: {1}.", HotkeyCatalog.KeyLabel(keyId), HotkeyCatalog.ActionLabel(pick)));
                };
                menu.Items.Add(item);
            }
            menu.Closed += delegate { BeginInvoke((Action)menu.Dispose); };
            menu.Show(anchor, new Point(0, anchor.Height));
        }

        private void StartLearning()
        {
            if (_service == null || !_service.IsInstalled)
            {
                SetStatus(L.T("Turn on \"Let M-Helper handle the MSI Fn keys\" first."), true);
                return;
            }
            _learning = true;
            _btnAdd.Text = L.T("Press the key...");
            _btnAdd.BackColor = AccentBlue;
            SetStatus(L.T("Press the Fn key you want to add (10 seconds)."), false);
            if (_learnTimer == null)
            {
                _learnTimer = new System.Windows.Forms.Timer { Interval = 10000 };
                _learnTimer.Tick += delegate { StopLearning(); SetStatus(L.T("No MSI key pressed. Keys Windows already handles can't be added."), true); };
            }
            _learnTimer.Stop();
            _learnTimer.Start();
        }

        private void StopLearning()
        {
            _learning = false;
            if (_learnTimer != null) _learnTimer.Stop();
            _btnAdd.Text = L.T("Add a key...");
            _btnAdd.BackColor = BgButton;
        }

        private void OnKeyPressed(string id)
        {
            if (IsDisposed) return;
            HotkeyAction act;
            bool known = _map.TryGetValue(id, out act);
            _lblLast.Text = known
                ? L.F("Last key: {0} ({1}) → {2}", HotkeyCatalog.KeyLabel(id), id, HotkeyCatalog.ActionLabel(act))
                : L.F("Last key: {0} ({1}) → not set", HotkeyCatalog.KeyLabel(id), id);
            _lblLast.ForeColor = TextPrimary;

            if (!_learning) return;
            StopLearning();
            _flashId = id;
            if (!known)
            {
                if (_order.Count >= HotkeyCatalog.MaxKeys) { SetStatus(L.T("Key list is full."), true); return; }
                _map[id] = HotkeyAction.None;
                _order.Add(id);
                SaveAll(L.F("{0} added. Pick what it does.", HotkeyCatalog.KeyLabel(id)));
            }
            else
            {
                SetStatus(L.F("{0} is already in the list.", HotkeyCatalog.KeyLabel(id)), false);
            }
            RebuildRows();
        }

        private void SaveAll(string okMsg)
        {
            _settings.UpdateHotkeySettings(_chkEnabled.Checked, _chkOsd.Checked, _micLedTouched ? (bool?)_chkMicLed.Checked : null, _map);
            string err;
            bool ok = _settings.Save(out err);
            SetStatus(ok ? okMsg : L.F("Could not save: {0}", err), !ok);
            if (_onChanged != null) _onChanged();
        }

        private void RefreshMsiState()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                int running = SystemTuning.IsMsiHotkeyServiceRunning() ? 1 : 0;
                if (IsDisposed || !IsHandleCreated) return;
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        if (IsDisposed) return;
                        if (running > 0)
                        {
                            _lblMsi.Text = L.T("MSI Center is running, so it handles these keys. Stop it in Extra to use these.");
                            _lblMsi.ForeColor = AccentAmber;
                        }
                        else
                        {
                            _lblMsi.Text = L.T("MSI Center is off, so M-Helper handles these keys.");
                            _lblMsi.ForeColor = AccentGreen;
                        }
                    });
                }
                catch { }
            });
        }

        private void SetStatus(string msg, bool warn)
        {
            if (_lblStatus == null) return;
            _lblStatus.Text = msg;
            _lblStatus.ForeColor = warn ? AccentAmber : AccentGreen;
        }

        private CheckBox CreateCheck(string text, int x, int y)
        {
            return new DarkCheckBox { Text = text, ForeColor = TextPrimary, Location = new Point(x, y), AutoSize = true, UseMnemonic = false };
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
            var btn = new DarkButton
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

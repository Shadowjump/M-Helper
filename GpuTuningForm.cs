using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using MHelper.Hardware;

namespace MHelper
{
    // Sub-window for NVIDIA GPU tuning: P0 core/memory clock offsets and a max clock limit.
    public sealed class GpuTuningForm : Form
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
        private readonly float _dpi;
        private readonly ToolTip _tips = new ToolTip();

        private Panel _hdr;
        private Label _lblName, _lblCore, _lblMem, _lblLimit, _lblNow, _lblStatus;
        private ModernSlider _sCore, _sMem, _sLimit;
        private CheckBox _chkLimit, _chkStartup;
        private Button _btnApply, _btnReset, _btnRead;
        private bool _busy;

        private int S(int px) { return (int)Math.Round(px * _dpi); }

        public GpuTuningForm(AppSettings settings, Action onChanged)
        {
            UiFit.Hook(this);
            _settings = settings;
            _onChanged = onChanged;

            AutoScaleMode = AutoScaleMode.None;
            _dpi = UiDpi.GetScale(this);

            Text = L.T("M-Helper — GPU tuning");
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

            BuildUi();
            Shown += delegate { ReadGpu(false); };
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
            _tips.Dispose();
            base.OnFormClosed(e);
        }

        private void BuildUi()
        {
            int pad = S(14);
            int cpad = S(12);
            int w = ClientSize.Width - pad * 2;
            int iw = w - cpad * 2;

            _hdr = new Panel { Location = new Point(1, 1), Size = new Size(ClientSize.Width - 2, S(40)), BackColor = BgWindow };
            var lblHdr = new Label
            {
                Text = L.T("GPU tuning"), Font = UiFonts.SubWindowTitle, ForeColor = TextPrimary,
                Location = new Point(pad - 1, S(10)), AutoSize = true, UseMnemonic = false
            };
            var btnClose = new Button
            {
                Text = "✕", FlatStyle = FlatStyle.Flat, ForeColor = TextMuted, BackColor = BgWindow,
                Size = new Size(S(28), S(26)), Location = new Point(_hdr.Width - pad - S(26), S(7)),
                Cursor = Cursors.Hand, TabStop = false, UseMnemonic = false
            };
            btnClose.FlatAppearance.BorderSize = 0;
            btnClose.FlatAppearance.MouseOverBackColor = BgCard;
            btnClose.Click += delegate { Close(); };
            _hdr.MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            lblHdr.MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            _hdr.Controls.AddRange(new Control[] { lblHdr, btnClose });
            Controls.Add(_hdr);

            int y = _hdr.Bottom + S(2);
            string gpuName = GpuTuning.GpuName;
            _lblName = new Label
            {
                Text = gpuName.Length > 0 ? gpuName : L.T("No NVIDIA laptop GPU found"),
                Font = UiFonts.Regular83, ForeColor = TextMuted, Location = new Point(pad, y),
                Size = new Size(w, S(18)), AutoEllipsis = true, UseMnemonic = false
            };
            Controls.Add(_lblName);
            y += S(24);

            GpuClockInfo d = GpuTuning.DefaultInfo(gpuName);
            int sx = cpad - S(4), sw = iw + S(8);

            // --- CARD: CLOCK OFFSETS ---
            var card = CreateCard(pad, y, w, S(246), L.T("CLOCK OFFSETS"));
            _lblCore = Caption(L.T("Core offset"), cpad, S(32));
            _coreVal = ValueText(cpad, S(32), iw);
            _sCore = Slider(d.CoreMin, d.CoreMax, 0, 5, sx, S(52), sw);
            _lblMem = Caption(L.T("Memory offset"), cpad, S(86));
            _memVal = ValueText(cpad, S(86), iw);
            _sMem = Slider(d.MemMin, d.MemMax, 0, 10, sx, S(106), sw);
            _chkLimit = new CheckBox { Text = L.T("Max clock limit"), ForeColor = TextPrimary, Location = new Point(cpad, S(140)), AutoSize = true, UseMnemonic = false };
            _lblLimit = new Label
            {
                Font = UiFonts.Regular85, ForeColor = TextPrimary, AutoSize = false, TextAlign = ContentAlignment.MiddleRight,
                Location = new Point(cpad + iw - S(120), S(140)), Size = new Size(S(120), S(20)), UseMnemonic = false
            };
            _sLimit = Slider(GpuTuning.LimitMin, GpuTuning.LimitMax, 2000, 10, sx, S(162), sw);
            _chkStartup = new CheckBox
            {
                Text = L.T("Apply on startup and after mode changes"), ForeColor = TextPrimary,
                Location = new Point(cpad, S(204)), AutoSize = true, UseMnemonic = false
            };
            card.Controls.AddRange(new Control[] { _lblCore, _coreVal, _sCore, _lblMem, _memVal, _sMem, _chkLimit, _lblLimit, _sLimit, _chkStartup });
            Controls.Add(card);
            y += card.Height + S(10);

            _sCore.SetValueSilently(_settings.GetExtraInt(GpuTuning.KeyCore, 0));
            _sMem.SetValueSilently(_settings.GetExtraInt(GpuTuning.KeyMem, 0));
            int lim = _settings.GetExtraInt(GpuTuning.KeyLimit, 0);
            _chkLimit.Checked = lim > 0;
            if (lim > 0) _sLimit.SetValueSilently(lim);
            _chkStartup.Checked = _settings.GetExtraBool(GpuTuning.KeyEnabled, false);
            RefreshLabels();

            _chkLimit.CheckedChanged += delegate { RefreshLabels(); };
            _sCore.ValueChanged += delegate { RefreshLabels(); };
            _sMem.ValueChanged += delegate { RefreshLabels(); };
            _sLimit.ValueChanged += delegate { RefreshLabels(); };

            _btnApply = CreateButton(L.T("Apply"), pad, y, S(90), S(30));
            _btnApply.BackColor = AccentBlue;
            _btnApply.Click += delegate { DoApply(false); };
            _btnReset = CreateButton(L.T("Reset"), pad + S(98), y, S(90), S(30));
            _btnReset.Click += delegate { DoApply(true); };
            _btnRead = CreateButton(L.T("Read now (wakes GPU)"), pad + S(196), y, w - S(196), S(30));
            _btnRead.Visible = false;
            _btnRead.Click += delegate { ReadGpu(true); };
            Controls.AddRange(new Control[] { _btnApply, _btnReset, _btnRead });
            y += S(38);

            _lblNow = new Label
            {
                Text = L.T("Reading GPU..."), Font = UiFonts.Regular80, ForeColor = TextMuted,
                Location = new Point(pad, y), Size = new Size(w, S(18)), UseMnemonic = false
            };
            y += S(22);
            _lblStatus = new Label
            {
                Text = "", Font = UiFonts.Regular82, ForeColor = TextMuted,
                Location = new Point(pad, y), Size = new Size(w, S(36)), AutoEllipsis = true, UseMnemonic = false
            };
            Controls.AddRange(new Control[] { _lblNow, _lblStatus });
            y += S(42);
            ClientSize = new Size(ClientSize.Width, y);

            _tips.SetToolTip(_sCore, L.T("Raise in small steps; if a game crashes or glitches, lower it."));
            _tips.SetToolTip(_sMem, L.T("Memory is touchier than core: raise it in small steps and lower it if a game crashes."));
            _tips.SetToolTip(_chkLimit, L.T("Caps the highest GPU speed. Lowers heat and fan noise, costs some performance."));
            _tips.SetToolTip(_sLimit, L.T("Highest GPU clock allowed (MHz)."));
            _tips.SetToolTip(_chkStartup, L.T("Re-applies these values when M-Helper starts and when the performance mode changes.\nThe sleeping GPU is never woken for this."));
            _tips.SetToolTip(_btnReset, L.T("Set both offsets to 0 and remove the clock limit."));
            _tips.SetToolTip(_btnRead, L.T("Wakes the GPU once to show its current offsets."));
        }

        private static string Signed(int v) { return (v > 0 ? "+" : "") + v + " MHz"; }

        // GpuTuning errors are translated where built, except AsleepMessage (kept English for IsAsleepError).
        private static string ErrText(string err) { return GpuTuning.IsAsleepError(err) ? GpuTuning.AsleepText : err; }

        private void RefreshLabels()
        {
            if (_sLimit == null || _lblLimit == null) return;
            _coreVal.Text = Signed(_sCore.Value);
            _memVal.Text = Signed(_sMem.Value);
            _lblLimit.Text = _chkLimit.Checked ? _sLimit.Value + " MHz" : L.T("No limit");
            _lblLimit.ForeColor = _chkLimit.Checked ? TextPrimary : TextMuted;
            _sLimit.Enabled = _chkLimit.Checked;
        }

        private Label _coreVal, _memVal;

        private Label Caption(string text, int x, int y)
        {
            return new Label { Text = text, Font = UiFonts.Regular85, ForeColor = TextPrimary, Location = new Point(x, y), AutoSize = true, UseMnemonic = false };
        }

        private Label ValueText(int x, int y, int iw)
        {
            return new Label
            {
                Font = UiFonts.Regular85, ForeColor = TextPrimary, AutoSize = false, TextAlign = ContentAlignment.MiddleRight,
                Location = new Point(x + iw - S(120), y - S(1)), Size = new Size(S(120), S(20)), UseMnemonic = false
            };
        }

        private ModernSlider Slider(int min, int max, int value, int step, int x, int y, int w)
        {
            return new ModernSlider(min, max, value, step, AccentBlue)
            {
                BackColor = BgCard, Location = new Point(x, y), Size = new Size(w, S(26))
            };
        }

        private void SaveSettings()
        {
            _settings.SetExtra(GpuTuning.KeyEnabled, _chkStartup.Checked);
            _settings.SetExtra(GpuTuning.KeyCore, _sCore.Value);
            _settings.SetExtra(GpuTuning.KeyMem, _sMem.Value);
            _settings.SetExtra(GpuTuning.KeyLimit, _chkLimit.Checked ? _sLimit.Value : 0);
            string err;
            if (!_settings.Save(out err)) SetStatus(L.F("Could not save: {0}", err), true);
            if (_onChanged != null) _onChanged();
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            _btnApply.Enabled = !busy;
            _btnReset.Enabled = !busy;
            _btnRead.Enabled = !busy;
        }

        private void DoApply(bool reset)
        {
            if (_busy) return;
            if (reset)
            {
                _sCore.SetValueSilently(0);
                _sMem.SetValueSilently(0);
                _chkLimit.Checked = false;
                RefreshLabels();
            }
            SaveSettings();
            int core = _sCore.Value, mem = _sMem.Value;
            int? limit = _chkLimit.Checked ? (int?)_sLimit.Value : null;
            bool startup = _chkStartup.Checked;
            SetBusy(true);
            SetStatus(L.T("Applying..."), false);
            ThreadPool.QueueUserWorkItem(delegate
            {
                string e1, e2 = null;
                bool ok1 = GpuTuning.Apply(core, mem, out e1);
                // Always set or clear the limit (null = -rgc), even if the offsets failed: else a removed cap stays on.
                bool ok2 = GpuTuning.SetClockLimit(limit, out e2);
                string msg; bool warn;
                if (!ok1 && GpuTuning.IsAsleepError(e1))
                {
                    msg = startup ? L.F("Saved. {0}", GpuTuning.AsleepText)
                                  : L.T("Saved, but the GPU is asleep. Turn on \"Apply on startup\" so it applies when a game starts.");
                    warn = true;
                }
                else if (!ok1) { msg = (!ok2 && e2 != e1) ? e1 + " " + ErrText(e2) : e1; warn = true; }
                else if (!ok2) { msg = L.F("Offsets applied. Clock limit: {0}", ErrText(e2)); warn = true; }
                else
                {
                    msg = reset ? L.T("Reset: offsets 0, no clock limit.")
                        : limit.HasValue ? L.F("Applied: core {0}, memory {1}, limit {2} MHz.", Signed(core), Signed(mem), limit.Value)
                                         : L.F("Applied: core {0}, memory {1}.", Signed(core), Signed(mem));
                    warn = false;
                }
                OnUi(delegate
                {
                    SetBusy(false);
                    SetStatus(msg, warn);
                    if (ok1) ReadGpu(false);
                });
            });
        }

        // Reads the GPU. wake=false never wakes it; the "Read now" button passes true.
        private void ReadGpu(bool wake)
        {
            if (_busy) return;
            if (!GpuTuning.IsAvailable) { _lblNow.Text = L.T("No NVIDIA laptop GPU found."); return; }
            if (wake) SetBusy(true);
            ThreadPool.QueueUserWorkItem(delegate
            {
                string err;
                GpuClockInfo info = GpuTuning.Read(wake, out err);
                OnUi(delegate
                {
                    if (wake) SetBusy(false);
                    if (info == null) { _lblNow.Text = err ?? L.T("GPU not readable."); return; }
                    if (!info.Awake)
                    {
                        _lblNow.Text = ErrText(err ?? GpuTuning.AsleepMessage);
                        _lblNow.ForeColor = AccentAmber;
                        _btnRead.Visible = err == null;
                        return;
                    }
                    _btnRead.Visible = false;
                    _lblNow.ForeColor = TextMuted;
                    _lblNow.Text = info.Editable
                        ? L.F("On the GPU now: core {0}, memory {1}", Signed(info.CoreMhz), Signed(info.MemMhz))
                        : L.F("On the GPU now: core {0}, memory {1} (driver blocks changes)", Signed(info.CoreMhz), Signed(info.MemMhz));
                });
            });
        }

        private void OnUi(Action a)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke((Action)delegate { if (!IsDisposed) a(); }); } catch { }
        }

        private void SetStatus(string msg, bool warn)
        {
            _lblStatus.Text = msg;
            _lblStatus.ForeColor = warn ? AccentAmber : AccentGreen;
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

using System;
using System.Drawing;
using System.Windows.Forms;
using MHelper.Hardware;

namespace MHelper
{
    /// <summary>
    /// Single-colour keyboard backlight through the EC (msi-ec kbd_bl: 0xD3 = 0x80 + level 0..3), for laptops with no USB
    /// RGB keyboard (Katana GF66 12UG, issue #17). The level is not saved: the EC keeps it and the laptop's own Fn key
    /// changes it too, so the window reads it when it opens. The brightness can follow the CPU temperature (issue #26).
    /// </summary>
    public sealed class KeyboardBacklightForm : Form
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

        private readonly MsiAcpi _acpi;
        private readonly float _dpi;
        private readonly Button[] _levelBtns = new Button[MsiAcpi.KbdBacklightMaxLevel + 1];
        private Label _lblStatus;
        private int? _level;
        private readonly AppSettings _settings;
        private readonly KeyboardLightFollow _follow;
        private readonly Action _followChanged;
        private CheckBox _chkFollow, _chkOff;
        private Label _lblLow, _lblHigh;
        private NumericUpDown _numLow, _numHigh;
        private Timer _live;
        private bool _loading;

        private int S(int px) { return (int)Math.Round(px * _dpi); }

        internal KeyboardBacklightForm(MsiAcpi acpi, AppSettings settings, KeyboardLightFollow follow, Action followChanged)
        {
            UiFit.Hook(this);
            _acpi = acpi;
            _settings = settings;
            _follow = follow;
            _followChanged = followChanged;

            AutoScaleMode = AutoScaleMode.None;
            _dpi = UiDpi.GetScale(this);

            Text = L.T("M-Helper — Keyboard light");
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
            ClientSize = new Size(S(444), S(296));

            BuildUi();
            _level = _acpi != null ? _acpi.ReadKbdBacklightLevel() : null;
            RefreshUi();
            if (_level.HasValue) SetStatus(L.T("The laptop's own backlight key changes it too."), false, true);
            else SetStatus(L.T("Could not read the keyboard backlight."), true, false);

            // While it follows the temperature: show the level and the reading as they change.
            _live = new Timer { Interval = 1000 };
            _live.Tick += delegate { if (Following) ShowFollowing(); };
            _live.Start();
            Disposed += delegate { _live.Dispose(); };
            if (Following) ShowFollowing();
        }

        private bool Following { get { return _chkFollow.Checked && _level.HasValue; } }

        private void ShowFollowing()
        {
            int? now = _acpi != null ? _acpi.ReadKbdBacklightLevel() : null;
            if (now.HasValue) _level = now;
            RefreshUi();
            int? t = _follow != null ? _follow.ShownTempC : null;
            string reading = t.HasValue && _level.HasValue ? L.F("CPU {0} °C", t.Value) + " → " + _levelBtns[_level.Value].Text + ". " : "";
            SetStatus(reading + L.T("The laptop's own backlight key works too, until the temperature reaches the next step."), false, true);
        }

        private void SaveFollow()
        {
            if (_loading) return;
            // The two temperatures stay at least MinRangeC apart: the one not being changed moves along.
            _loading = true;
            if (_numHigh.Value < _numLow.Value + KeyboardLightFollow.MinRangeC)
            {
                if (_numHigh.Focused || _numHigh.ContainsFocus) _numLow.Value = _numHigh.Value - KeyboardLightFollow.MinRangeC;
                else _numHigh.Value = _numLow.Value + KeyboardLightFollow.MinRangeC;
            }
            _loading = false;
            _settings.SetExtra(KeyboardLightFollow.KeyOn, _chkFollow.Checked);
            _settings.SetExtra(KeyboardLightFollow.KeyLow, (int)_numLow.Value);
            _settings.SetExtra(KeyboardLightFollow.KeyHigh, (int)_numHigh.Value);
            _settings.SetExtra(KeyboardLightFollow.KeyOff, _chkOff.Checked);
            string err;
            bool saved = _settings.Save(out err);
            if (_followChanged != null) _followChanged();
            if (_follow != null) _follow.Resend(0);
            if (Following) ShowFollowing();
            else
            {
                if (_acpi != null) _level = _acpi.ReadKbdBacklightLevel();
                RefreshUi();
                SetStatus(L.T("The laptop's own backlight key changes it too."), false, true);
            }
            if (!saved) SetStatus(L.F("Could not save the settings: {0}", err), true, false);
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

        private void BuildUi()
        {
            int pad = S(14);
            int cpad = S(12);
            int w = ClientSize.Width - pad * 2;

            var hdr = new Panel { Location = new Point(1, 1), Size = new Size(ClientSize.Width - 2, S(42)), BackColor = BgWindow };
            var lblHdr = new Label
            {
                Text = L.T("Keyboard light"),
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
                Location = new Point(hdr.Width - pad - S(26), S(8)),
                Cursor = Cursors.Hand,
                TabStop = false,
                UseMnemonic = false
            };
            int subX = pad + S(130);
            var lblHdrSub = new Label
            {
                Text = L.T("Single colour (EC)"),
                Font = UiFonts.Regular80,
                ForeColor = TextMuted,
                Location = new Point(subX, S(14)),
                Size = new Size(Math.Max(S(60), btnClose.Left - S(8) - subX), S(17)),
                AutoEllipsis = true,
                UseMnemonic = false
            };
            btnClose.FlatAppearance.BorderSize = 0;
            btnClose.FlatAppearance.MouseOverBackColor = BgCard;
            btnClose.Click += delegate { Close(); };
            hdr.MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            lblHdr.MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            lblHdrSub.MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            hdr.Controls.AddRange(new Control[] { lblHdr, lblHdrSub, btnClose });
            UiFit.HeaderSub(lblHdr, lblHdrSub, btnClose);
            Controls.Add(hdr);

            int y = hdr.Bottom + S(4);
            var card = new Panel { Location = new Point(pad, y), Size = new Size(w, S(76)), BackColor = BgCard };
            card.Paint += (s, e) => { using (var pen = new Pen(BorderSubtle, 1)) e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1); };
            card.Controls.Add(new Label
            {
                Text = L.T("BRIGHTNESS"),
                Font = UiFonts.CardHeader,
                ForeColor = TextMuted,
                Location = new Point(cpad, S(9)),
                AutoSize = true,
                UseMnemonic = false
            });
            string[] names = { L.T("Off"), L.T("Low"), L.TC("Backlight level: Medium", "Medium"), L.T("High") };
            int gap = S(6);
            int bw = (w - cpad * 2 - gap * 3) / 4;
            for (int i = 0; i < _levelBtns.Length; i++)
            {
                int level = i;
                int x = cpad + (bw + gap) * i;
                Button b = CreateButton(names[i], x, S(34), i == _levelBtns.Length - 1 ? w - cpad - x : bw, S(30));
                b.Click += delegate { SetLevel(level); };
                _levelBtns[i] = b;
                card.Controls.Add(b);
            }
            Controls.Add(card);
            y = card.Bottom + S(10);

            // --- follow the CPU temperature ---
            int low, high; bool off;
            KeyboardLightFollow.GetRange(_settings, out low, out high, out off);
            _loading = true;
            var auto = new Panel { Location = new Point(pad, y), Size = new Size(w, S(110)), BackColor = BgCard };
            auto.Paint += (s, e) => { using (var pen = new Pen(BorderSubtle, 1)) e.Graphics.DrawRectangle(pen, 0, 0, auto.Width - 1, auto.Height - 1); };
            _chkFollow = CreateCheck(L.T("Brightness follows the CPU temperature"), cpad, S(8), w - cpad * 2);
            _chkFollow.Checked = _settings.GetExtraBool(KeyboardLightFollow.KeyOn, false);
            int half = (w - cpad * 2 - S(16)) / 2, numW = S(58);
            _lblLow = CreateLabel(L.T("Dimmest below °C"), cpad, S(41), half - numW - S(6));
            _numLow = CreateNumber(cpad + half - numW, S(38), numW, KeyboardLightFollow.MinC, KeyboardLightFollow.MaxC - KeyboardLightFollow.MinRangeC, low);
            _lblHigh = CreateLabel(L.T("Brightest from °C"), cpad + half + S(16), S(41), half - numW - S(6));
            _numHigh = CreateNumber(w - cpad - numW, S(38), numW, KeyboardLightFollow.MinC + KeyboardLightFollow.MinRangeC, KeyboardLightFollow.MaxC, high);
            _chkOff = CreateCheck(L.T("Off instead of Low while the CPU is cool"), cpad, S(76), w - cpad * 2);
            _chkOff.Checked = off;
            auto.Controls.AddRange(new Control[] { _chkFollow, _lblLow, _numLow, _lblHigh, _numHigh, _chkOff });
            Controls.Add(auto);
            _loading = false;
            _chkFollow.CheckedChanged += delegate { SaveFollow(); };
            _chkOff.CheckedChanged += delegate { SaveFollow(); };
            _numLow.ValueChanged += delegate { SaveFollow(); };
            _numHigh.ValueChanged += delegate { SaveFollow(); };
            y = auto.Bottom + S(10);

            _lblStatus = new Label
            {
                Font = UiFonts.Regular80,
                ForeColor = TextMuted,
                Location = new Point(pad, y),
                Size = new Size(w, S(36)),
                UseMnemonic = false
            };
            Controls.Add(_lblStatus);
        }

        private void SetLevel(int level)
        {
            if (_acpi == null) return;
            bool ok = _acpi.SetKbdBacklightLevel(level);
            _level = ok ? level : _acpi.ReadKbdBacklightLevel();
            RefreshUi();
            if (ok) SetStatus(level == 0 ? L.T("Keyboard backlight off.") : L.F("Keyboard backlight: {0}.", _levelBtns[level].Text), false, false);
            else SetStatus(L.T("Could not set the keyboard backlight."), true, false);
        }

        private void RefreshUi()
        {
            for (int i = 0; i < _levelBtns.Length; i++)
            {
                Button b = _levelBtns[i];
                b.Enabled = _level.HasValue && !_chkFollow.Checked;   // the temperature picks it then
                bool active = _level.HasValue && _level.Value == i;
                b.BackColor = active ? AccentBlue : BgButton;
                b.FlatAppearance.MouseOverBackColor = active ? AccentBlue : BgButtonHover;
                b.FlatAppearance.BorderColor = active ? AccentBlue : BorderSubtle;
                b.ForeColor = b.Enabled || active ? TextPrimary : TextMuted;
            }
            _chkFollow.Enabled = _level.HasValue || _chkFollow.Checked;
            bool on = _chkFollow.Checked;
            _numLow.Enabled = _numHigh.Enabled = _chkOff.Enabled = on;
            _lblLow.ForeColor = _lblHigh.ForeColor = on ? TextPrimary : TextMuted;
        }

        private CheckBox CreateCheck(string text, int x, int y, int w)
        {
            return new DarkCheckBox
            {
                Text = text, Location = new Point(x, y), Size = new Size(w, S(24)), AutoEllipsis = true,
                ForeColor = TextPrimary, BackColor = BgCard, Font = UiFonts.Regular83, Cursor = Cursors.Hand, TabStop = false, UseMnemonic = false
            };
        }

        private Label CreateLabel(string text, int x, int y, int w)
        {
            return new Label
            {
                Text = text, Location = new Point(x, y), Size = new Size(w, S(20)), AutoEllipsis = true,
                ForeColor = TextPrimary, Font = UiFonts.Regular83, UseMnemonic = false
            };
        }

        private NumericUpDown CreateNumber(int x, int y, int w, int min, int max, int value)
        {
            var n = new NumericUpDown
            {
                Minimum = min, Maximum = max, Increment = 5, Value = Math.Max(min, Math.Min(max, value)),
                Location = new Point(x, y), Size = new Size(w, S(24)), BackColor = BgButton, ForeColor = TextPrimary,
                BorderStyle = BorderStyle.FixedSingle, TextAlign = HorizontalAlignment.Center
            };
            UiScroll.KeepWheelOff(n);
            return n;
        }

        private void SetStatus(string msg, bool warn, bool muted)
        {
            _lblStatus.Text = msg;
            _lblStatus.ForeColor = warn ? AccentAmber : (muted ? TextMuted : AccentGreen);
        }

        private Button CreateButton(string text, int x, int y, int w, int h)
        {
            var btn = new DarkButton
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(w, h),
                FlatStyle = FlatStyle.Flat,
                BackColor = BgButton,
                ForeColor = TextPrimary,
                Font = UiFonts.Semibold84,
                Cursor = Cursors.Hand,
                TabStop = false,
                UseMnemonic = false
            };
            btn.FlatAppearance.BorderColor = BorderSubtle;
            btn.FlatAppearance.BorderSize = 1;
            btn.FlatAppearance.MouseOverBackColor = BgButtonHover;
            return btn;
        }
    }
}

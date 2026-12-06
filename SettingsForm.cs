using System;
using System.Drawing;
using System.Windows.Forms;
using MHelper.Hardware;

namespace MHelper
{
    public sealed class SettingsForm : Form
    {
        private static readonly Color BgWindow = Color.FromArgb(24, 26, 31);
        private static readonly Color BgCard = Color.FromArgb(34, 38, 46);
        private static readonly Color BgButton = Color.FromArgb(46, 51, 62);
        private static readonly Color BgButtonHover = Color.FromArgb(58, 64, 78);
        private static readonly Color BorderSubtle = Color.FromArgb(56, 62, 74);
        private static readonly Color TextPrimary = Color.FromArgb(242, 244, 248);
        private static readonly Color TextMuted = Color.FromArgb(156, 163, 175);
        private static readonly Color AccentBlue = Color.FromArgb(59, 130, 246);
        private static readonly Color AccentAmber = Color.FromArgb(245, 158, 11);

        private readonly AppSettings _settings;
        private readonly float _dpi;

        private CheckBox _chkTelemetry;
        private CheckBox _chkPerf;
        private CheckBox _chkFans;
        private CheckBox _chkGpuMux;
        private CheckBox _chkBattery;
        private CheckBox _chkKeyboardRgb;

        private CheckBox _chkRyzen;
        private CheckBox _chkWinPower;
        private CheckBox _chkCustomCurves;

        private CheckBox _chkHwSwitches;
        private CheckBox _chkMsiServices;
        private CheckBox _chkHotkeys;

        private Label _lblStatus;

        private int S(int px) { return (int)Math.Round(px * _dpi); }

        public bool SavedChanges { get; private set; }

        public SettingsForm(AppSettings settings)
        {
            _settings = settings;

            AutoScaleMode = AutoScaleMode.None;
            _dpi = UiDpi.GetScale(this);

            Text = "M-Helper — Settings";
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
            ClientSize = new Size(S(468), S(588));

            BuildUi();
            LoadState();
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

            // --- CUSTOM DRAGGABLE DARK HEADER ---
            var hdr = new Panel { Location = new Point(1, 1), Size = new Size(ClientSize.Width - 2, S(42)), BackColor = BgWindow };
            var lblHdr = new Label
            {
                Text = "Settings",
                Font = UiFonts.SubWindowTitle,
                ForeColor = TextPrimary,
                Location = new Point(pad - 1, S(10)),
                AutoSize = true,
                UseMnemonic = false
            };
            var lblHdrSub = new Label
            {
                Text = "Enable or disable modules per category",
                Font = UiFonts.Regular80,
                ForeColor = TextMuted,
                Location = new Point(pad + S(82), S(14)),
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
                Location = new Point(hdr.Width - pad - S(26), S(8)),
                Cursor = Cursors.Hand,
                TabStop = false,
                UseMnemonic = false
            };
            btnClose.FlatAppearance.BorderSize = 0;
            btnClose.FlatAppearance.MouseOverBackColor = BgCard;
            btnClose.Click += delegate { Close(); };

            hdr.MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            lblHdr.MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            lblHdrSub.MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            hdr.Controls.AddRange(new Control[] { lblHdr, lblHdrSub, btnClose });
            Controls.Add(hdr);

            int y = hdr.Bottom + S(4);

            // --- CARD 1: MAIN POPUP CATEGORIES ---
            var cardMain = CreateCard(pad, y, w, S(226), "MAIN TRAY POPUP");
            _chkTelemetry = CreateCheck("Live Header Telemetry (Temps, Fan RPMs, Watts & Health)", cpad, S(30));
            _chkPerf = CreateCheck("Performance Mode (Eco / Balanced / Extreme)", cpad, S(57));
            _chkFans = CreateCheck("Fans & Cooling (Auto / Silent / Cooler Boost)", cpad, S(84));
            _chkGpuMux = CreateCheck("GPU Mode — MUX Switch (MSHybrid / Discrete / Integrated)", cpad, S(111));
            _chkBattery = CreateCheck("Battery Charge Limit (60% / 80% / 100% & Slider)", cpad, S(138));
            _chkKeyboardRgb = CreateCheck("Keyboard RGB Button (USB Mystic Light — Off / Static / Effects)", cpad, S(165));
            _chkHotkeys = CreateCheck("Hotkeys Button (MSI Fn keys — mic, mode key & more)", cpad, S(192));
            cardMain.Controls.AddRange(new Control[] { _chkTelemetry, _chkPerf, _chkFans, _chkGpuMux, _chkBattery, _chkKeyboardRgb, _chkHotkeys });
            Controls.Add(cardMain);
            y += cardMain.Height + S(10);

            // --- CARD 2: FANS + POWER SUB-WINDOW ---
            var cardFp = CreateCard(pad, y, w, S(138), "FANS + POWER SUB-WINDOW");
            _chkRyzen = CreateCheck("CPU Tuning (Ryzen SMU / Intel PL1-PL2 & Temp)", cpad, S(30));
            var lblRyzenNote = new Label
            {
                Text = "Unchecking also turns off CPU tuning auto-apply at startup/wake.",
                Font = UiFonts.Regular80,
                ForeColor = TextMuted,
                Location = new Point(cpad + S(22), S(51)),
                Size = new Size(w - cpad * 2 - S(22), S(17)),
                UseMnemonic = false
            };
            _chkWinPower = CreateCheck("Windows Power Mode & CPU Turbo Boost", cpad, S(75));
            _chkCustomCurves = CreateCheck("Manual Fan Slider (0–150%) & Custom 7-Point Fan Curves", cpad, S(102));
            cardFp.Controls.AddRange(new Control[] { _chkRyzen, lblRyzenNote, _chkWinPower, _chkCustomCurves });
            Controls.Add(cardFp);
            y += cardFp.Height + S(10);

            // --- CARD 3: EXTRA SETTINGS SUB-WINDOW ---
            var cardEx = CreateCard(pad, y, w, S(94), "EXTRA SETTINGS SUB-WINDOW");
            _chkHwSwitches = CreateCheck("EC Hardware Switches (Webcam Power & Fn ↔ Win Swap)", cpad, S(30));
            _chkMsiServices = CreateCheck("MSI Center Background Services (Stop & Disable / Restore)", cpad, S(57));
            cardEx.Controls.AddRange(new Control[] { _chkHwSwitches, _chkMsiServices });
            Controls.Add(cardEx);
            y += cardEx.Height + S(10);

            _lblStatus = new Label
            {
                Text = "Disabled categories are hidden and stop polling.",
                Font = UiFonts.Regular80,
                ForeColor = TextMuted,
                Location = new Point(pad, y),
                Size = new Size(w, S(18)),
                UseMnemonic = false
            };
            Controls.Add(_lblStatus);
            y += S(24);

            // --- FOOTER ACTIONS ---
            var btnEnableAll = CreateButton("Enable All", pad, y, S(94), S(30));
            btnEnableAll.Click += delegate { SetAllChecks(true); };

            var btnDisableAll = CreateButton("Disable All", btnEnableAll.Right + S(6), y, S(94), S(30));
            btnDisableAll.Click += delegate { SetAllChecks(false); };

            var btnCancel = CreateButton("Cancel", ClientSize.Width - pad - S(86), y, S(86), S(30));
            btnCancel.Click += delegate { Close(); };

            var btnSave = CreateButton("Save & Apply", btnCancel.Left - S(8) - S(124), y, S(124), S(30));
            btnSave.BackColor = AccentBlue;
            btnSave.FlatAppearance.BorderColor = AccentBlue;
            btnSave.Click += delegate { SaveAndClose(); };

            Controls.AddRange(new Control[] { btnEnableAll, btnDisableAll, btnSave, btnCancel });
            y += S(42);

            ClientSize = new Size(ClientSize.Width, y);
        }

        private void LoadState()
        {
            UiCategorySettings c = _settings.GetCategories();
            _chkTelemetry.Checked = c.ShowLiveTelemetry;
            _chkPerf.Checked = c.ShowPerformanceModes;
            _chkFans.Checked = c.ShowFansCooling;
            _chkGpuMux.Checked = c.ShowGpuMux;
            _chkBattery.Checked = c.ShowBatteryLimit;
            _chkKeyboardRgb.Checked = c.ShowKeyboardRgb;
            _chkRyzen.Checked = c.ShowRyzenTuning;
            _chkWinPower.Checked = c.ShowWindowsPower;
            _chkCustomCurves.Checked = c.ShowCustomFanCurves;
            _chkHwSwitches.Checked = c.ShowHardwareSwitches;
            _chkMsiServices.Checked = c.ShowMsiServices;
            _chkHotkeys.Checked = c.ShowHotkeys;
        }

        private void SetAllChecks(bool state)
        {
            _chkTelemetry.Checked = state;
            _chkPerf.Checked = state;
            _chkFans.Checked = state;
            _chkGpuMux.Checked = state;
            _chkBattery.Checked = state;
            _chkKeyboardRgb.Checked = state;
            _chkRyzen.Checked = state;
            _chkWinPower.Checked = state;
            _chkCustomCurves.Checked = state;
            _chkHwSwitches.Checked = state;
            _chkMsiServices.Checked = state;
            _chkHotkeys.Checked = state;
        }

        private void SaveAndClose()
        {
            var updated = new UiCategorySettings
            {
                ShowLiveTelemetry = _chkTelemetry.Checked,
                ShowPerformanceModes = _chkPerf.Checked,
                ShowFansCooling = _chkFans.Checked,
                ShowGpuMux = _chkGpuMux.Checked,
                ShowBatteryLimit = _chkBattery.Checked,
                ShowKeyboardRgb = _chkKeyboardRgb.Checked,
                ShowRyzenTuning = _chkRyzen.Checked,
                ShowWindowsPower = _chkWinPower.Checked,
                ShowCustomFanCurves = _chkCustomCurves.Checked,
                ShowHardwareSwitches = _chkHwSwitches.Checked,
                ShowMsiServices = _chkMsiServices.Checked,
                ShowHotkeys = _chkHotkeys.Checked
            };

            _settings.UpdateCategories(updated);
            string err;
            if (!_settings.Save(out err))
            {
                _lblStatus.Text = "Failed to save settings: " + err;
                _lblStatus.ForeColor = AccentAmber;
                return;
            }

            SavedChanges = true;
            Close();
        }

        private CheckBox CreateCheck(string text, int x, int y)
        {
            return new CheckBox
            {
                Text = text,
                ForeColor = TextPrimary,
                Location = new Point(x, y),
                AutoSize = true,
                UseMnemonic = false
            };
        }

        private Panel CreateCard(int x, int y, int w, int h, string heading)
        {
            var p = new Panel { Location = new Point(x, y), Size = new Size(w, h), BackColor = BgCard };
            p.Paint += (s, e) => { using (var pen = new Pen(BorderSubtle, 1)) e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1); };
            p.Controls.Add(new Label
            {
                Text = heading,
                Font = UiFonts.CardHeader,
                ForeColor = TextMuted,
                Location = new Point(S(12), S(9)),
                AutoSize = true,
                UseMnemonic = false
            });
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

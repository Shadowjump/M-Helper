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
        private CheckBox _chkGpuBtn;
        private CheckBox _chkOverlayBtn;

        private Label _lblStatus;

        // Automation card (per-mode settings, battery / plugged-in switching)
        private Panel _cardAuto;
        private Label _lblLang;
        private ComboBox _cmbLang;
        private CheckBox _chkPortable;
        private Label _lblPortable;
        private string _langSetting;

        /// <summary>True when Save changed the UI language (takes effect after a restart).</summary>
        public bool LanguageChanged { get; private set; }
        private CheckBox _chkPerMode;
        private CheckBox _chkAuto;
        private Panel _pnlAuto;
        private CheckBox _chkGame, _chkGameAc;
        private Panel _pnlGame;
        private Label _lblGameProfile;

        /// <summary>Set by MainForm: saves the current settings as the game profile.</summary>
        public Action CaptureGameProfile { get; set; }
        private ComboBox _cmbBatMode, _cmbAcMode, _cmbBatHz, _cmbAcHz;
        private readonly System.Collections.Generic.List<int> _hzValues = new System.Collections.Generic.List<int>();
        private Panel _footer;
        private int _padX, _cardW;
        private static readonly string[] ModeChoices = { L.N("Don't change"), L.N("Eco"), L.N("Balanced"), L.N("Extreme") };

        private int S(int px) { return (int)Math.Round(px * _dpi); }

        public bool SavedChanges { get; private set; }
        /// <summary>Portable mode was switched on or off (the settings file moved).</summary>
        public bool PortableChanged { get; private set; }

        public SettingsForm(AppSettings settings)
        {
            UiFit.Hook(this);
            _settings = settings;

            AutoScaleMode = AutoScaleMode.None;
            _dpi = UiDpi.GetScale(this);

            Text = L.T("M-Helper — Settings");
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            BackColor = BgWindow;
            ForeColor = TextPrimary;
            Font = UiFonts.DialogBody;
            DoubleBuffered = true;
            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                if (e.KeyCode != Keys.Escape) return;
                var cb = ActiveControl as ComboBox;
                if (cb != null && cb.DroppedDown) return;   // Esc only closes the open list
                Close();
            };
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
                Text = L.T("Settings"),
                Font = UiFonts.SubWindowTitle,
                ForeColor = TextPrimary,
                Location = new Point(pad - 1, S(10)),
                AutoSize = true,
                UseMnemonic = false
            };
            var lblHdrSub = new Label
            {
                Text = L.T("Enable or disable modules per category"),
                Font = UiFonts.Regular80,
                ForeColor = TextMuted,
                Location = new Point(pad + S(82), S(14)),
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

            // --- CARD 1: MAIN POPUP CATEGORIES ---
            var cardMain = CreateCard(pad, y, w, S(280), L.T("MAIN TRAY POPUP"));
            _chkTelemetry = CreateCheck(L.T("Live Header Telemetry (Temps, Fan RPMs, Watts & Health)"), cpad, S(30));
            _chkPerf = CreateCheck(L.T("Performance Mode (Eco / Balanced / Extreme)"), cpad, S(57));
            _chkFans = CreateCheck(L.T("Fans & Cooling (Auto / Silent / Cooler Boost)"), cpad, S(84));
            _chkGpuMux = CreateCheck(L.T("GPU Mode — MUX Switch (MSHybrid / Discrete / Integrated)"), cpad, S(111));
            _chkBattery = CreateCheck(L.T("Battery Charge Limit (60% / 80% / 100% & Slider)"), cpad, S(138));
            _chkKeyboardRgb = CreateCheck(L.T("Keyboard RGB Button (USB Mystic Light — Off / Static / Effects)"), cpad, S(165));
            _chkHotkeys = CreateCheck(L.T("Hotkeys Button (MSI Fn keys — mic, mode key & more)"), cpad, S(192));
            _chkGpuBtn = CreateCheck(L.T("GPU Tuning Button (NVIDIA core / memory clock offsets)"), cpad, S(219));
            _chkOverlayBtn = CreateCheck(L.T("Overlay Button (in-game CPU / GPU / FPS stats)"), cpad, S(246));
            cardMain.Controls.AddRange(new Control[] { _chkTelemetry, _chkPerf, _chkFans, _chkGpuMux, _chkBattery, _chkKeyboardRgb, _chkHotkeys, _chkGpuBtn, _chkOverlayBtn });
            Controls.Add(cardMain);
            y += cardMain.Height + S(10);

            // --- CARD 2: FANS + POWER SUB-WINDOW ---
            var cardFp = CreateCard(pad, y, w, S(138), L.T("FANS + POWER SUB-WINDOW"));
            _chkRyzen = CreateCheck(L.T("CPU Tuning (Ryzen SMU / Intel PL1-PL2 & Temp)"), cpad, S(30));
            var lblRyzenNote = new Label
            {
                Text = L.T("Unchecking also turns off CPU tuning auto-apply at startup/wake."),
                Font = UiFonts.Regular80,
                ForeColor = TextMuted,
                Location = new Point(cpad + S(22), S(51)),
                Size = new Size(w - cpad * 2 - S(22), S(17)),
                UseMnemonic = false
            };
            _chkWinPower = CreateCheck(L.T("Windows Power Mode & CPU Turbo Boost"), cpad, S(75));
            _chkCustomCurves = CreateCheck(L.T("Manual Fan Slider (0–150%) & Custom 7-Point Fan Curves"), cpad, S(102));
            cardFp.Controls.AddRange(new Control[] { _chkRyzen, lblRyzenNote, _chkWinPower, _chkCustomCurves });
            Controls.Add(cardFp);
            y += cardFp.Height + S(10);

            // --- CARD 3: EXTRA SETTINGS SUB-WINDOW ---
            var cardEx = CreateCard(pad, y, w, S(94), L.T("EXTRA SETTINGS SUB-WINDOW"));
            _chkHwSwitches = CreateCheck(L.T("EC Hardware Switches (Webcam Power & Fn ↔ Win Swap)"), cpad, S(30));
            _chkMsiServices = CreateCheck(L.T("MSI Center Background Services (Stop & Disable / Restore)"), cpad, S(57));
            cardEx.Controls.AddRange(new Control[] { _chkHwSwitches, _chkMsiServices });
            Controls.Add(cardEx);
            y += cardEx.Height + S(10);

            // --- CARD 4: AUTOMATION ---
            _padX = pad; _cardW = w;
            _cardAuto = CreateCard(pad, y, w, S(94), L.T("AUTOMATION"));
            _chkPerMode = CreateCheck(L.T("Separate fan curve & CPU limits for each performance mode"), cpad, S(30));
            _chkAuto = CreateCheck(L.T("Switch automatically on battery / plugged in"), cpad, S(57));
            _chkAuto.CheckedChanged += delegate { Relayout(); };
            _pnlAuto = new Panel { Location = new Point(cpad + S(22), S(84)), Size = new Size(w - cpad * 2 - S(22), S(66)), BackColor = BgCard };
            BuildAutoRows();
            _chkGame = CreateCheck(L.T("Game mode: use my game settings while a game runs"), cpad, S(84));
            _chkGame.CheckedChanged += delegate { Relayout(); };
            _pnlGame = new Panel { Location = new Point(cpad + S(22), S(111)), Size = new Size(w - cpad * 2 - S(22), S(62)), BackColor = BgCard };
            BuildGameRows();
            _cardAuto.Controls.AddRange(new Control[] { _chkPerMode, _chkAuto, _pnlAuto, _chkGame, _pnlGame });
            Controls.Add(_cardAuto);
            y += _cardAuto.Height + S(10);

            // --- LANGUAGE ---
            _lblLang = new Label
            {
                Text = L.T("Language"),
                ForeColor = TextMuted,
                Font = UiFonts.Regular83,
                Location = new Point(pad, y + S(5)),
                AutoSize = true,
                UseMnemonic = false
            };
            var langNames = new System.Collections.Generic.List<string> { L.T("Automatic (Windows language)") };
            foreach (string[] l in L.Languages) langNames.Add(l[1]);
            _cmbLang = CreateCombo(langNames.ToArray(), pad + S(110), y, S(230));
            Controls.Add(_lblLang);
            Controls.Add(_cmbLang);
            y += S(34);

            // --- PORTABLE MODE (issue #16): settings in m-helper.ini next to M-Helper.exe ---
            _chkPortable = CreateCheck(L.T("Portable mode (settings next to M-Helper.exe)"), pad, y);
            _chkPortable.Checked = _settings.IsPortable;
            _chkPortable.Enabled = !AppSettings.RunsFromProtectedDir;
            Controls.Add(_chkPortable);
            y += S(24);
            _lblPortable = new Label
            {
                Text = AppSettings.RunsFromProtectedDir
                    ? L.T("M-Helper runs from Program Files: its settings already sit next to it.")
                    : L.T("Run on startup is not available in portable mode: it starts the protected copy in Program Files, which keeps its own settings."),
                Font = UiFonts.Regular80,
                ForeColor = TextMuted,
                Location = new Point(pad + S(20), y),
                Size = new Size(w - S(20), S(30)),
                UseMnemonic = false
            };
            // As tall as the text needs: a longer translation or another font size can wrap to a third line.
            int portableH = TextRenderer.MeasureText(_lblPortable.Text, _lblPortable.Font, new Size(_lblPortable.Width, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + S(2);
            _lblPortable.Height = Math.Max(S(30), portableH);
            Controls.Add(_lblPortable);
            y += _lblPortable.Height + S(6);

            _lblStatus = new Label
            {
                Text = L.T("Disabled categories are hidden and stop polling."),
                Font = UiFonts.Regular80,
                ForeColor = TextMuted,
                Location = new Point(pad, y),
                Size = new Size(w, S(18)), AutoEllipsis = true,
                UseMnemonic = false
            };
            Controls.Add(_lblStatus);
            y += S(24);

            // --- FOOTER ACTIONS (own panel: stays visible when the window has to scroll, see UiScroll) ---
            _footer = new Panel { Location = new Point(1, y), Size = new Size(ClientSize.Width - 2, S(41)), BackColor = BgWindow };
            var btnEnableAll = CreateButton(L.T("Enable All"), pad - 1, 0, S(94), S(30));
            btnEnableAll.Click += delegate { SetAllChecks(true); };

            var btnDisableAll = CreateButton(L.T("Disable All"), btnEnableAll.Right + S(6), 0, S(94), S(30));
            btnDisableAll.Click += delegate { SetAllChecks(false); };

            var btnCancel = CreateButton(L.T("Cancel"), _footer.Width + 1 - pad - S(86), 0, S(86), S(30));
            btnCancel.Click += delegate { Close(); };

            var btnSave = CreateButton(L.T("Save & Apply"), btnCancel.Left - S(8) - S(124), 0, S(124), S(30));
            btnSave.BackColor = AccentBlue;
            btnSave.FlatAppearance.BorderColor = AccentBlue;
            btnSave.Click += delegate { SaveAndClose(); };

            _footer.Controls.AddRange(new Control[] { btnEnableAll, btnDisableAll, btnSave, btnCancel });
            Controls.Add(_footer);

            UiScroll.SetHeight(this, y, _footer);
        }

        private void BuildAutoRows()
        {
            _hzValues.Clear();
            _hzValues.Add(0); _hzValues.Add(-1); _hzValues.Add(-2);
            var hzNames = new System.Collections.Generic.List<string> { L.T("Screen: don't change"), L.T("Screen: lowest Hz"), L.T("Screen: highest Hz") };
            try
            {
                foreach (int hz in DisplayRefresh.AvailableHz(DisplayRefresh.InternalDisplayName()))
                {
                    _hzValues.Add(hz);
                    hzNames.Add(L.F("Screen: {0} Hz", hz));
                }
            }
            catch { }

            int lblW = S(78), gap = S(6);
            int cw = (_pnlAuto.Width - lblW - gap) / 2 - gap;
            for (int row = 0; row < 2; row++)
            {
                int ry = row * S(32);
                _pnlAuto.Controls.Add(new Label
                {
                    Text = row == 0 ? L.T("On battery") : L.T("Plugged in"),
                    ForeColor = TextMuted,
                    Font = UiFonts.Regular83,
                    Location = new Point(0, ry + S(5)),
                    AutoSize = true,
                    UseMnemonic = false
                });
                ComboBox mode = CreateCombo(Array.ConvertAll(ModeChoices, new Converter<string, string>(L.T)), lblW, ry, cw);
                ComboBox hzBox = CreateCombo(hzNames.ToArray(), lblW + cw + gap, ry, cw);
                _pnlAuto.Controls.Add(mode);
                _pnlAuto.Controls.Add(hzBox);
                if (row == 0) { _cmbBatMode = mode; _cmbBatHz = hzBox; } else { _cmbAcMode = mode; _cmbAcHz = hzBox; }
            }
        }

        private void BuildGameRows()
        {
            _lblGameProfile = new Label
            {
                ForeColor = TextMuted,
                Font = UiFonts.Regular80,
                Location = new Point(0, 0),
                Size = new Size(_pnlGame.Width, S(18)),
                AutoEllipsis = true,
                UseMnemonic = false
            };
            var btnUse = CreateButton(L.T("Use my current settings"), 0, S(24), S(170), S(28));
            btnUse.Click += delegate
            {
                if (CaptureGameProfile != null) CaptureGameProfile();
                _lblGameProfile.Text = L.F("Saved: {0}", MainForm.DescribeGameProfile(_settings));
                _lblGameProfile.ForeColor = TextPrimary;
            };
            var btnGames = CreateButton(L.T("Games…"), btnUse.Right + S(6), S(24), S(76), S(28));
            btnGames.Click += delegate { using (var f = new GamesForm(_settings)) f.ShowDialog(this); };
            _chkGameAc = CreateCheck(L.T("Only plugged in"), btnGames.Right + S(10), S(29));
            _pnlGame.Controls.AddRange(new Control[] { _lblGameProfile, btnUse, btnGames, _chkGameAc });
            var tip = new ToolTip();
            Disposed += delegate { tip.Dispose(); };
            tip.SetToolTip(btnUse, L.T("Set things up the way you like to play (mode, fans, undervolt, CPU limits), then click this."));
            tip.SetToolTip(btnGames, L.T("See which programs were detected as games, or add one yourself."));
        }

        private ComboBox CreateCombo(string[] items, int x, int y, int w)
        {
            var c = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.Flat,
                BackColor = BgButton,
                ForeColor = TextPrimary,
                Location = new Point(x, y),
                Width = w
            };
            c.Items.AddRange(items);
            c.SelectedIndex = 0;
            UiScroll.KeepWheelOff(c);
            // Owner-drawn so the closed box and the list stay dark.
            c.DrawMode = DrawMode.OwnerDrawFixed;
            c.DrawItem += (s, e) =>
            {
                if (e.Index < 0) return;
                bool sel = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
                using (var b = new SolidBrush(sel ? AccentBlue : BgButton)) e.Graphics.FillRectangle(b, e.Bounds);
                TextRenderer.DrawText(e.Graphics, c.Items[e.Index].ToString(), c.Font, e.Bounds, TextPrimary,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            };
            return c;
        }

        // Shows the battery / plugged-in rows only while automatic switching is ticked.
        private void Relayout()
        {
            if (_cardAuto == null || _footer == null) return;
            _pnlAuto.Visible = _chkAuto.Checked;
            int gy = _chkAuto.Checked ? S(84) + _pnlAuto.Height + S(4) : S(84);
            _chkGame.Top = gy;
            _pnlGame.Top = gy + S(27);
            _pnlGame.Visible = _chkGame.Checked;
            _cardAuto.Height = gy + S(37) + (_chkGame.Checked ? _pnlGame.Height + S(4) : 0);
            int y = _cardAuto.Bottom + S(10);
            _lblLang.Top = y + S(5);
            _cmbLang.Top = y;
            y += S(34);
            _chkPortable.Top = y;
            y += S(24);
            _lblPortable.Top = y;
            y += _lblPortable.Height + S(6);
            _lblStatus.Top = y;
            y += S(24);
            UiScroll.SetHeight(this, y, _footer);
            _cardAuto.Invalidate();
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

            _chkGpuBtn.Checked = _settings.GetExtraBool(MainForm.KeyCatGpu, true);
            _chkOverlayBtn.Checked = _settings.GetExtraBool(MainForm.KeyCatOverlay, true);
            _chkPerMode.Checked = _settings.PerModeEnabled;
            _chkAuto.Checked = _settings.GetExtraBool(MainForm.KeyAutoEnabled, false);
            SelectMode(_cmbBatMode, _settings.GetExtra(MainForm.KeyAutoBatMode, "None"));
            SelectMode(_cmbAcMode, _settings.GetExtra(MainForm.KeyAutoAcMode, "None"));
            SelectHz(_cmbBatHz, _settings.GetExtraInt(MainForm.KeyAutoBatHz, 0));
            SelectHz(_cmbAcHz, _settings.GetExtraInt(MainForm.KeyAutoAcHz, 0));
            _chkGame.Checked = _settings.GetExtraBool(GameWatcher.KeyEnabled, false);
            _chkGameAc.Checked = _settings.GetExtraBool(GameWatcher.KeyOnlyAc, true);
            _lblGameProfile.Text = MainForm.DescribeGameProfile(_settings);
            _langSetting = _settings.GetExtra(L.SettingKey, L.Auto);
            _cmbLang.SelectedIndex = 0;
            for (int i = 0; i < L.Languages.Length; i++)
                if (string.Equals(L.Languages[i][0], _langSetting, StringComparison.OrdinalIgnoreCase)) _cmbLang.SelectedIndex = i + 1;
            Relayout();
        }

        private static void SelectMode(ComboBox c, string mode)
        {
            int i = Array.IndexOf(ModeChoices, mode);
            c.SelectedIndex = i > 0 ? i : 0;
        }

        private void SelectHz(ComboBox c, int hz)
        {
            int i = _hzValues.IndexOf(hz);
            if (i < 0 && hz > 0)
            {
                // Saved rate this screen doesn't list now (lid closed, other screen): keep it as its own entry, else Save writes 0.
                _hzValues.Add(hz);
                string name = L.F("Screen: {0} Hz", hz);
                _cmbBatHz.Items.Add(name);
                _cmbAcHz.Items.Add(name);
                i = _hzValues.Count - 1;
            }
            c.SelectedIndex = i >= 0 ? i : 0;
        }

        private static string ModeValue(ComboBox c)
        {
            return c.SelectedIndex > 0 ? ModeChoices[c.SelectedIndex] : "None";
        }

        private int HzValue(ComboBox c)
        {
            return c.SelectedIndex >= 0 && c.SelectedIndex < _hzValues.Count ? _hzValues[c.SelectedIndex] : 0;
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
            _chkGpuBtn.Checked = state;
            _chkOverlayBtn.Checked = state;
        }

        private void SaveAndClose()
        {
            bool portable = _chkPortable.Enabled && _chkPortable.Checked;
            bool portableChanging = portable != _settings.IsPortable;
            bool stopTask = false;
            // Asked before anything changes: No leaves the settings as they were.
            if (portableChanging && portable && StartupTask.IsEnabled())
            {
                if (MessageBox.Show(this,
                        L.T("Run on startup starts the protected copy in Program Files, which can't use settings kept next to M-Helper.exe.\n\nTurn Run on startup off and use portable mode?"),
                        L.T("Portable mode"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                {
                    _chkPortable.Checked = false;
                    return;
                }
                stopTask = true;
            }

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

            Action undo = _settings.RememberForUndo(MainForm.KeyCatGpu, MainForm.KeyCatOverlay, AppSettings.KeyPerMode,
                MainForm.KeyAutoEnabled, MainForm.KeyAutoBatMode, MainForm.KeyAutoAcMode, MainForm.KeyAutoBatHz, MainForm.KeyAutoAcHz,
                GameWatcher.KeyEnabled, GameWatcher.KeyOnlyAc, L.SettingKey);
            _settings.UpdateCategories(updated);
            _settings.SetExtra(MainForm.KeyCatGpu, _chkGpuBtn.Checked);
            _settings.SetExtra(MainForm.KeyCatOverlay, _chkOverlayBtn.Checked);
            _settings.PerModeEnabled = _chkPerMode.Checked;
            _settings.SetExtra(MainForm.KeyAutoEnabled, _chkAuto.Checked);
            _settings.SetExtra(MainForm.KeyAutoBatMode, ModeValue(_cmbBatMode));
            _settings.SetExtra(MainForm.KeyAutoAcMode, ModeValue(_cmbAcMode));
            _settings.SetExtra(MainForm.KeyAutoBatHz, HzValue(_cmbBatHz));
            _settings.SetExtra(MainForm.KeyAutoAcHz, HzValue(_cmbAcHz));
            _settings.SetExtra(GameWatcher.KeyEnabled, _chkGame.Checked);
            _settings.SetExtra(GameWatcher.KeyOnlyAc, _chkGameAc.Checked);
            string lang = _cmbLang.SelectedIndex > 0 ? L.Languages[_cmbLang.SelectedIndex - 1][0] : L.Auto;
            if (!string.Equals(lang, _langSetting ?? L.Auto, StringComparison.OrdinalIgnoreCase))
            {
                _settings.SetExtra(L.SettingKey, lang);
                LanguageChanged = L.Resolve(lang) != L.Current;
            }
            string err;
            if (portableChanging)
            {
                // Writes every setting (the ones above too) to the new file. First, so a folder that can't take the
                // file leaves Run on startup as it was.
                if (!_settings.SetPortable(portable, out err))
                {
                    undo();   // not saved: not in use either
                    LanguageChanged = false;
                    _lblStatus.Text = L.F("Failed to save settings: {0}", err);
                    _lblStatus.ForeColor = AccentAmber;
                    return;
                }
                if (stopTask)
                {
                    string taskErr = StartupTask.SetEnabled(false, null);
                    if (taskErr != null)
                    {
                        // The task would start the Program Files copy without these settings: back to non-portable.
                        string undoErr;
                        undo();
                        LanguageChanged = false;
                        _settings.SetPortable(false, out undoErr);
                        _lblStatus.Text = L.F("Startup task error: {0}", taskErr);
                        _lblStatus.ForeColor = AccentAmber;
                        return;
                    }
                }
                PortableChanged = true;
            }
            else if (!_settings.Save(out err))
            {
                undo();
                LanguageChanged = false;
                _lblStatus.Text = L.F("Failed to save settings: {0}", err);
                _lblStatus.ForeColor = AccentAmber;
                return;
            }

            SavedChanges = true;
            Close();
        }

        private CheckBox CreateCheck(string text, int x, int y)
        {
            return new DarkCheckBox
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

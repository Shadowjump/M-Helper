using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Threading;
using System.Windows.Forms;
using MHelper.Hardware;

namespace MHelper
{
    public sealed class ExtraForm : Form
    {
        private static readonly Color BgWindow = Color.FromArgb(24, 26, 31);
        private static readonly Color BgCard = Color.FromArgb(34, 38, 46);
        private static readonly Color BgButton = Color.FromArgb(46, 51, 62);
        private static readonly Color BgButtonHover = Color.FromArgb(58, 64, 78);
        private static readonly Color BorderSubtle = Color.FromArgb(56, 62, 74);
        private static readonly Color TextPrimary = Color.FromArgb(242, 244, 248);
        private static readonly Color TextMuted = Color.FromArgb(156, 163, 175);
        private static readonly Color AccentRed = Color.FromArgb(225, 29, 72);
        private static readonly Color AccentGreen = Color.FromArgb(16, 185, 129);
        private static readonly Color AccentAmber = Color.FromArgb(245, 158, 11);

        private readonly MsiAcpi _acpi;
        private readonly AppSettings _settings;
        private readonly UiCategorySettings _cats;
        private readonly float _dpi;
        private CheckBox _chkWebcam;
        private CheckBox _chkFnWinSwap;
        private CheckBox _chkWinKey, _chkWinHotkey;
        private Button _btnWinHotkey;
        private bool _recording;
        private readonly Func<bool, string> _applyWinKey;   // argument: hold the hotkey back while recording; returns an error or null
        private Label _lblMsiSvc;
        private Button _btnStopSvc;
        private Button _btnStartSvc;
        private Label _lblStatus;
        private CheckBox _chkPixelShift;
        private CheckBox _chkShiftScreen;
        private ComboBox _cmbShiftMin;
        private Button _btnShiftTest;
        private bool _loading;
        private bool _busyServices;
        private int _refreshInFlight;
        private bool _refreshAgain;

        private int S(int px) { return (int)Math.Round(px * _dpi); }

        // Some laptops go back to the firmware's own choice at every boot: MainForm re-applies this one.
        private void SaveFnWinSwap(bool swapped)
        {
            _settings.SetExtra(AppSettings.KeyFnWinSwap, swapped);
            string ignoreErr;
            _settings.Save(out ignoreErr);
        }

        public ExtraForm(MsiAcpi acpi, AppSettings settings, Func<bool, string> applyWinKey)
        {
            _applyWinKey = applyWinKey;
            UiFit.Hook(this);
            _acpi = acpi;
            _settings = settings;
            _cats = settings.GetCategories();

            AutoScaleMode = AutoScaleMode.None;
            _dpi = UiDpi.GetScale(this);

            Text = L.T("M-Helper — Extra Settings");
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
                if (e.KeyCode != Keys.Escape || _busyServices) return;
                var cb = ActiveControl as ComboBox;
                if (cb != null && cb.DroppedDown) return;   // Esc only closes the open list
                Close();
            };
            ClientSize = new Size(S(436), S(320));

            BuildUi();
            Shown += delegate { RefreshStateAsync(); };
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

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_busyServices && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                return;
            }
            base.OnFormClosing(e);
        }

        private void BuildUi()
        {
            int pad = S(14);
            int cpad = S(12);
            int w = ClientSize.Width - pad * 2;

            // --- CUSTOM DRAGGABLE DARK HEADER ---
            var hdr = new Panel { Location = new Point(1, 1), Size = new Size(ClientSize.Width - 2, S(40)), BackColor = BgWindow };
            var lblHdr = new Label
            {
                Text = L.T("Extra Settings"),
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
                Location = new Point(hdr.Width - pad - S(26), S(7)),
                Cursor = Cursors.Hand,
                TabStop = false,
                UseMnemonic = false
            };
            btnClose.FlatAppearance.BorderSize = 0;
            btnClose.FlatAppearance.MouseOverBackColor = BgCard;
            btnClose.Click += delegate { if (!_busyServices) Close(); };

            hdr.MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            lblHdr.MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            hdr.Controls.AddRange(new Control[] { lblHdr, btnClose });
            Controls.Add(hdr);

            int y = hdr.Bottom + S(4);

            // --- CARD 1: VERIFIED EC HARDWARE SWITCHES ---
            if (_cats.ShowHardwareSwitches)
            {
                var cardHw = CreateCard(pad, y, w, S(196), L.T("HARDWARE SWITCHES"));
                _chkWebcam = new DarkCheckBox
                {
                    Text = L.T("Webcam Hardware Power"),
                    ForeColor = TextPrimary,
                    Location = new Point(cpad, S(32)),
                    AutoSize = true,
                    UseMnemonic = false,
                    Enabled = false
                };
                _chkWebcam.CheckedChanged += delegate
                {
                    if (_loading || _acpi == null || !_acpi.CanWrite) return;
                    bool ok = _acpi.SetWebcamEnabled(_chkWebcam.Checked);
                    SetStatus(ok ? (_chkWebcam.Checked ? L.T("Webcam hardware switch ON.") : L.T("Webcam hardware switch OFF.")) : L.T("Failed to toggle webcam switch."), !ok);
                    RefreshStateAsync();
                };

                _chkFnWinSwap = new DarkCheckBox
                {
                    Text = L.T("Swap Fn ↔ Windows Key"),
                    ForeColor = TextPrimary,
                    Location = new Point(cpad, S(60)),
                    AutoSize = true,
                    UseMnemonic = false,
                    Enabled = false
                };
                _chkFnWinSwap.CheckedChanged += delegate
                {
                    if (_loading || _acpi == null || !_acpi.CanWrite) return;
                    bool ok = _acpi.SetFnWinSwap(_chkFnWinSwap.Checked);
                    if (ok) SaveFnWinSwap(_chkFnWinSwap.Checked);
                    SetStatus(ok ? (_chkFnWinSwap.Checked ? L.T("Fn ↔ Windows key swap ON.") : L.T("Fn ↔ Windows key swap OFF.")) : L.T("Failed to toggle Fn/Win swap."), !ok);
                    RefreshStateAsync();
                };

                // Not an EC switch: M-Helper's key listener does it, so it works on every laptop.
                _chkWinKey = new DarkCheckBox
                {
                    Text = L.T("Disable Windows Key"),
                    ForeColor = TextPrimary,
                    Location = new Point(cpad, S(88)),
                    AutoSize = true,
                    UseMnemonic = false,
                    Checked = _settings.GetExtraBool(AppSettings.KeyWinKeyOff, false)
                };
                _chkWinKey.CheckedChanged += delegate
                {
                    if (_loading) return;
                    _settings.SetExtra(AppSettings.KeyWinKeyOff, _chkWinKey.Checked);
                    SaveWinKey(_chkWinKey.Checked ? L.T("Windows key OFF.") : L.T("Windows key ON."));
                };
                int hkMods, hkVk;
                _chkWinHotkey = new DarkCheckBox
                {
                    Text = L.T("Switch it with a hotkey"),
                    ForeColor = TextPrimary,
                    Location = new Point(cpad, S(116)),
                    AutoSize = true,
                    UseMnemonic = false,
                    Checked = _settings.GetWinKeyHotkey(out hkMods, out hkVk)
                };
                _chkWinHotkey.CheckedChanged += delegate
                {
                    if (_loading) return;
                    _settings.SetExtra(AppSettings.KeyWinKeyHotkey, _chkWinHotkey.Checked);
                    SaveWinKey(_chkWinHotkey.Checked ? L.T("Hotkey on.") : L.T("Hotkey off."));
                };
                _btnWinHotkey = CreateButton(OvlConfig.HotkeyText(hkMods, hkVk), cpad + S(212), S(112), w - cpad * 2 - S(212), S(28));
                _btnWinHotkey.Click += delegate { StartRecording(); };
                var lblWinNote = new Label
                {
                    Text = L.T("Shortcuts like Win + D stop too. Only while M-Helper runs."),
                    Font = UiFonts.Regular80,
                    ForeColor = TextMuted,
                    Location = new Point(cpad, S(146)),
                    Size = new Size(w - cpad * 2, S(18)),
                    UseMnemonic = false
                };

                var lblKbdNote = new Label
                {
                    Text = L.T("Keyboard RGB is on the main popup (Fn+F8 also works)."),
                    Font = UiFonts.Regular80,
                    ForeColor = TextMuted,
                    Location = new Point(cpad, S(169)),
                    Size = new Size(w - cpad * 2, S(18)),
                    UseMnemonic = false
                };

                cardHw.Controls.AddRange(new Control[] { _chkWebcam, _chkFnWinSwap, _chkWinKey, _chkWinHotkey, _btnWinHotkey, lblWinNote, lblKbdNote });
                Controls.Add(cardHw);
                y += cardHw.Height + S(10);
            }

            // --- CARD 2: MSI BACKGROUND SERVICES ---
            if (_cats.ShowMsiServices)
            {
                var cardSvc = CreateCard(pad, y, w, S(102), L.T("MSI CENTER BACKGROUND SERVICES"));
                _lblMsiSvc = new Label
                {
                    Text = L.T("Checking MSI services..."),
                    ForeColor = TextMuted,
                    Font = UiFonts.Regular85,
                    Location = new Point(cpad, S(30)),
                    Size = new Size(w - cpad * 2, S(18)),
                    UseMnemonic = false
                };
                int bw2 = (w - cpad * 2 - S(8)) / 2;
                _btnStopSvc = CreateButton(L.T("Stop & Disable MSI"), cpad, S(56), bw2, S(30));
                _btnStopSvc.BackColor = AccentRed;
                _btnStopSvc.FlatAppearance.BorderColor = AccentRed;
                _btnStopSvc.Click += delegate { RunServiceAction(true); };

                _btnStartSvc = CreateButton(L.T("Restore MSI Services"), cpad + bw2 + S(8), S(56), bw2, S(30));
                _btnStartSvc.Click += delegate { RunServiceAction(false); };

                cardSvc.Controls.AddRange(new Control[] { _lblMsiSvc, _btnStopSvc, _btnStartSvc });
                Controls.Add(cardSvc);
                y += cardSvc.Height + S(10);
            }

            // --- CARD 3: OLED CARE (plain Windows calls, so it needs no MSI firmware) ---
            // Only for an OLED screen (MSI's panel list or the EDID), or when pixel shift is already on.
            if (_settings.GetExtraBool(OledCare.KeyEnabled, false) || OledCare.ShowCard(_settings))
            {
                var cardOled = CreateCard(pad, y, w, S(196), L.T("OLED CARE"));
                int idleMin = Math.Max(1, Math.Min(60, _settings.GetExtraInt(OledCare.KeyIdleMinutes, OledCare.DefaultIdleMinutes)));
                _chkPixelShift = new DarkCheckBox
                {
                    Text = L.T("Pixel shift after"),
                    Font = Font,   // set now: PreferredSize below places the drop-down
                    ForeColor = TextPrimary,
                    Location = new Point(cpad, S(32)),
                    AutoSize = true,
                    UseMnemonic = false,
                    Checked = _settings.GetExtraBool(OledCare.KeyEnabled, false)
                };
                // Idle minutes: MSI Center S has the same setting (default 3).
                var mins = new List<int> { 1, 2, 3, 5, 10, 15, 30, 60 };
                if (!mins.Contains(idleMin)) { mins.Add(idleMin); mins.Sort(); }
                _cmbShiftMin = new ComboBox
                {
                    DropDownStyle = ComboBoxStyle.DropDownList,
                    FlatStyle = FlatStyle.Flat,
                    BackColor = BgButton,
                    ForeColor = TextPrimary,
                    Location = new Point(cpad + _chkPixelShift.PreferredSize.Width + S(4), S(29)),
                    Width = S(52),
                    Font = Font,
                    DrawMode = DrawMode.OwnerDrawFixed
                };
                foreach (int m in mins) _cmbShiftMin.Items.Add(m.ToString(CultureInfo.InvariantCulture));
                _cmbShiftMin.SelectedIndex = mins.IndexOf(idleMin);
                UiScroll.KeepWheelOff(_cmbShiftMin);
                _cmbShiftMin.DrawItem += (s, e) =>
                {
                    if (e.Index < 0) return;
                    bool sel = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
                    using (var b = new SolidBrush(sel ? BgButtonHover : BgButton)) e.Graphics.FillRectangle(b, e.Bounds);
                    TextRenderer.DrawText(e.Graphics, _cmbShiftMin.Items[e.Index].ToString(), _cmbShiftMin.Font, e.Bounds, TextPrimary,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                };
                _cmbShiftMin.SelectedIndexChanged += delegate
                {
                    int m = mins[_cmbShiftMin.SelectedIndex];
                    if (m == _settings.GetExtraInt(OledCare.KeyIdleMinutes, OledCare.DefaultIdleMinutes)) return;
                    _settings.SetExtra(OledCare.KeyIdleMinutes, m);
                    string err;
                    bool saved = _settings.Save(out err);
                    OledCare.Shared.Update(_settings);
                    SetStatus(!saved ? L.T("Could not save the setting.") : L.F("Pixel shift starts after {0} minutes idle.", m), !saved);
                };
                var lblShiftMin = new Label
                {
                    Text = L.T("minutes idle"),
                    Font = Font,
                    ForeColor = TextPrimary,
                    Location = new Point(_cmbShiftMin.Right + S(6), S(33)),
                    AutoSize = true,
                    UseMnemonic = false
                };
                _chkPixelShift.CheckedChanged += delegate
                {
                    _settings.SetExtra(OledCare.KeyEnabled, _chkPixelShift.Checked);
                    string err;
                    bool saved = _settings.Save(out err);
                    OledCare.Shared.Update(_settings);
                    SetStatus(!saved ? L.T("Could not save the setting.") : (_chkPixelShift.Checked ? L.T("Pixel shift ON.") : L.T("Pixel shift OFF.")), !saved);
                };
                var lblOledNote = new Label
                {
                    Text = L.T("While you are away, every window moves by 1 pixel every few seconds and goes back when you return."),
                    Font = UiFonts.Regular80,
                    ForeColor = TextMuted,
                    Location = new Point(cpad, S(56)),
                    Size = new Size(w - cpad * 2, S(32)),
                    UseMnemonic = false
                };
                _chkShiftScreen = new DarkCheckBox
                {
                    Text = L.T("Move the whole screen, taskbar too (experimental)"),
                    ForeColor = TextPrimary,
                    Location = new Point(cpad, S(92)),
                    AutoSize = true,
                    UseMnemonic = false,
                    Checked = _settings.GetExtraBool(OledCare.KeyWholeScreen, false)
                };
                _chkShiftScreen.CheckedChanged += delegate
                {
                    if (OledCare.Shared.TestRunning) return;
                    _settings.SetExtra(OledCare.KeyWholeScreen, _chkShiftScreen.Checked);
                    string err;
                    bool saved = _settings.Save(out err);
                    OledCare.Shared.Update(_settings);
                    SetStatus(!saved ? L.T("Could not save the setting.") : (_chkShiftScreen.Checked ? L.T("Pixel shift moves the whole screen.") : L.T("Pixel shift moves the windows.")), !saved);
                };
                var lblScreenNote = new Label
                {
                    Text = L.T("Uses the Windows magnifier at about 0.2 % zoom, so the picture can look slightly softer while it is shifted."),
                    Font = UiFonts.Regular80,
                    ForeColor = TextMuted,
                    Location = new Point(cpad, S(116)),
                    Size = new Size(w - cpad * 2, S(32)),
                    UseMnemonic = false
                };
                _btnShiftTest = CreateButton(L.T("Test now (20 seconds)"), cpad, S(156), w - cpad * 2, S(28));
                _btnShiftTest.Click += delegate
                {
                    if (OledCare.Shared.TestRunning) return;
                    _btnShiftTest.Enabled = false;
                    _chkShiftScreen.Enabled = false;
                    SetStatus(_chkShiftScreen.Checked ? L.T("Testing: watch the whole screen move for 20 seconds...") : L.T("Testing: watch the windows move for 20 seconds..."), false);
                    OledCare.Shared.Update(_settings);
                    OledCare.Shared.RunTest(msg =>
                    {
                        if (IsDisposed || _btnShiftTest == null) return;
                        _btnShiftTest.Enabled = true;
                        _chkShiftScreen.Enabled = true;
                        SetStatus(msg, false);
                    });
                };
                cardOled.Controls.AddRange(new Control[] { _chkPixelShift, _cmbShiftMin, lblShiftMin, lblOledNote, _chkShiftScreen, lblScreenNote, _btnShiftTest });
                if (OledCare.Shared.TestRunning)
                {
                    // Reopened while a test from before is still running: same state as during our own test.
                    _btnShiftTest.Enabled = false;
                    _chkShiftScreen.Enabled = false;
                    var wait = new System.Windows.Forms.Timer { Interval = 500 };
                    wait.Tick += delegate
                    {
                        if (IsDisposed || OledCare.Shared.TestRunning) return;
                        wait.Stop();
                        _btnShiftTest.Enabled = true;
                        _chkShiftScreen.Enabled = true;
                    };
                    Disposed += delegate { wait.Stop(); wait.Dispose(); };
                    wait.Start();
                }
                Controls.Add(cardOled);
                y += cardOled.Height + S(10);
            }

            _lblStatus = new Label
            {
                Text = "",
                ForeColor = TextMuted,
                Font = UiFonts.Regular82,
                Location = new Point(pad, y),
                Size = new Size(w, S(20)), AutoEllipsis = true,
                UseMnemonic = false
            };
            Controls.Add(_lblStatus);
            y += S(28);

            UiScroll.SetHeight(this, y, null);
        }

        // ---- Windows key hotkey: click the button, press the combination (Esc cancels); same rules as the overlay's ----

        /// <summary>The hotkey switched the Windows key while this window is open.</summary>
        internal void ShowWinKeyState()
        {
            if (_chkWinKey == null) return;
            _loading = true;
            _chkWinKey.Checked = _settings.GetExtraBool(AppSettings.KeyWinKeyOff, false);
            _loading = false;
            SetStatus(_chkWinKey.Checked ? L.T("Windows key OFF.") : L.T("Windows key ON."), false);
        }

        private void SaveWinKey(string okText)
        {
            EndRecording();
            string err;
            bool saved = _settings.Save(out err);
            string problem = _applyWinKey == null ? null : _applyWinKey(false);
            SetStatus(problem ?? (saved ? okText : L.T("Could not save the setting.")), problem != null || !saved);
        }

        private void StartRecording()
        {
            if (_recording) return;
            _recording = true;
            if (_applyWinKey != null) _applyWinKey(true);
            _btnWinHotkey.Text = L.T("Press keys...  (Esc = cancel)");
            _btnWinHotkey.ForeColor = AccentAmber;
            SetStatus(L.T("Press the key combination you want, e.g. Ctrl+Alt+O or F10."), false);
        }

        private void EndRecording()
        {
            _recording = false;
            int mods, vk;
            _settings.GetWinKeyHotkey(out mods, out vk);
            _btnWinHotkey.Text = OvlConfig.HotkeyText(mods, vk);
            _btnWinHotkey.ForeColor = TextPrimary;
        }

        private bool OverlayUses(int mods, int vk)
        {
            foreach (bool desk in new[] { false, true })
            {
                OvlConfig c = OvlConfig.Read(_settings, desk);
                if (c.Enabled && c.Hotkey && c.HotkeyMods == mods && c.HotkeyVk == vk) return true;
            }
            return false;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (!_recording) return base.ProcessCmdKey(ref msg, keyData);
            Keys key = keyData & Keys.KeyCode, mods = keyData & Keys.Modifiers;
            if (key == Keys.ShiftKey || key == Keys.ControlKey || key == Keys.Menu || key == Keys.LWin || key == Keys.RWin || key == Keys.None)
                return true;   // wait for the real key
            if (key == Keys.Escape && mods == Keys.None)
            {
                EndRecording();
                string problem = _applyWinKey == null ? null : _applyWinKey(false);
                SetStatus(problem ?? "", problem != null);
                return true;
            }
            if (!(key >= Keys.F1 && key <= Keys.F24) && (mods & (Keys.Control | Keys.Alt)) == Keys.None)
            {
                SetStatus(L.T("Add Ctrl or Alt (only F-keys work alone or with Shift)."), true);
                return true;
            }
            int m = ((mods & Keys.Alt) != 0 ? 1 : 0) | ((mods & Keys.Control) != 0 ? 2 : 0) | ((mods & Keys.Shift) != 0 ? 4 : 0);
            if (OverlayUses(m, (int)key))
            {
                SetStatus(L.T("An overlay already uses that key. Pick another one."), true);
                return true;
            }
            _settings.SetExtra(AppSettings.KeyWinKeyHotkeyMods, m);
            _settings.SetExtra(AppSettings.KeyWinKeyHotkeyVk, (int)key);
            _settings.SetExtra(AppSettings.KeyWinKeyHotkey, true);
            _loading = true;
            _chkWinHotkey.Checked = true;
            _loading = false;
            SaveWinKey(L.F("Hotkey set to {0}.", OvlConfig.HotkeyText(m, (int)key)));
            return true;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_recording) { _recording = false; if (_applyWinKey != null) _applyWinKey(false); }
            base.OnFormClosed(e);
        }

        private void RunServiceAction(bool stopAndDisable)
        {
            if (_busyServices || _btnStopSvc == null) return;
            _busyServices = true;
            _btnStopSvc.Enabled = _btnStartSvc.Enabled = false;
            SetStatus(stopAndDisable ? L.T("Stopping & disabling MSI services...") : L.T("Restoring MSI services..."), false);

            ThreadPool.QueueUserWorkItem(delegate
            {
                int count = stopAndDisable
                    ? SystemTuning.StopAndDisableMsiServices(_settings)
                    : SystemTuning.EnableAndStartMsiServices(_settings);

                if (!IsDisposed && IsHandleCreated)
                {
                    try
                    {
                        BeginInvoke((Action)(() =>
                        {
                            _busyServices = false;
                            if (IsDisposed || _btnStopSvc == null) return;
                            _btnStopSvc.Enabled = _btnStartSvc.Enabled = true;
                            SetStatus(stopAndDisable ? L.F("Stopped & disabled {0} MSI service(s).", count) : L.F("Restored {0} MSI service(s).", count), false);
                            RefreshStateAsync();
                        }));
                    }
                    catch { _busyServices = false; }
                }
                else
                {
                    _busyServices = false;
                }
            });
        }

        private void RefreshStateAsync()
        {
            // A refresh asked for while one runs (e.g. a second toggle) runs after it; the older result may be stale.
            if (Interlocked.CompareExchange(ref _refreshInFlight, 1, 0) != 0) { _refreshAgain = true; return; }
            _refreshAgain = false;

            ThreadPool.QueueUserWorkItem(delegate
            {
                bool posted = false;
                try
                {
                    ExtraSwitchState sw = (_cats.ShowHardwareSwitches && _acpi != null)
                        ? _acpi.ReadExtraSwitches()
                        : new ExtraSwitchState { Ok = false };

                    int installed = 0;
                    int running = _cats.ShowMsiServices ? SystemTuning.CountRunningMsiServices(out installed) : 0;

                    if (!IsDisposed && IsHandleCreated)
                    {
                        try
                        {
                            BeginInvoke((Action)(() =>
                            {
                                // Cleared here, on the UI thread, so a request made before this runs is never lost.
                                Interlocked.Exchange(ref _refreshInFlight, 0);
                                if (IsDisposed) return;
                                if (_refreshAgain) { RefreshStateAsync(); return; }
                                _loading = true;
                                try
                                {
                                    if (_cats.ShowHardwareSwitches && _chkWebcam != null)
                                    {
                                        bool canEdit = _acpi != null && _acpi.CanWrite && sw.Ok;
                                        if (sw.Ok)
                                        {
                                            _chkWebcam.Checked = sw.WebcamEnabled;
                                            _chkFnWinSwap.Checked = sw.FnWinSwapped;
                                        }
                                        _chkWebcam.Enabled = canEdit && _acpi.HasWebcamSwitch;
                                        _chkFnWinSwap.Enabled = canEdit && _acpi.HasFnWinSwap;
                                    }

                                    if (_cats.ShowMsiServices && _lblMsiSvc != null)
                                    {
                                        if (installed == 0)
                                        {
                                            _lblMsiSvc.Text = L.T("No MSI Center services installed (clean!).");
                                            _lblMsiSvc.ForeColor = AccentGreen;
                                        }
                                        else
                                        {
                                            _lblMsiSvc.Text = L.F("MSI Services running: {0} / {1} installed", running, installed);
                                            _lblMsiSvc.ForeColor = running > 0 ? AccentAmber : AccentGreen;
                                        }
                                    }
                                }
                                finally
                                {
                                    _loading = false;
                                }
                            }));
                            posted = true;
                        }
                        catch { }
                    }
                }
                finally
                {
                    if (!posted) Interlocked.Exchange(ref _refreshInFlight, 0);
                }
            });
        }

        private void SetStatus(string msg, bool warn)
        {
            if (_lblStatus == null) return;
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

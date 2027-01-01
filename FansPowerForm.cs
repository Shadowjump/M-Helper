using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Windows.Forms;
using MHelper.Hardware;

namespace MHelper
{
    public sealed class FansPowerForm : Form
    {
        private static readonly Color BgWindow = Color.FromArgb(24, 26, 31);
        private static readonly Color BgCard = Color.FromArgb(34, 38, 46);
        private static readonly Color BgButton = Color.FromArgb(46, 51, 62);
        private static readonly Color BgButtonHover = Color.FromArgb(58, 64, 78);
        private static readonly Color BorderSubtle = Color.FromArgb(56, 62, 74);
        private static readonly Color TextPrimary = Color.FromArgb(242, 244, 248);
        private static readonly Color TextMuted = Color.FromArgb(156, 163, 175);
        private static readonly Color AccentBlue = Color.FromArgb(59, 130, 246);
        private static readonly Color AccentRed = Color.FromArgb(225, 29, 72);
        private static readonly Color AccentGreen = Color.FromArgb(16, 185, 129);
        private static readonly Color AccentAmber = Color.FromArgb(245, 158, 11);

        private readonly MsiAcpi _acpi;
        private readonly RyzenSmuController _smu;
        private readonly IntelMsrController _intel;
        private readonly bool _isIntelMode;
        private readonly AppSettings _settings;
        private readonly UiCategorySettings _cats;
        private readonly Action _onChanged;
        private readonly float _dpi;

        private bool _loading;
        private bool _installingPawnIo;

        // Ryzen SMU controls (null if ShowRyzenTuning == false)
        private Label _lblPawnStatus;
        private Button _btnInstallPawn;
        private CheckBox _chkCo;
        private Label _lblCoVal;
        private ModernSlider _sldCo;
        private CheckBox _chkTdp;
        private Label _lblTdpVal;
        private ModernSlider _sldTdp;
        private CheckBox _chkTemp;
        private Label _lblTempVal;
        private ModernSlider _sldTemp;
        private CheckBox _chkUv;       // Intel only
        private Label _lblUvVal;
        private ModernSlider _sldUv;        // core
        private ModernSlider _sldUvCache;
        private Label _lblUvCacheVal;
        private CheckBox _chkUvLink;
        private CheckBox _chkAutoApply;
        private Label _lblRyzenResult;

        // Windows Power & Boost (null if ShowWindowsPower == false)
        private Button _btnBoostOff, _btnBoostEff, _btnBoostAgg;
        private Button _btnPwrEff, _btnPwrBal, _btnPwrPerf;
        private Label _lblWinPowerStatus;
        private ModernSlider _sldMaxAc, _sldMaxDc;     // max CPU clock; the right end = no limit
        private Label _lblMaxAc, _lblMaxDc;
        private Button _btnMaxNone;
        private System.Windows.Forms.Timer _maxCommit;
        private bool _maxAcMoved, _maxDcMoved;
        private const int MaxClockLow = 1000, MaxClockNone = 6000, MaxClockStep = 100;

        // Fan curves & manual sliders (unused if ShowCustomFanCurves == false)
        private readonly NumericUpDown[] _cpuNum = new NumericUpDown[7];
        private readonly NumericUpDown[] _gpuNum = new NumericUpDown[7];
        private bool _fanManualMode = true;
        private Button _btnFanTabManual;
        private Button _btnFanTabCurve;
        private Panel _pnlFanManual;
        private Panel _pnlFanCurve;
        private ModernSlider _sldFanManual;
        private Label _lblFanManualVal;
        private Label _lblCpuRpmLive;
        private Label _lblGpuRpmLive;
        private bool _fanTableOk;
        private Button _btnApplyFans;
        private Button _btnResetAuto;
        private Button _btnFanPresets;
        private Panel _pnlPresetName;
        private TextBox _txtPresetName;
        private ModernDarkMenuStrip _presetMenu;
        private Label _lblFanResult;
        private System.Windows.Forms.Timer _rpmTimer;
        private System.Windows.Forms.Timer _intelLiveTimer;
        private Label _lblIntelLive;
        private bool _intelLiveBusy;
        private Label _lblUvActive;   // the voltage offset in the CPU right now, whoever set it
        private int _uvReadIn;        // live ticks until it is read again
        private int _liveCpuRpm = -1;
        private int _liveGpuRpm = -1;
        private int _liveDutyPct = -1;
        private int _liveGpuDutyPct = -1;

        // Separate fans (two sliders) vs linked (one slider): see FanLink.
        private FanLinkState _fanLink = FanLinkState.Unknown;
        private readonly System.Collections.Generic.List<Control> _fanSingleCtrls = new System.Collections.Generic.List<Control>();
        private readonly System.Collections.Generic.List<Control> _fanSepCtrls = new System.Collections.Generic.List<Control>();
        private ModernSlider _sldFanCpu, _sldFanGpu;
        private Label _lblFanCpuVal, _lblFanGpuVal;
        private CheckBox _chkFanLock, _chkCurveLock, _chkFollowHot;
        private Button _btnFanCheck;
        private bool _fanCheckRunning;
        private int _fanInnerX, _fanInnerW;
        private FanMode _liveFanMode = FanMode.Unknown;
        private bool _liveCoolerBoost;
        // Highest fan speed this EC takes (150 % on MSI_ACPI laptops, 100 % on the older WMI data-block channel).
        private int FanMax { get { return _acpi != null ? _acpi.FanSpeedCapPct : MsiAcpi.MaxFanSpeedPct; } }
        private int _rpmReadInFlight;
        private int _fanApplyGen;        // bumped by every fan write: a fan reading started before it is dropped
        private bool _fanKeyInput;       // wheel / arrow keys on a fan slider: treat the change like a drag
        private int _fanLayout = -1;     // -1 not laid out yet, 0 one slider, 1 two sliders
        private int _fanCardW;
        private int _fanCpad;
        private readonly ToolTip _toolTip = new ToolTip { AutoPopDelay = 25000, InitialDelay = 120, ReshowDelay = 50, ShowAlways = true };

        private int S(int px) { return (int)Math.Round(px * _dpi); }

        public FansPowerForm(MsiAcpi acpi, RyzenSmuController smu, IntelMsrController intel, AppSettings settings, Action onChanged)
        {
            UiFit.Hook(this);
            _acpi = acpi;
            _smu = smu;
            _intel = intel;
            _isIntelMode = intel != null && intel.IsCpuSupported;
            _settings = settings;
            _cats = settings.GetCategories();
            _onChanged = onChanged;

            AutoScaleMode = AutoScaleMode.None;
            _dpi = UiDpi.GetScale(this);

            Text = L.T("M-Helper — Fans + Power");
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
                // Esc in the curve-name box cancels the name, not the window.
                if (_pnlPresetName != null && _pnlPresetName.Visible) { HidePresetNamePanel(); ShowCurveTabHint(); e.Handled = true; e.SuppressKeyPress = true; return; }
                if (!_installingPawnIo) Close();
            };
            ClientSize = new Size(S(540), S(700));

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

        /// <summary>True while the fan check runs (a --fancurve request then waits for it).</summary>
        internal bool FanCheckRunning { get { return _fanCheckRunning; } }

        /// <summary>True while PawnIO installs: the window refuses to close then.</summary>
        internal bool InstallingPawnIo { get { return _installingPawnIo; } }

        /// <summary>This window's check, or one still running from a window that was closed meanwhile.</summary>
        private bool FanCheckBusy { get { return _fanCheckRunning || FanLink.CheckRunning; } }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_installingPawnIo && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_rpmTimer != null)
            {
                _rpmTimer.Stop();
                _rpmTimer.Dispose();
                _rpmTimer = null;
            }
            if (_intelLiveTimer != null)
            {
                _intelLiveTimer.Stop();
                _intelLiveTimer.Dispose();
                _intelLiveTimer = null;
            }
            if (_presetMenu != null) _presetMenu.Dispose();
            _toolTip.Dispose();
            base.OnFormClosed(e);
        }

        private void BuildUi()
        {
            int pad = S(14);
            int cpad = S(12);
            int gap = S(6);
            int w = ClientSize.Width - pad * 2;

            var subParts = new List<string>();
            if (_cats.ShowRyzenTuning) subParts.Add(_isIntelMode ? L.T("Intel Power") : "Ryzen SMU");
            if (_cats.ShowWindowsPower) subParts.Add(L.T("Windows Power"));
            if (_cats.ShowCustomFanCurves) subParts.Add(L.T("Fan Control"));

            // --- CUSTOM DRAGGABLE DARK HEADER ---
            var hdr = new Panel { Location = new Point(1, 1), Size = new Size(ClientSize.Width - 2, S(40)), BackColor = BgWindow };
            var lblHdr = new Label
            {
                Text = L.T("Fans + Power"),
                Font = UiFonts.SubWindowTitle,
                ForeColor = TextPrimary,
                Location = new Point(pad - 1, S(10)),
                AutoSize = true,
                UseMnemonic = false
            };
            var lblHdrSub = new Label
            {
                Text = string.Join("  •  ", subParts.ToArray()),
                Font = UiFonts.Regular80,
                ForeColor = TextMuted,
                Location = new Point(pad + S(112), S(14)),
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
            btnClose.Click += delegate { if (!_installingPawnIo) Close(); };

            hdr.MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            lblHdr.MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            lblHdrSub.MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            hdr.Controls.AddRange(new Control[] { lblHdr, lblHdrSub, btnClose });
            UiFit.HeaderSub(lblHdr, lblHdrSub, btnClose);
            Controls.Add(hdr);

            var body = new Panel { Location = new Point(1, hdr.Bottom), Width = ClientSize.Width - 2, BackColor = BgWindow };
            int y = S(4);

            // --- CARD 1: CPU TUNING (RYZEN SMU OR INTEL PL1/PL2 + TEMP) ---
            if (_cats.ShowRyzenTuning)
            {
                string cardTitle = _isIntelMode
                    ? L.T("INTEL CPU TUNING (PL1 / PL2, TEMP & UNDERVOLT)")
                    : L.T("RYZEN CPU TUNING (CURVE OPTIMIZER + TDP LIMITER)");
                string cardTip = _isIntelMode
                    ? L.T("• PL1 / PL2 Watt Limits: Caps sustained (PL1) and short burst (PL2) CPU power in Watts via MSR 0x610.") + "\n" +
                      L.T("• CPU Temp Limit: Sets PROCHOT TCC Activation Offset via MSR 0x1A2 so the CPU throttles at your target °C.") + "\n" +
                      L.T("• BIOS Locks: If your BIOS locks MSR 0x610 or 0x1A2, unlock it in MSI Advanced BIOS (Left Alt + Right Ctrl + Right Shift + F2).") + "\n" +
                      L.T("• 60s Safety Guard: Startup/wake auto-apply automatically disables itself if the system crashes within 60 seconds.")
                    : L.T("• Curve Optimizer (CO): Negative values undervolt all CPU cores for lower temps and higher clocks.") + "\n" +
                      L.T("• TDP / Temp Limits: Caps sustained package power (W) and max CPU temperature (°C).") + "\n" +
                      L.T("• 60s Safety Guard: Startup/wake auto-apply automatically disables itself if the system crashes within 60 seconds.");

                var cardRyzen = CreateCard(pad - 1, y, w, _isIntelMode ? S(374) : S(298), cardTitle);
                cardRyzen.Controls.Add(CreateInfoBadge(w - cpad - S(18), S(7), cardTip));
                int cy = S(28);

                string pawnVer = RyzenSmuController.GetInstalledPawnIoVersion();
                string modStatus;
                bool modOk = _isIntelMode
                    ? IntelMsrController.VerifyModuleIntegrity(out modStatus)
                    : RyzenSmuController.VerifyModuleIntegrity(out modStatus);
                bool cpuSupported = _isIntelMode ? _intel.IsCpuSupported : _smu.IsCpuSupported;

                string statusText;
                Color statusColor;
                if (!cpuSupported)
                {
                    statusText = _isIntelMode ? _intel.CpuGuardReason : _smu.CpuGuardReason;
                    statusColor = AccentAmber;
                }
                else if (!modOk)
                {
                    statusText = L.F("{0} {1} — CPU writes disabled", _isIntelMode ? "IntelMSR.bin" : "RyzenSMU.bin", modStatus);
                    statusColor = AccentAmber;
                }
                else if (pawnVer != null)
                {
                    statusText = L.F("PawnIO v{0} (WHQL-signed, HVCI safe) — Ready", pawnVer);
                    statusColor = AccentGreen;
                    if (_isIntelMode)
                    {
                        IntelMsrDiagnostics diag = _intel.ReadDiagnostics();
                        if (diag.Ok)
                        {
                            if (diag.PowerLimitLocked && diag.TccOffsetLocked)
                            {
                                statusText = L.T("Power & temp limits are locked by the BIOS");
                                statusColor = AccentAmber;
                            }
                            else if (diag.PowerLimitLocked)
                            {
                                statusText = L.F("Power limits BIOS-locked · Temp limit {0}°C", diag.EffectiveTempLimitC);
                                statusColor = AccentAmber;
                            }
                            else
                            {
                                statusText = IntelLimitsText(diag, 0, 0); // live poll adds the MMIO cap ~1.5 s later
                                statusColor = AccentGreen;
                            }
                        }
                    }
                }
                else
                {
                    statusText = _isIntelMode
                        ? L.T("PawnIO driver not installed (needed for Intel Watt & Temp limits)")
                        : L.T("PawnIO driver not installed (needed for Ryzen SMU undervolt & TDP)");
                    statusColor = AccentAmber;
                }

                _lblPawnStatus = new Label
                {
                    Text = statusText,
                    Font = UiFonts.Regular82,
                    ForeColor = statusColor,
                    Location = new Point(cpad, cy),
                    Size = new Size(w - S(136), S(18)),
                    UseMnemonic = false
                };
                cardRyzen.Controls.Add(_lblPawnStatus);

                // Intel: live measured CPU power + what is holding it back, on its own row under the limits
                // (side by side, "(power mode cap)" was cut off in most languages)
                if (_isIntelMode && cpuSupported && modOk && pawnVer != null)
                {
                    _lblPawnStatus.Size = new Size(w - cpad * 2, S(18));
                    cy += S(19);
                    cardRyzen.Height += S(19);
                    _lblIntelLive = new Label
                    {
                        Text = L.T("Using -- W"),
                        Font = UiFonts.Semibold90,
                        ForeColor = AccentBlue,
                        Location = new Point(cpad, cy - S(1)),
                        Size = new Size(w - cpad * 2, S(20)),
                        UseMnemonic = false
                    };
                    _toolTip.SetToolTip(_lblIntelLive,
                        L.T("CPU power measured right now (updates every 1.5 s).\n\"power limit\" = held back by your PL1 / PL2 watt limits.\n\"temp limit\" = slowing down to stay under the temp limit.\n\"laptop limit\" = held back by the laptop's own power delivery."));
                    cardRyzen.Controls.Add(_lblIntelLive);
                    StartIntelLiveTimer();
                }

                if (cpuSupported && modOk && pawnVer == null)
                {
                    _btnInstallPawn = CreateButton(L.T("Install PawnIO"), w - S(118), cy - S(3), S(106), S(24));
                    _btnInstallPawn.BackColor = AccentBlue;
                    _btnInstallPawn.FlatAppearance.BorderColor = AccentBlue;
                    _btnInstallPawn.Click += delegate { RunPawnIoInstall(); };
                    cardRyzen.Controls.Add(_btnInstallPawn);
                }

                cy += S(26);
                int pw = (w - cpad * 2 - gap * 3) / 4;
                if (_isIntelMode)
                {
                    var btnP1 = CreateButton(L.T("Quiet 35/45W"), cpad, cy, pw, S(26));
                    var btnP2 = CreateButton(L.T("Cool 45/65W"), cpad + pw + gap, cy, pw, S(26));
                    var btnP3 = CreateButton(L.T("Perf 65/95W"), cpad + (pw + gap) * 2, cy, pw, S(26));
                    var btnP4 = CreateButton(L.T("Max 115/150W"), cpad + (pw + gap) * 3, cy, pw, S(26));
                    btnP1.Click += delegate { LoadPreset(true, 35, true, 45, true, 80, null); };
                    btnP2.Click += delegate { LoadPreset(true, 45, true, 65, true, 85, null); };
                    btnP3.Click += delegate { LoadPreset(true, 65, true, 95, true, 90, null); };
                    btnP4.Click += delegate { LoadPreset(true, 115, true, 150, true, 95, L.T("Preset loaded (115W / 150W, 95°C) — reboot restores stock BIOS power defaults.")); };
                    cardRyzen.Controls.AddRange(new Control[] { btnP1, btnP2, btnP3, btnP4 });

                    cy += S(36);
                    _chkCo = new DarkCheckBox { Text = L.T("Sustained Watt Limit (PL1)"), ForeColor = TextPrimary, Location = new Point(cpad, cy), AutoSize = true, UseMnemonic = false };
                    _lblCoVal = new Label { Text = "45 W", Font = UiFonts.Semibold90, ForeColor = AccentBlue, TextAlign = ContentAlignment.TopRight, Location = new Point(w - S(84), cy), Size = new Size(S(72), S(18)), UseMnemonic = false };
                    _sldCo = new ModernSlider(IntelMsrController.MinPl1W, IntelMsrController.MaxPl1W, 45, 1, AccentBlue)
                    {
                        BackColor = BgCard,
                        Location = new Point(cpad - S(4), cy + S(21)),
                        Size = new Size(w - (cpad - S(4)) * 2, S(24))
                    };
                    _sldCo.ValueChanged += delegate
                    {
                        if (_loading) return;
                        _lblCoVal.Text = _sldCo.Value + " W";
                        _chkCo.Checked = true;
                    };
                    cardRyzen.Controls.AddRange(new Control[] { _chkCo, _lblCoVal, _sldCo });

                    cy += S(48);
                    _chkTdp = new DarkCheckBox { Text = L.T("Turbo Burst Limit (PL2)"), ForeColor = TextPrimary, Location = new Point(cpad, cy), AutoSize = true, UseMnemonic = false };
                    _lblTdpVal = new Label { Text = "65 W", Font = UiFonts.Semibold90, ForeColor = AccentAmber, TextAlign = ContentAlignment.TopRight, Location = new Point(w - S(84), cy), Size = new Size(S(72), S(18)), UseMnemonic = false };
                    _sldTdp = new ModernSlider(IntelMsrController.MinPl2W, IntelMsrController.MaxPl2W, 65, 1, AccentAmber)
                    {
                        BackColor = BgCard,
                        Location = new Point(cpad - S(4), cy + S(21)),
                        Size = new Size(w - (cpad - S(4)) * 2, S(24))
                    };
                    _sldTdp.ValueChanged += delegate
                    {
                        if (_loading) return;
                        _lblTdpVal.Text = _sldTdp.Value + " W";
                        _chkTdp.Checked = true;
                    };
                    cardRyzen.Controls.AddRange(new Control[] { _chkTdp, _lblTdpVal, _sldTdp });

                    cy += S(48);
                    _chkTemp = new DarkCheckBox { Text = L.T("CPU Temp Limit (PROCHOT / TCC)"), ForeColor = TextPrimary, Location = new Point(cpad, cy), AutoSize = true, UseMnemonic = false };
                    _lblTempVal = new Label { Text = "85 °C", Font = UiFonts.Semibold90, ForeColor = AccentGreen, TextAlign = ContentAlignment.TopRight, Location = new Point(w - S(84), cy), Size = new Size(S(72), S(18)), UseMnemonic = false };
                    _sldTemp = new ModernSlider(IntelMsrController.MinTempC, IntelMsrController.MaxTempC, 85, 1, AccentGreen)
                    {
                        BackColor = BgCard,
                        Location = new Point(cpad - S(4), cy + S(21)),
                        Size = new Size(w - (cpad - S(4)) * 2, S(24))
                    };
                    _sldTemp.ValueChanged += delegate
                    {
                        if (_loading) return;
                        _lblTempVal.Text = _sldTemp.Value + " °C";
                        _chkTemp.Checked = true;
                    };
                    cardRyzen.Controls.AddRange(new Control[] { _chkTemp, _lblTempVal, _sldTemp });

                    cy += S(48);
                    _chkUv = new DarkCheckBox { Text = L.T("CPU Undervolt (experimental)"), ForeColor = TextPrimary, Location = new Point(cpad, cy), AutoSize = true, UseMnemonic = false };
                    _chkUvLink = new DarkCheckBox { Text = L.T("Cache same as core"), ForeColor = TextMuted, Font = UiFonts.Regular80, AutoSize = true, Checked = true, UseMnemonic = false };
                    _chkUvLink.Location = new Point(w - cpad - _chkUvLink.PreferredSize.Width, cy + S(2));
                    int uvLblW = Math.Max(S(46), S(8) + Math.Max(
                        TextRenderer.MeasureText(L.T("Core"), UiFonts.Regular80).Width,
                        TextRenderer.MeasureText(L.T("Cache"), UiFonts.Regular80).Width));
                    int uvSldX = cpad + uvLblW - S(4);
                    int uvSldW = w - S(88) - uvSldX;
                    var lblUvCore = new Label { Text = L.T("Core"), Font = UiFonts.Regular80, ForeColor = TextMuted, Location = new Point(cpad, cy + S(27)), AutoSize = true, UseMnemonic = false };
                    _lblUvVal = new Label { Text = "0 mV", Font = UiFonts.Semibold90, ForeColor = AccentRed, TextAlign = ContentAlignment.TopRight, Location = new Point(w - S(84), cy + S(25)), Size = new Size(S(72), S(18)), UseMnemonic = false };
                    _sldUv = new ModernSlider(IntelMsrController.MinUvMv, IntelMsrController.MaxUvMv, 0, 5, AccentRed)
                    {
                        BackColor = BgCard,
                        Location = new Point(uvSldX, cy + S(22)),
                        Size = new Size(uvSldW, S(24))
                    };
                    var lblUvCache = new Label { Text = L.T("Cache"), Font = UiFonts.Regular80, ForeColor = TextMuted, Location = new Point(cpad, cy + S(53)), AutoSize = true, UseMnemonic = false };
                    _lblUvCacheVal = new Label { Text = "0 mV", Font = UiFonts.Semibold90, ForeColor = AccentRed, TextAlign = ContentAlignment.TopRight, Location = new Point(w - S(84), cy + S(51)), Size = new Size(S(72), S(18)), UseMnemonic = false };
                    _sldUvCache = new ModernSlider(IntelMsrController.MinUvMv, IntelMsrController.MaxUvMv, 0, 5, AccentRed)
                    {
                        BackColor = BgCard,
                        Location = new Point(uvSldX, cy + S(48)),
                        Size = new Size(uvSldW, S(24))
                    };
                    _sldUv.ValueChanged += delegate
                    {
                        if (_loading) return;
                        _lblUvVal.Text = _sldUv.Value + " mV";
                        if (_chkUvLink.Checked)
                        {
                            _sldUvCache.SetValueSilently(_sldUv.Value);
                            _lblUvCacheVal.Text = _sldUvCache.Value + " mV";
                        }
                        _chkUv.Checked = true;
                    };
                    _sldUvCache.ValueChanged += delegate
                    {
                        if (_loading) return;
                        _lblUvCacheVal.Text = _sldUvCache.Value + " mV";
                        if (_chkUvLink.Checked)
                        {
                            _sldUv.SetValueSilently(_sldUvCache.Value);
                            _lblUvVal.Text = _sldUv.Value + " mV";
                        }
                        _chkUv.Checked = true;
                    };
                    _chkUvLink.CheckedChanged += delegate
                    {
                        if (_loading || !_chkUvLink.Checked) return;
                        _sldUvCache.SetValueSilently(_sldUv.Value);
                        _lblUvCacheVal.Text = _sldUvCache.Value + " mV";
                    };
                    _toolTip.SetToolTip(_chkUv,
                        L.T("Lowers CPU voltage for lower temps and less fan noise.\nStart small (-30 to -50 mV) and test. Too much can freeze or crash the laptop;\na restart always resets it, and the 60 s safety guard stops auto-apply after a crash.\nTo remove it now: set 0 mV and Apply (or restart with Auto-apply off).\nMany laptops block undervolting in the BIOS (Intel Undervolt Protection)."));
                    _toolTip.SetToolTip(_chkUvLink,
                        L.T("On most Intel CPUs the cores and the cache share one voltage,\nso keep them the same unless you know your CPU handles them separately."));
                    cardRyzen.Controls.AddRange(new Control[] { _chkUv, _chkUvLink, lblUvCore, _lblUvVal, _sldUv, lblUvCache, _lblUvCacheVal, _sldUvCache });

                    // The sliders show what M-Helper saved: a BIOS undervolt only appears here.
                    if (cpuSupported && modOk && pawnVer != null)
                    {
                        _lblUvActive = new Label { Font = UiFonts.Regular80, ForeColor = TextMuted, Location = new Point(cpad, cy + S(76)), Size = new Size(w - cpad * 2, S(18)), UseMnemonic = false };
                        _toolTip.SetToolTip(_lblUvActive,
                            L.T("The voltage offset the CPU is using right now, whether the BIOS, M-Helper or another tool set it.\nApplying a value above replaces it, it is not added to it.\n0 mV does not rule out a BIOS undervolt done another way."));
                        cardRyzen.Controls.Add(_lblUvActive);
                        cardRyzen.Height += S(20);
                        cy += S(20);
                        int uvCore, uvCache; string uvErr;
                        ShowActiveUv(_intel.TryReadVoltageOffsets(out uvCore, out uvCache, out uvErr), uvCore, uvCache);
                    }
                    cy += S(26);
                }
                else
                {
                    // Strix Point: no undervolt in the watt presets and a mild one on its own (CO is unproven there).
                    bool strix = _smu.CpuKind == RyzenCpuKind.StrixPoint;
                    var btnP1 = CreateButton(strix ? L.T("Quiet 35W") : L.T("Quiet 35W (-25)"), cpad, cy, pw, S(26));
                    var btnP2 = CreateButton(strix ? L.T("Medium 55W") : L.T("Game 75C (-25)"), cpad + pw + gap, cy, pw, S(26));
                    var btnP3 = CreateButton(strix ? L.T("Only -10 CO") : L.T("Only -25 CO"), cpad + (pw + gap) * 2, cy, pw, S(26));
                    var btnP4 = CreateButton(strix ? "0 CO / 75W" : "0 CO / 115W", cpad + (pw + gap) * 3, cy, pw, S(26));
                    if (strix)
                    {
                        btnP1.Click += delegate { LoadPreset(false, -10, true, 35, false, 95, null); };
                        btnP2.Click += delegate { LoadPreset(false, -10, true, 55, false, 95, null); };
                        btnP3.Click += delegate { LoadPreset(true, -10, false, 75, false, 95, null); };
                        btnP4.Click += delegate { LoadPreset(true, 0, true, 75, true, 95, null); };
                    }
                    else
                    {
                        btnP1.Click += delegate { LoadPreset(true, -25, true, 35, true, 75, null); };
                        btnP2.Click += delegate { LoadPreset(true, -25, false, 35, true, 75, null); };
                        btnP3.Click += delegate { LoadPreset(true, -25, false, 115, false, 95, null); };
                        btnP4.Click += delegate { LoadPreset(true, 0, true, 115, true, 95, L.T("Preset loaded (0 CO, 115W, 95°C) — reboot restores true BIOS fused power defaults.")); };
                    }
                    cardRyzen.Controls.AddRange(new Control[] { btnP1, btnP2, btnP3, btnP4 });

                    cy += S(36);
                    _chkCo = new DarkCheckBox { Text = L.T("All-Core Undervolt (CO)"), ForeColor = TextPrimary, Location = new Point(cpad, cy), AutoSize = true, UseMnemonic = false };
                    _lblCoVal = new Label { Text = "-25", Font = UiFonts.Semibold90, ForeColor = AccentBlue, TextAlign = ContentAlignment.TopRight, Location = new Point(w - S(84), cy), Size = new Size(S(72), S(18)), UseMnemonic = false };
                    _sldCo = new ModernSlider(_smu.MinCoForCpu, RyzenSmuController.MaxCo, -25, 1, AccentBlue)
                    {
                        BackColor = BgCard,
                        Location = new Point(cpad - S(4), cy + S(21)),
                        Size = new Size(w - (cpad - S(4)) * 2, S(24))
                    };
                    _sldCo.ValueChanged += delegate
                    {
                        if (_loading) return;
                        _lblCoVal.Text = _sldCo.Value.ToString();
                        _chkCo.Checked = true;
                    };
                    cardRyzen.Controls.AddRange(new Control[] { _chkCo, _lblCoVal, _sldCo });

                    cy += S(48);
                    _chkTdp = new DarkCheckBox { Text = L.T("TDP Watt Limit (STAPM / PPT)"), ForeColor = TextPrimary, Location = new Point(cpad, cy), AutoSize = true, UseMnemonic = false };
                    _lblTdpVal = new Label { Text = "35 W", Font = UiFonts.Semibold90, ForeColor = AccentAmber, TextAlign = ContentAlignment.TopRight, Location = new Point(w - S(84), cy), Size = new Size(S(72), S(18)), UseMnemonic = false };
                    _sldTdp = new ModernSlider(RyzenSmuController.MinTdpW, _smu.MaxTdpForCpu, 35, 1, AccentAmber)
                    {
                        BackColor = BgCard,
                        Location = new Point(cpad - S(4), cy + S(21)),
                        Size = new Size(w - (cpad - S(4)) * 2, S(24))
                    };
                    _sldTdp.ValueChanged += delegate
                    {
                        if (_loading) return;
                        _lblTdpVal.Text = _sldTdp.Value + " W";
                        _chkTdp.Checked = true;
                    };
                    cardRyzen.Controls.AddRange(new Control[] { _chkTdp, _lblTdpVal, _sldTdp });

                    cy += S(48);
                    _chkTemp = new DarkCheckBox { Text = L.T("CPU Temp Limit (Tctl / cHTC)"), ForeColor = TextPrimary, Location = new Point(cpad, cy), AutoSize = true, UseMnemonic = false };
                    _lblTempVal = new Label { Text = "75 °C", Font = UiFonts.Semibold90, ForeColor = AccentGreen, TextAlign = ContentAlignment.TopRight, Location = new Point(w - S(84), cy), Size = new Size(S(72), S(18)), UseMnemonic = false };
                    _sldTemp = new ModernSlider(RyzenSmuController.MinTempC, RyzenSmuController.MaxTempC, 75, 1, AccentGreen)
                    {
                        BackColor = BgCard,
                        Location = new Point(cpad - S(4), cy + S(21)),
                        Size = new Size(w - (cpad - S(4)) * 2, S(24))
                    };
                    _sldTemp.ValueChanged += delegate
                    {
                        if (_loading) return;
                        _lblTempVal.Text = _sldTemp.Value + " °C";
                        _chkTemp.Checked = true;
                    };
                    cardRyzen.Controls.AddRange(new Control[] { _chkTemp, _lblTempVal, _sldTemp });
                }

                cy += S(50);
                _chkAutoApply = new DarkCheckBox { Text = L.T("Auto-apply on startup / wake (60s guard)"), ForeColor = TextMuted, Location = new Point(cpad, cy + S(4)), AutoSize = true, UseMnemonic = false };
                Button btnApplyRyzen = _btnApplyRyzen = CreateButton(_isIntelMode ? L.T("Apply Intel Tuning") : L.T("Apply Ryzen Tuning"), w - S(166), cy, S(154), S(28));
                btnApplyRyzen.BackColor = AccentRed;
                btnApplyRyzen.FlatAppearance.BorderColor = AccentRed;
                btnApplyRyzen.Enabled = cpuSupported && modOk;
                btnApplyRyzen.Click += delegate { if (_isIntelMode) ApplyIntelTuning(); else ApplyRyzenTuning(); };
                cardRyzen.Controls.AddRange(new Control[] { _chkAutoApply, btnApplyRyzen });

                cy += S(30);
                _lblRyzenResult = new Label { Text = "", Font = UiFonts.Regular80, ForeColor = TextMuted, Location = new Point(cpad, cy), Size = new Size(w - cpad * 2, S(30)), AutoEllipsis = true, UseMnemonic = false };
                cardRyzen.Controls.Add(_lblRyzenResult);

                body.Controls.Add(cardRyzen);
                y += cardRyzen.Height + S(10);
            }

            // --- CARD 2: WINDOWS POWER & CPU BOOST ---
            if (_cats.ShowWindowsPower)
            {
                int winCardH = _cats.ShowRyzenTuning ? S(204) : S(226);
                var cardWin = CreateCard(pad - 1, y, w, winCardH, L.T("WINDOWS POWER MODE & CPU TURBO BOOST"));
                int bw3 = (w - cpad * 2 - gap * 2) / 3;
                var lblB = new Label { Text = L.T("CPU Turbo Boost:"), ForeColor = TextMuted, Font = UiFonts.Regular83, Location = new Point(cpad, S(27)), AutoSize = true, UseMnemonic = false };
                _btnBoostOff = CreateButton(L.T("Disabled"), cpad, S(46), bw3, S(26));
                _btnBoostEff = CreateButton(L.T("Efficient"), cpad + bw3 + gap, S(46), bw3, S(26));
                _btnBoostAgg = CreateButton(L.T("Aggressive"), cpad + (bw3 + gap) * 2, S(46), bw3, S(26));
                _btnBoostOff.Click += delegate { ApplyCpuBoost(CpuBoostMode.Disabled); };
                _btnBoostEff.Click += delegate { ApplyCpuBoost(CpuBoostMode.EfficientEnabled); };
                _btnBoostAgg.Click += delegate { ApplyCpuBoost(CpuBoostMode.Aggressive); };

                _btnPwrEff = CreateButton(L.T("Best Efficiency"), cpad, S(78), bw3, S(26));
                _btnPwrBal = CreateButton(L.T("Balanced"), cpad + bw3 + gap, S(78), bw3, S(26));
                _btnPwrPerf = CreateButton(L.T("Best Performance"), cpad + (bw3 + gap) * 2, S(78), bw3, S(26));
                _btnPwrEff.Click += delegate { ApplyWinPower(WindowsPowerMode.BestPowerEfficiency); };
                _btnPwrBal.Click += delegate { ApplyWinPower(WindowsPowerMode.Balanced); };
                _btnPwrPerf.Click += delegate { ApplyWinPower(WindowsPowerMode.BestPerformance); };

                cardWin.Controls.AddRange(new Control[] { lblB, _btnBoostOff, _btnBoostEff, _btnBoostAgg, _btnPwrEff, _btnPwrBal, _btnPwrPerf });

                BuildMaxClock(cardWin, w, cpad, S(114));

                if (!_cats.ShowRyzenTuning)
                {
                    _lblWinPowerStatus = new Label
                    {
                        Text = "",
                        Font = UiFonts.Regular80,
                        ForeColor = TextMuted,
                        Location = new Point(cpad, S(200)),
                        Size = new Size(w - cpad * 2, S(18)),
                        UseMnemonic = false
                    };
                    cardWin.Controls.Add(_lblWinPowerStatus);
                }

                body.Controls.Add(cardWin);
                y += cardWin.Height + S(10);
            }

            // --- CARD 3: FAN CONTROL (MANUAL SLIDER & CUSTOM CURVES) ---
            if (_cats.ShowCustomFanCurves)
            {
                _fanCardW = w;
                _fanCpad = cpad;
                var cardFan = CreateCard(pad - 1, y, w, S(258), L.T("FAN CONTROL (MANUAL SLIDER & CUSTOM CURVES)"));
                cardFan.Controls.Add(CreateInfoBadge(w - cpad - S(18), S(7),
                    L.T("• 0–150% Fan Scale: MSI uses 0–100% for normal quiet-to-medium speeds and 101–150% for high-speed overdrive up toward Cooler Boost (~5,000+ RPM).") + "\n" +
                    L.T("• Linked Fans: On shared-heatpipe MSI laptops (such as Vector A18 HX), firmware couples the GPU fan to match the CPU fan, so one manual slider controls both.") + "\n" +
                    L.T("• Performance Mode Cap: Balanced mode may limit peak RPM; switch to Extreme (or Cooler Boost) on the main panel for maximum fan speed.") + "\n" +
                    L.T("• Overheat Protection: Even at low manual speeds, fans still ramp up automatically if temperatures get high.")));

                FanTables tables = null;
                bool fanTableOk = _acpi != null && _acpi.TryReadFanTables(out tables);
                _fanTableOk = fanTableOk;
                bool canEditFans = fanTableOk && _acpi != null && _acpi.CanWrite;

                int initCpuRpm, initGpuRpm, initDuty;
                FanMode initMode;
                bool initCb;
                if (_acpi != null && _acpi.TryReadFanLiveState(out initCpuRpm, out initGpuRpm, out initDuty, out initMode, out initCb))
                {
                    _liveCpuRpm = initCpuRpm;
                    _liveGpuRpm = initGpuRpm;
                    _liveDutyPct = initDuty;
                    _liveFanMode = initMode;
                    _liveCoolerBoost = initCb;
                }

                int tabW = (w - cpad * 2 - gap) / 2;
                _btnFanTabManual = CreateButton(L.T("Manual Speed"), cpad, S(28), tabW, S(26));
                _btnFanTabCurve = CreateButton(L.T("Custom Curve"), cpad + tabW + gap, S(28), w - cpad * 2 - tabW - gap, S(26));
                _btnFanTabManual.Click += delegate { SetFanTab(true); };
                _btnFanTabCurve.Click += delegate { SetFanTab(false); };

                _pnlFanManual = new Panel
                {
                    Location = new Point(1, S(60)),
                    Size = new Size(w - 2, S(120)),
                    BackColor = BgCard
                };
                int innerX = cpad - 1;
                int innerW = w - cpad * 2;
                int initMan = fanTableOk
                    ? Math.Max(0, Math.Min(FanMax, (int)Math.Round(Math.Max(tables.CpuSpeeds[0], tables.GpuSpeeds[0]) / 5.0) * 5))
                    : 50;

                var lblFanMan = new Label
                {
                    Text = L.T("Manual Fan Speed"),
                    ForeColor = AccentBlue,
                    Font = UiFonts.Semibold85,
                    Location = new Point(innerX, S(8)),
                    AutoSize = true,
                    UseMnemonic = false
                };
                _lblFanManualVal = new Label
                {
                    Text = "",
                    ForeColor = AccentBlue,
                    Font = UiFonts.Semibold90,
                    TextAlign = ContentAlignment.TopRight,
                    Location = new Point(w - 2 - innerX - S(160), S(7)),
                    Size = new Size(S(160), S(18)),
                    UseMnemonic = false
                };
                _sldFanManual = new ModernSlider(0, FanMax, initMan, 5, AccentBlue)
                {
                    BackColor = BgCard,
                    Enabled = canEditFans,
                    Location = new Point(innerX - S(4), S(32)),
                    Size = new Size(innerW + S(8), S(26))
                };
                _sldFanManual.ValueChanged += delegate
                {
                    UpdateManualFanLabels();
                    if (_sldFanManual.IsDragging && _lblFanResult != null)
                    {
                        _lblFanResult.Text = L.F("Release slider to set fans to {0}%...", _sldFanManual.Value);
                        _lblFanResult.ForeColor = _sldFanManual.Value > 100 ? AccentAmber : AccentBlue;
                    }
                };
                _sldFanManual.ValueCommitted += delegate { ApplyManualFanSpeed(); };
                HookFanSliderInput(_sldFanManual);

                var lblTick0 = new Label
                {
                    Text = "0%",
                    ForeColor = TextMuted,
                    Font = UiFonts.Regular80,
                    Location = new Point(innerX, S(60)),
                    AutoSize = true,
                    UseMnemonic = false
                };
                int midX = innerX + (int)Math.Round(innerW * (100.0 / FanMax)) - S(44);
                var lblTick100 = new Label
                {
                    Text = L.T("100% (Normal)"),
                    ForeColor = TextMuted,
                    Font = UiFonts.Regular80,
                    TextAlign = ContentAlignment.TopCenter,
                    Location = new Point(midX, S(60)),
                    Size = new Size(S(88), S(16)),
                    UseMnemonic = false
                };
                var lblTick150 = new Label
                {
                    Text = L.T("150% (Max)"),
                    ForeColor = TextMuted,
                    Font = UiFonts.Regular80,
                    TextAlign = ContentAlignment.TopRight,
                    Location = new Point(w - 2 - innerX - S(72), S(60)),
                    Size = new Size(S(72), S(16)),
                    UseMnemonic = false
                };

                _lblCpuRpmLive = new Label
                {
                    Text = "",
                    ForeColor = AccentBlue,
                    Font = UiFonts.Semibold85,
                    Location = new Point(innerX, S(88)),
                    Size = new Size(innerW / 2 - S(4), S(18)),
                    UseMnemonic = false
                };
                _lblGpuRpmLive = new Label
                {
                    Text = "",
                    ForeColor = AccentGreen,
                    Font = UiFonts.Semibold85,
                    TextAlign = ContentAlignment.TopRight,
                    Location = new Point(innerX + innerW / 2 + S(4), S(88)),
                    Size = new Size(innerW / 2 - S(4), S(18)),
                    UseMnemonic = false
                };

                _pnlFanManual.Controls.AddRange(new Control[]
                {
                    lblFanMan, _lblFanManualVal, _sldFanManual,
                    lblTick0, lblTick100, lblTick150,
                    _lblCpuRpmLive, _lblGpuRpmLive
                });
                _fanSingleCtrls.AddRange(new Control[] { lblFanMan, _lblFanManualVal, _sldFanManual, lblTick0, lblTick100, lblTick150, _lblCpuRpmLive, _lblGpuRpmLive });
                _fanInnerX = innerX; _fanInnerW = innerW;
                _fanLink = FanLink.Get(_settings, _acpi);
                BuildSeparateFanControls(fanTableOk ? tables : null, canEditFans);
                UpdateManualFanLabels();

                _pnlFanCurve = new Panel
                {
                    Location = new Point(1, S(60)),
                    Size = new Size(w - 2, S(120)),
                    BackColor = BgCard,
                    Visible = false
                };

                // Edit the saved curve whenever there is one, not the live tables: "follow the hotter chip" raises them above
                // it, and Auto / Silent (here or in the main window) leave Auto's table there. Showing that table made it look
                // like the user's curve had changed, and Apply then saved it over theirs (tomek #1).
                // A fixed speed no longer replaces the drawn curve either: it has its own slot (TryGetDrawnFanCurve).
                int[] drawnCpu, drawnGpu;
                bool showSaved = _settings.TryGetDrawnFanCurve(out drawnCpu, out drawnGpu);

                int leftLabelW = S(64);
                int colW = (w - leftLabelW - cpad) / 7;
                var lblCpuRow = new Label { Text = L.T("CPU %"), ForeColor = AccentBlue, Font = UiFonts.Semibold85, Location = new Point(innerX, S(25)), AutoSize = true, UseMnemonic = false };
                var lblGpuRow = new Label { Text = L.T("GPU %"), ForeColor = AccentGreen, Font = UiFonts.Semibold85, Location = new Point(innerX, S(83)), AutoSize = true, UseMnemonic = false };
                _pnlFanCurve.Controls.AddRange(new Control[] { lblCpuRow, lblGpuRow });

                for (int i = 0; i < 7; i++)
                {
                    int cx = leftLabelW - 1 + i * colW;
                    string cpuHeader = fanTableOk ? (i == 0 ? ("<" + tables.CpuTemps[0] + "°") : (tables.CpuTemps[i - 1] + "°")) : "--°";
                    string gpuHeader = fanTableOk ? (i == 0 ? ("<" + tables.GpuTemps[0] + "°") : (tables.GpuTemps[i - 1] + "°")) : "--°";
                    int cpuSpeed = showSaved ? drawnCpu[i] : (fanTableOk ? tables.CpuSpeeds[i] : MsiAcpi.MinSafeFanFloor[i]);
                    int gpuSpeed = showSaved ? drawnGpu[i] : (fanTableOk ? tables.GpuSpeeds[i] : MsiAcpi.MinSafeFanFloor[i]);

                    _pnlFanCurve.Controls.Add(new Label { Text = cpuHeader, ForeColor = TextMuted, Font = UiFonts.Regular80, Location = new Point(cx, S(4)), Size = new Size(colW - S(4), S(17)), TextAlign = ContentAlignment.MiddleCenter, UseMnemonic = false });
                    _cpuNum[i] = CreateFanInput(cx, S(22), colW - S(6), cpuSpeed, canEditFans);
                    _pnlFanCurve.Controls.Add(_cpuNum[i]);

                    _pnlFanCurve.Controls.Add(new Label { Text = gpuHeader, ForeColor = TextMuted, Font = UiFonts.Regular80, Location = new Point(cx, S(62)), Size = new Size(colW - S(4), S(17)), TextAlign = ContentAlignment.MiddleCenter, UseMnemonic = false });
                    _gpuNum[i] = CreateFanInput(cx, S(80), colW - S(6), gpuSpeed, canEditFans);
                    _pnlFanCurve.Controls.Add(_gpuNum[i]);
                    int k = i;
                    // Not _chkCurveLock.Visible: that is false while the curve tab is hidden, so refills skipped the copy.
                    _cpuNum[i].ValueChanged += delegate { if (_fanLink == FanLinkState.Separate && _chkCurveLock != null && _chkCurveLock.Checked) _gpuNum[k].Value = _cpuNum[k].Value; };
                }
                BuildCurveLinkControls(canEditFans);

                _btnFanPresets = CreateButton(L.T("Saved curves") + " \u25BE", cpad, S(186), PresetBtnW, S(30));
                _btnFanPresets.Enabled = fanTableOk && _acpi != null && _acpi.CanWrite;   // loading one applies it
                _btnFanPresets.Click += delegate { ShowFanPresetMenu(); };
                _toolTip.SetToolTip(_btnFanPresets, L.F("Save up to {0} curves under your own names and switch between them.", AppSettings.MaxFanPresets));

                _btnApplyFans = CreateButton(L.T("Apply Custom Curves"), cpad + PresetBtnW + S(8), S(186), ApplyBtnW, S(30));
                _btnApplyFans.BackColor = AccentBlue;
                _btnApplyFans.FlatAppearance.BorderColor = AccentBlue;
                _btnApplyFans.Enabled = canEditFans;
                _btnApplyFans.Click += delegate { ApplyFanCurves(); };
                BuildPresetNamePanel(w, cpad);

                _btnResetAuto = CreateButton(L.T("Switch Back to Auto"), cpad, S(186), w - cpad * 2, S(30));
                _btnResetAuto.Enabled = _acpi != null && _acpi.CanWrite;
                _btnResetAuto.Click += delegate
                {
                    if (FanCheckBusy) return;
                    if (_acpi != null && _acpi.CanWrite)
                    {
                        _fanApplyGen++;
                        // Stop "follow the hotter chip" first (MainForm's UpdateFanFollow waits for a running tick),
                        // or a tick could write its raised tables after Auto is restored.
                        CustomFanSettings fanBefore = _settings.GetCustomFanSettings();
                        bool followerStopped = fanBefore.Enabled && _settings.GetExtraBool(FanLink.KeyFollowHotter, false);
                        if (followerStopped)
                        {
                            _settings.ClearCustomFanAutoApply();
                            if (_onChanged != null) _onChanged();
                        }
                        bool autoOk = _acpi.RestoreAutoFanMode(FanMode.Auto);
                        if (!autoOk && followerStopped)
                            _settings.UpdateCustomFanSettings(true, fanBefore.CpuSpeeds, fanBefore.GpuSpeeds);
                        if (autoOk)
                        {
                            _settings.ClearCustomFanAutoApply();
                            string ignoreErr;
                            _settings.Save(out ignoreErr);

                            // Keep the saved curve in the editor (Apply turns it back on); only without one show Auto's table.
                            FanTables restoredTables;
                            if (!HasDrawnCurve() && _acpi.TryReadFanTables(out restoredTables))
                            {
                                for (int i = 0; i < 7; i++)
                                {
                                    _cpuNum[i].Value = Math.Max(0, Math.Min(FanMax, restoredTables.CpuSpeeds[i]));
                                    _gpuNum[i].Value = Math.Max(0, Math.Min(FanMax, restoredTables.GpuSpeeds[i]));
                                }
                                ApplyCurveLock();
                            }
                            int c, g, d;
                            FanMode m;
                            bool cb;
                            if (_acpi.TryReadFanLiveState(out c, out g, out d, out m, out cb))
                            {
                                _liveCpuRpm = c;
                                _liveGpuRpm = g;
                                _liveDutyPct = d;
                                _liveFanMode = m;
                                _liveCoolerBoost = cb;
                            }
                            else
                            {
                                _liveFanMode = FanMode.Auto;
                                _liveCoolerBoost = false;
                            }
                            UpdateManualFanLabels();
                            bool ownTable = _acpi.StockFanTableKnown;
                            _lblFanResult.Text = ownTable
                                ? L.T("Automatic fan control restored — fans will slow down over a few seconds.")
                                : GenericAutoCurveNote(HasDrawnCurve());
                            _lblFanResult.ForeColor = ownTable ? AccentGreen : AccentAmber;
                        }
                        else
                        {
                            _lblFanResult.Text = L.T("Failed to switch back to automatic fan control.");
                            _lblFanResult.ForeColor = AccentAmber;
                        }
                        if (_onChanged != null) _onChanged();
                    }
                };

                _lblFanResult = new Label
                {
                    Text = "",
                    Font = UiFonts.Regular80,
                    ForeColor = fanTableOk ? TextMuted : AccentAmber,
                    Location = new Point(cpad, S(223)),
                    Size = new Size(w - cpad * 2, S(33)),   // two lines: the fan check result needs both in every language
                    UseMnemonic = false
                };

                cardFan.Controls.AddRange(new Control[] { _btnFanTabManual, _btnFanTabCurve, _pnlFanManual, _pnlFanCurve, _btnFanPresets, _btnApplyFans, _btnResetAuto, _pnlPresetName, _lblFanResult });
                SetFanTab(true);
                ApplyFanLinkLayout();
                // First time on this laptop: ask before checking whether the fans can be set separately.
                if (_fanLink == FanLinkState.Unknown && canEditFans &&
                    _settings.GetExtra(FanLink.KeyLinkTried, "") != FanLink.FwId(_acpi))
                {
                    ShowFanCheckPrompt();
                }

                if (_acpi != null)
                {
                    _rpmTimer = new System.Windows.Forms.Timer { Interval = 1500 };
                    _rpmTimer.Tick += delegate { RefreshFanRpmsAsync(); };
                    _rpmTimer.Start();
                }

                body.Controls.Add(cardFan);
                y += cardFan.Height + S(10);
            }

            y += S(2);

            Rectangle wa = (Screen.FromPoint(Cursor.Position) ?? Screen.PrimaryScreen).WorkingArea;
            int maxTotalH = Math.Max(S(240), wa.Height - S(40));
            int desiredTotalH = hdr.Bottom + y + 1;
            if (desiredTotalH > maxTotalH)
            {
                int bodyH = maxTotalH - hdr.Bottom - 1;
                body.Size = new Size(ClientSize.Width - 2, bodyH);
                body.AutoScroll = true;
                Controls.Add(body);
                ClientSize = new Size(ClientSize.Width + SystemInformation.VerticalScrollBarWidth, maxTotalH);
                hdr.Width = ClientSize.Width - 2;
                btnClose.Left = hdr.Width - pad - S(26);
                body.Width = ClientSize.Width - 2;
            }
            else
            {
                body.Size = new Size(ClientSize.Width - 2, y);
                Controls.Add(body);
                ClientSize = new Size(ClientSize.Width, desiredTotalH);
            }
        }

        private void SetWinPowerFeedback(string msg, bool ok)
        {
            Label target = _lblRyzenResult ?? _lblWinPowerStatus;
            if (target != null)
            {
                target.Text = msg;
                target.ForeColor = ok ? AccentGreen : AccentAmber;
            }
        }

        private void ApplyCpuBoost(CpuBoostMode mode)
        {
            bool ok = SystemTuning.SetCpuBoostMode(mode);
            SetWinPowerFeedback(ok ? L.F("CPU Turbo Boost set to {0}.", BoostModeName(mode)) : L.T("Failed to set CPU Turbo Boost."), ok);
            RefreshWinPower();
        }

        private void ApplyWinPower(WindowsPowerMode mode)
        {
            bool ok = SystemTuning.SetWindowsPowerMode(mode);
            SetWinPowerFeedback(ok ? L.F("Windows Power Mode set to {0}.", PowerModeName(mode)) : L.T("Failed to set Windows Power Mode."), ok);
            RefreshWinPower();
        }

        // "Max CPU clock": a No limit button, then one slider for plugged in and one for battery.
        private void BuildMaxClock(Panel card, int w, int cpad, int top)
        {
            var head = new Label { Text = L.T("Max CPU clock:"), ForeColor = TextMuted, Font = UiFonts.Regular83, Location = new Point(cpad, top + S(4)), AutoSize = true, UseMnemonic = false };
            card.Controls.Add(head);
            card.Controls.Add(CreateInfoBadge(cpad + head.PreferredWidth + S(6), top + S(2),
                L.T("The CPU never boosts above this clock. A little below its maximum it runs noticeably cooler for a small loss of speed.") + "\n" +
                L.T("Windows keeps the limit in its active power plan, also after a restart and without M-Helper. Set it back to No limit before you uninstall.")));
            int noneW = Math.Max(S(90), TextRenderer.MeasureText(L.T("No limit"), Font).Width + S(16));
            _btnMaxNone = CreateButton(L.T("No limit"), w - cpad - noneW, top, noneW, S(24));
            _btnMaxNone.Click += delegate { _maxCommit.Stop(); _maxAcMoved = _maxDcMoved = false; ApplyMaxClock(0, 0); };
            card.Controls.Add(_btnMaxNone);

            string[] names = { L.T("Plugged in"), L.T("On battery") };
            int nameW = 0, valW = S(64);
            foreach (string n in names) nameW = Math.Max(nameW, TextRenderer.MeasureText(n, UiFonts.Regular83).Width);
            foreach (string v in new[] { L.T("No limit"), "5900 MHz" }) valW = Math.Max(valW, TextRenderer.MeasureText(v, UiFonts.Semibold90).Width + S(4));
            for (int i = 0; i < 2; i++)
            {
                int ry = top + S(30) + i * S(26);
                bool ac = i == 0;
                card.Controls.Add(new Label { Text = names[i], ForeColor = TextMuted, Font = UiFonts.Regular83, Location = new Point(cpad, ry + S(4)), AutoSize = true, UseMnemonic = false });
                int sx = cpad + nameW + S(4);
                var val = new Label { Text = "", Font = UiFonts.Semibold90, ForeColor = TextMuted, TextAlign = ContentAlignment.TopRight, Location = new Point(w - cpad - valW, ry + S(4)), Size = new Size(valW, S(18)), UseMnemonic = false };
                var sld = new ModernSlider(MaxClockLow, MaxClockNone, MaxClockNone, MaxClockStep, AccentBlue)
                {
                    BackColor = BgCard,
                    Location = new Point(sx, ry),
                    Size = new Size(w - cpad - valW - S(4) - sx, S(24))
                };
                sld.ValueChanged += delegate { if (!_loading) ShowMaxClock(val, sld.Value >= MaxClockNone ? 0 : sld.Value); };
                sld.ValueCommitted += delegate
                {
                    if (_loading) return;
                    if (ac) _maxAcMoved = true; else _maxDcMoved = true;
                    _maxCommit.Stop();
                    _maxCommit.Start();
                };
                card.Controls.AddRange(new Control[] { sld, val });
                if (ac) { _sldMaxAc = sld; _lblMaxAc = val; } else { _sldMaxDc = sld; _lblMaxDc = val; }
            }
            // Arrow keys commit every step: write once the keys rest.
            _maxCommit = new System.Windows.Forms.Timer { Interval = 400 };
            Action commit = delegate
            {
                _maxCommit.Stop();
                int? a = _maxAcMoved ? (int?)(_sldMaxAc.Value >= MaxClockNone ? 0 : _sldMaxAc.Value) : null;
                int? d = _maxDcMoved ? (int?)(_sldMaxDc.Value >= MaxClockNone ? 0 : _sldMaxDc.Value) : null;
                _maxAcMoved = _maxDcMoved = false;
                ApplyMaxClock(a, d);
            };
            _maxCommit.Tick += delegate { if (IsDisposed) _maxCommit.Stop(); else commit(); };
            FormClosing += delegate { if (_maxCommit.Enabled) commit(); };   // closed right after a change
            FormClosed += delegate { _maxCommit.Dispose(); };
        }

        private static void ShowMaxClock(Label val, int mhz)
        {
            val.Text = mhz <= 0 ? L.T("No limit") : mhz + " MHz";
            val.ForeColor = mhz <= 0 ? TextMuted : AccentBlue;
        }

        private void ApplyMaxClock(int? acMhz, int? dcMhz)
        {
            if (!acMhz.HasValue && !dcMhz.HasValue) return;
            bool ok = SystemTuning.SetMaxCpuMhz(acMhz, dcMhz);
            int ac, dc;
            // Read back: what counts is what Windows has now.
            ok = ok && SystemTuning.TryGetMaxCpuMhz(out ac, out dc) && (!acMhz.HasValue || ac == acMhz.Value) && (!dcMhz.HasValue || dc == dcMhz.Value);
            SetWinPowerFeedback(ok ? L.T("Max CPU clock saved.") : L.T("Windows did not accept the max CPU clock."), ok);
            RefreshWinPower();
        }

        private void RefreshMaxClock()
        {
            if (_sldMaxAc == null || _sldMaxAc.IsDragging || _sldMaxDc.IsDragging || _maxCommit.Enabled) return;
            int ac, dc;
            bool has = SystemTuning.TryGetMaxCpuMhz(out ac, out dc);
            _sldMaxAc.Enabled = _sldMaxDc.Enabled = _btnMaxNone.Enabled = has;
            // A value set elsewhere (powercfg) is shown as it is; the slider only sits at the nearest step.
            _sldMaxAc.SetValueSilently(SliderClock(ac));
            _sldMaxDc.SetValueSilently(SliderClock(dc));
            ShowMaxClock(_lblMaxAc, ac);
            ShowMaxClock(_lblMaxDc, dc);
            StyleButton(_btnMaxNone, has && ac == 0 && dc == 0, AccentBlue);
        }

        private static int SliderClock(int mhz)
        {
            if (mhz <= 0) return MaxClockNone;
            return Math.Max(MaxClockLow, Math.Min(MaxClockNone - MaxClockStep, (mhz + MaxClockStep / 2) / MaxClockStep * MaxClockStep));
        }

        // Display names for the enum values (English = the enum name, as before).
        private static string BoostModeName(CpuBoostMode mode)
        {
            switch (mode)
            {
                case CpuBoostMode.Disabled: return L.T("Disabled");
                case CpuBoostMode.Enabled: return L.T("Enabled");
                case CpuBoostMode.Aggressive: return L.T("Aggressive");
                case CpuBoostMode.EfficientEnabled: return L.T("EfficientEnabled");
                case CpuBoostMode.EfficientAggressive: return L.T("EfficientAggressive");
                default: return mode.ToString();
            }
        }

        private static string PowerModeName(WindowsPowerMode mode)
        {
            switch (mode)
            {
                case WindowsPowerMode.BestPowerEfficiency: return L.T("BestPowerEfficiency");
                case WindowsPowerMode.Balanced: return L.T("Balanced");
                case WindowsPowerMode.BestPerformance: return L.T("BestPerformance");
                default: return mode.ToString();
            }
        }

        private void LoadState()
        {
            if (_cats.ShowRyzenTuning && _chkCo != null)
            {
                if (_isIntelMode)
                {
                    IntelSnapshotSettings s = _settings.GetIntelSnapshot();
                    _loading = true;
                    try
                    {
                        _chkCo.Checked = s.Pl1Enabled;
                        _sldCo.SetValueSilently(s.Pl1Watts);
                        _lblCoVal.Text = _sldCo.Value + " W";

                        _chkTdp.Checked = s.Pl2Enabled;
                        _sldTdp.SetValueSilently(s.Pl2Watts);
                        _lblTdpVal.Text = _sldTdp.Value + " W";

                        _chkTemp.Checked = s.TempEnabled;
                        _sldTemp.SetValueSilently(s.TempLimitC);
                        _lblTempVal.Text = _sldTemp.Value + " °C";

                        if (_chkUv != null)
                        {
                            _chkUv.Checked = s.UvEnabled;
                            _chkUvLink.Checked = s.UvLinked;
                            _sldUv.SetValueSilently(s.UvMv);
                            _lblUvVal.Text = _sldUv.Value + " mV";
                            _sldUvCache.SetValueSilently(s.UvLinked ? s.UvMv : s.UvCacheMv);
                            _lblUvCacheVal.Text = _sldUvCache.Value + " mV";
                        }

                        _chkAutoApply.Checked = s.AutoApplyOnStartup;
                    }
                    finally
                    {
                        _loading = false;
                    }

                    if (s.CrashGuardTriggered || _settings.CpuTuneHeld)
                    {
                        _lblRyzenResult.Text = L.T("Auto-apply was turned off: the PC crashed or lost power right after your CPU tuning was applied. Tick it again if the tuning wasn't the cause.");
                        _lblRyzenResult.ForeColor = AccentAmber;
                    }
                }
                else
                {
                    RyzenSnapshotSettings s = _settings.GetSnapshot();
                    _loading = true;
                    try
                    {
                        _chkCo.Checked = s.CoEnabled;
                        // Strix Point: the never-used default (-25) is too bold for a first try.
                        _sldCo.SetValueSilently(_smu.CpuKind == RyzenCpuKind.StrixPoint && !s.CoEnabled ? -10 : s.CoAllCore);
                        _lblCoVal.Text = _sldCo.Value.ToString();

                        _chkTdp.Checked = s.TdpEnabled;
                        _sldTdp.SetValueSilently(s.TdpWatts);
                        _lblTdpVal.Text = _sldTdp.Value + " W";

                        _chkTemp.Checked = s.TempEnabled;
                        _sldTemp.SetValueSilently(s.TempLimitC);
                        _lblTempVal.Text = _sldTemp.Value + " °C";

                        // Strix Point: auto-apply starts unticked until a tuning has been used once.
                        _chkAutoApply.Checked = s.AutoApplyOnStartup
                            && (_smu.CpuKind != RyzenCpuKind.StrixPoint || s.CoEnabled || s.TdpEnabled || s.TempEnabled);
                    }
                    finally
                    {
                        _loading = false;
                    }

                    if (s.CrashGuardTriggered || _settings.CpuTuneHeld)
                    {
                        _lblRyzenResult.Text = L.T("Auto-apply was turned off: the PC crashed or lost power right after your CPU tuning was applied. Tick it again if the tuning wasn't the cause.");
                        _lblRyzenResult.ForeColor = AccentAmber;
                    }
                }
            }

            if (_cats.ShowWindowsPower)
            {
                RefreshWinPower();
            }
        }

        private void LoadPreset(bool coEn, int co, bool tdpEn, int tdp, bool tempEn, int temp, string customNote)
        {
            if (_chkCo == null) return;
            _loading = true;
            try
            {
                _chkCo.Checked = coEn;
                _sldCo.SetValueSilently(co);
                _lblCoVal.Text = _isIntelMode ? (_sldCo.Value + " W") : _sldCo.Value.ToString();

                _chkTdp.Checked = tdpEn;
                _sldTdp.SetValueSilently(tdp);
                _lblTdpVal.Text = _sldTdp.Value + " W";

                _chkTemp.Checked = tempEn;
                _sldTemp.SetValueSilently(temp);
                _lblTempVal.Text = _sldTemp.Value + " °C";
            }
            finally
            {
                _loading = false;
            }

            _lblRyzenResult.Text = customNote ?? (_isIntelMode
                ? L.T("Preset loaded — click 'Apply Intel Tuning' to write power & temp limits.")
                : L.T("Preset loaded — click 'Apply Ryzen Tuning' to send to SMU."));
            _lblRyzenResult.ForeColor = AccentBlue;
        }

        private void RunPawnIoInstall()
        {
            if (_btnInstallPawn == null || _installingPawnIo) return;
            _installingPawnIo = true;
            _btnInstallPawn.Enabled = false;
            _btnInstallPawn.Text = L.T("Installing...");
            _lblPawnStatus.ForeColor = AccentBlue;
            _lblPawnStatus.Text = L.T("Downloading pinned PawnIO v2.2.0...");

            ThreadPool.QueueUserWorkItem(delegate
            {
                string err = RyzenSmuController.InstallPawnIo(msg =>
                {
                    if (!IsDisposed && IsHandleCreated)
                    {
                        try { BeginInvoke((Action)(() => { if (!IsDisposed && _lblPawnStatus != null) _lblPawnStatus.Text = msg; })); } catch { }
                    }
                });

                if (!IsDisposed && IsHandleCreated)
                {
                    try
                    {
                        BeginInvoke((Action)(() =>
                        {
                            _installingPawnIo = false;
                            if (IsDisposed || _lblPawnStatus == null) return;

                            if (err == null)
                            {
                                string ver = RyzenSmuController.GetInstalledPawnIoVersion() ?? L.T("installed");
                                _lblPawnStatus.Text = L.F("PawnIO v{0} (WHQL-signed, HVCI safe) — Ready", ver);
                                _lblPawnStatus.ForeColor = AccentGreen;
                                _btnInstallPawn.Visible = false;
                                _lblRyzenResult.Text = _isIntelMode
                                    ? L.T("PawnIO installed & verified! You can apply Intel Watt & Temp limits now.")
                                    : L.T("PawnIO installed & verified! You can apply Ryzen CO & TDP tuning now.");
                                _lblRyzenResult.ForeColor = AccentGreen;
                            }
                            else
                            {
                                _lblPawnStatus.Text = L.T("PawnIO install failed");
                                _lblPawnStatus.ForeColor = AccentAmber;
                                _lblRyzenResult.Text = err;
                                _lblRyzenResult.ForeColor = AccentAmber;
                                _btnInstallPawn.Text = L.T("Retry Install");
                                _btnInstallPawn.Enabled = true;
                            }
                        }));
                    }
                    catch
                    {
                        _installingPawnIo = false;
                    }
                }
                else
                {
                    _installingPawnIo = false;
                }
            });
        }

        private Button _btnApplyRyzen;
        private bool _ryzenApplying;   // a mode round trip (~2 s) runs in the background

        private void ApplyRyzenTuning()
        {
            if (_chkCo == null || _ryzenApplying) return;

            // A box that was on and is now off: send the normal value back, or the CPU keeps the old one until a restart.
            RyzenSnapshotSettings before = _settings.GetSnapshot();
            bool undoCo = before.CoEnabled && !_chkCo.Checked;
            bool undoTdp = before.TdpEnabled && !_chkTdp.Checked;
            bool undoTemp = before.TempEnabled && !_chkTemp.Checked;
            bool anyOn = _chkCo.Checked || _chkTdp.Checked || _chkTemp.Checked;

            if (!anyOn && !undoCo && !undoTdp && !undoTemp)
            {
                if (_smu != null) _smu.StopLimitWatch("stopped: Apply with nothing ticked");
                if (!_chkAutoApply.Checked)
                {
                    _settings.UpdateRyzenPreferences(false, false, _sldCo.Value, false, _sldTdp.Value, false, _sldTemp.Value);
                    string disErr;
                    if (_settings.Save(out disErr))
                    {
                        _lblRyzenResult.Text = L.T("Auto-apply disabled; check CO, TDP, or Temp to apply SMU values.");
                        _lblRyzenResult.ForeColor = TextMuted;
                    }
                    else
                    {
                        _lblRyzenResult.Text = L.F("Failed to save settings: {0}", disErr);
                        _lblRyzenResult.ForeColor = AccentAmber;
                    }
                    return;
                }

                _lblRyzenResult.Text = L.T("Check at least one option (CO, TDP, or Temp) to apply.");
                _lblRyzenResult.ForeColor = AccentAmber;
                return;
            }

            int? co = _chkCo.Checked ? (int?)_sldCo.Value : (undoCo ? (int?)0 : null);
            int? tdp = _chkTdp.Checked ? (int?)_sldTdp.Value : null;
            int? temp = _chkTemp.Checked ? (int?)_sldTemp.Value : (undoTemp ? (int?)_smu.StockTempC : null);

            var set = new RyzenSnapshotSettings
            {
                CoEnabled = _chkCo.Checked, CoAllCore = _sldCo.Value,
                TdpEnabled = _chkTdp.Checked, TdpWatts = _sldTdp.Value,
                TempEnabled = _chkTemp.Checked, TempLimitC = _sldTemp.Value,
                AutoApplyOnStartup = _chkAutoApply.Checked
            };
            if (!undoTdp) { SaveRyzenApply(set, SendRyzen(co, tdp, temp), false, true, undoCo, undoTemp)(); return; }

            // The power limit has no normal value to send: a mode round trip makes the firmware send its own again. Done
            // first, so the firmware's mode change can't overwrite the CO / temperature limit. In the background: it takes ~2 s.
            // Without the stop the watch would see the laptop's own limit come back and send the old one again.
            if (_smu != null) _smu.StopLimitWatch("stopped: power limit unticked");
            _ryzenApplying = true;
            _btnApplyRyzen.Enabled = false;
            _lblRyzenResult.Text = L.T("Applying...");
            _lblRyzenResult.ForeColor = TextMuted;
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool cycled = false;
                RyzenApplyResult res;
                try
                {
                    try { cycled = _acpi != null && _acpi.CyclePerformanceMode(); } catch { }
                    // Let the firmware finish its own mode-change writes before CO / temperature go on top.
                    if (cycled && (co.HasValue || temp.HasValue)) Thread.Sleep(1000);
                    res = SendRyzen(co, tdp, temp);
                }
                catch (Exception ex) { res = new RyzenApplyResult { Ok = false, Summary = ex.Message }; }
                Action show = SaveRyzenApply(set, res, true, cycled, undoCo, undoTemp);   // also when the window was closed meanwhile
                try
                {
                    if (!IsDisposed && IsHandleCreated)
                        BeginInvoke((Action)(() => { _ryzenApplying = false; if (!IsDisposed) show(); }));
                }
                catch { }
            });
        }

        private RyzenApplyResult SendRyzen(int? co, int? tdp, int? temp)
        {
            return co.HasValue || tdp.HasValue || temp.HasValue
                ? _settings.ApplyWithCrashGuard(_smu, co, tdp, temp)
                : new RyzenApplyResult { Ok = true, Summary = "" };
        }

        // set: the boxes and sliders as they were when Apply was pressed. Saves on any thread; the returned action shows the
        // result (UI thread).
        private Action SaveRyzenApply(RyzenSnapshotSettings set, RyzenApplyResult res, bool undoTdp, bool cycled, bool undoCo, bool undoTemp)
        {
            // Nothing reached the CPU (another tool was using it, driver not ready): what was unticked is still on there.
            // Saved as still on, so the next Apply sends the normal value again.
            bool notSent = !res.Ok && !res.AnythingApplied;
            bool anyOn = set.CoEnabled || set.TdpEnabled || set.TempEnabled;
            if (undoTdp)
            {
                if (cycled)
                    res.Summary = (res.Summary + " " + L.T("Power limit: back to the laptop's own")).Trim();
                else
                {
                    res.Ok = false;
                    res.Summary = (res.Summary + " " + L.T("The power limit stays until you switch the performance mode or restart Windows.")).Trim();
                }
            }
            if (undoTemp && res.Ok)
                res.Summary = res.Summary.Replace("Temp=" + _smu.StockTempC + "C", L.F("Temp limit: back to {0}C (AMD's maximum)", _smu.StockTempC));

            bool enableAuto = set.AutoApplyOnStartup && res.Ok && anyOn;
            _settings.UpdateRyzenPreferences(
                enableAuto,
                set.CoEnabled || (undoCo && notSent), set.CoAllCore,
                set.TdpEnabled, set.TdpWatts,
                set.TempEnabled || (undoTemp && notSent), set.TempLimitC);

            string saveErr;
            bool saved = _settings.Save(out saveErr);
            return () => ShowRyzenApply(set, res, enableAuto, anyOn, saved, saveErr);
        }

        private void ShowRyzenApply(RyzenSnapshotSettings set, RyzenApplyResult res, bool enableAuto, bool anyOn, bool saved, string saveErr)
        {
            _btnApplyRyzen.Enabled = true;
            // Not kept: a failed apply, or nothing ticked any more (nothing to re-apply at startup).
            if (set.AutoApplyOnStartup && !enableAuto)
            {
                _loading = true;
                _chkAutoApply.Checked = false;
                _loading = false;
            }

            if (!res.Ok)
            {
                _lblRyzenResult.Text = res.Summary;
                _lblRyzenResult.ForeColor = AccentAmber;
            }
            else if (!saved)
            {
                _lblRyzenResult.Text = L.F("Applied ({0}), but settings save failed: {1}", res.Summary, saveErr);
                _lblRyzenResult.ForeColor = AccentAmber;
            }
            else
            {
                SetAppliedMessage(res.Summary, enableAuto, anyOn);
            }
        }

        private void ApplyIntelTuning()
        {
            if (_chkCo == null) return;

            bool uvChecked = _chkUv != null && _chkUv.Checked;
            bool anyOn = _chkCo.Checked || _chkTdp.Checked || _chkTemp.Checked || uvChecked;
            bool hasOurs = _settings.IntelHasOurs(_intel);   // something M-Helper set may still be in the CPU
            // A box that was on and is now off, but the laptop's own value isn't known (set by an older version of M-Helper).
            IntelSnapshotSettings before = _settings.GetIntelSnapshot();
            bool unsure = (before.Pl1Enabled && !_chkCo.Checked && !_intel.Baseline.KnowsStock(IntelBaseline.Pl1))
                || (before.Pl2Enabled && !_chkTdp.Checked && !_intel.Baseline.KnowsStock(IntelBaseline.Pl2))
                || (before.TempEnabled && !_chkTemp.Checked && !_intel.Baseline.KnowsStock(IntelBaseline.Temp))
                || (before.UvEnabled && before.UvMv != 0 && !uvChecked && !_intel.Baseline.KnowsStock(IntelBaseline.UvCore));
            if (!anyOn && !hasOurs)
            {
                _intelWantPl1 = _intelWantPl2 = _intelWantTemp = null;
                if (!_chkAutoApply.Checked)
                {
                    _settings.UpdateIntelPreferences(false, false, _sldCo.Value, false, _sldTdp.Value, false, _sldTemp.Value);
                    if (_sldUv != null) _settings.UpdateIntelUndervolt(false, _sldUv.Value, _sldUvCache.Value, _chkUvLink.Checked);
                    string disErr;
                    if (_settings.Save(out disErr))
                    {
                        _lblRyzenResult.Text = unsure
                            ? L.T("Unticked limits may stay on until you restart Windows.")
                            : L.T("Auto-apply disabled; check PL1, PL2, or Temp to apply Intel limits.");
                        _lblRyzenResult.ForeColor = TextMuted;
                    }
                    else
                    {
                        _lblRyzenResult.Text = L.F("Failed to save settings: {0}", disErr);
                        _lblRyzenResult.ForeColor = AccentAmber;
                    }
                    return;
                }

                _lblRyzenResult.Text = L.T("Check at least one option (PL1, PL2, Temp or Undervolt) to apply.");
                _lblRyzenResult.ForeColor = AccentAmber;
                return;
            }

            IntelApplyResult res = _settings.ApplyIntelWithCrashGuard(
                _intel,
                _chkCo.Checked ? (int?)_sldCo.Value : null,
                _chkTdp.Checked ? (int?)_sldTdp.Value : null,
                _chkTemp.Checked ? (int?)_sldTemp.Value : null,
                uvChecked ? (int?)_sldUv.Value : null,
                uvChecked ? (int?)(_chkUvLink.Checked ? _sldUv.Value : _sldUvCache.Value) : null);

            _uvReadIn = 0;   // show the new offset on the next live tick

            // Undervolt blocked by the BIOS/CPU: untick it so auto-apply doesn't retry it on every boot.
            if (res.UndervoltBlocked && _chkUv != null)
            {
                _loading = true;
                _chkUv.Checked = false;
                _loading = false;
                uvChecked = false;
            }

            // The BIOS refused some limits but the others applied: untick the refused ones (they would fail on
            // every boot too) and keep auto-apply on for the rest.
            bool usable = res.Ok || res.PartlyApplied;
            if (res.PartlyApplied)
            {
                _loading = true;
                if (res.TempBlocked) _chkTemp.Checked = false;
                if (res.PowerLimitsBlocked) { _chkCo.Checked = false; _chkTdp.Checked = false; }
                _loading = false;
            }

            // PL2 below PL1 is raised to PL1 by the CPU: show and remember the PL2 actually written, or the live
            // poll reports "Something changed your limits again".
            if (res.EffectivePl2W.HasValue && _chkTdp.Checked)
            {
                _sldTdp.SetValueSilently(res.EffectivePl2W.Value);
                _lblTdpVal.Text = _sldTdp.Value + " W";
                _intelWantPl2 = res.EffectivePl2W;
            }

            bool enableAuto = _chkAutoApply.Checked && usable && anyOn;
            if (_chkAutoApply.Checked && !enableAuto)
            {
                _loading = true;
                _chkAutoApply.Checked = false;
                _loading = false;
            }

            _settings.UpdateIntelPreferences(
                enableAuto,
                _chkCo.Checked, _sldCo.Value,
                _chkTdp.Checked, _sldTdp.Value,
                _chkTemp.Checked, _sldTemp.Value);
            if (_sldUv != null) _settings.UpdateIntelUndervolt(uvChecked, _sldUv.Value, _sldUvCache.Value, _chkUvLink.Checked);

            string saveErr;
            bool saved = _settings.Save(out saveErr);

            if (!usable)
            {
                _lblRyzenResult.Text = res.Summary;
                _lblRyzenResult.ForeColor = AccentAmber;
            }
            else if (!saved)
            {
                _lblRyzenResult.Text = L.F("Applied ({0}), but settings save failed: {1}", res.Summary, saveErr);
                _lblRyzenResult.ForeColor = AccentAmber;
            }
            else
            {
                unsure |= res.NotPutBack;
                if (res.Summary.Length > 0) SetAppliedMessage(res.PartlyApplied ? res.AppliedText : res.Summary, enableAuto, anyOn);
                else if (unsure) _lblRyzenResult.Text = "";
                else SetAppliedMessage(L.T("the laptop's own limits"), enableAuto, anyOn);   // ours were already gone
                if (unsure)
                {
                    _lblRyzenResult.Text = (_lblRyzenResult.Text + " " + L.T("Unticked limits may stay on until you restart Windows.")).Trim();
                    _lblRyzenResult.ForeColor = AccentAmber;
                }
                if (res.PartlyApplied) _lblRyzenResult.Text += " " + res.RefusedText;
                if (res.UndervoltBlocked || res.PartlyApplied) _lblRyzenResult.ForeColor = AccentAmber;
            }

            // Remember what was applied so the live poll can tell when something else resets it.
            if (usable)
            {
                if (res.Ok && res.PowerLimitsChanged && saved) _lblRyzenResult.Text += " " + L.T(IntelApplyResult.HwinfoHint);
                _intelWantPl1 = _chkCo.Checked ? (int?)_sldCo.Value : null;
                _intelWantPl2 = _chkTdp.Checked ? (res.EffectivePl2W ?? (int?)_sldTdp.Value) : null;
                _intelWantTemp = _chkTemp.Checked ? (int?)_sldTemp.Value : null;
                _intelResetShown = false;
            }
        }

        private int? _intelWantPl1, _intelWantPl2, _intelWantTemp;
        private bool _intelResetShown;

        /// <summary>Non-null when the registers no longer hold what M-Helper applied (another app or the firmware changed them).</summary>
        private string DescribeIntelReset(IntelMsrDiagnostics d)
        {
            var parts = new List<string>();
            if (_intelWantPl1.HasValue && Math.Abs(d.Pl1Watts - _intelWantPl1.Value) > 1.5)
                parts.Add(L.FI("PL1 is {0:F0} W", d.Pl1Watts));
            if (_intelWantPl2.HasValue && Math.Abs(d.Pl2Watts - _intelWantPl2.Value) > 1.5)
                parts.Add(L.FI("PL2 is {0:F0} W", d.Pl2Watts));
            if (_intelWantTemp.HasValue && d.TjMaxC > 0 && d.EffectiveTempLimitC != Math.Max(IntelMsrController.MinTempC, Math.Min(_intelWantTemp.Value, d.TjMaxC)))
                parts.Add(L.FI("temp limit is {0}°C", d.EffectiveTempLimitC));
            if (parts.Count == 0) return null;
            return L.F("Something changed your limits again ({0}). Close other tuning apps (ThrottleStop, XTU) or check the laptop's power mode, then Apply again.", string.Join(", ", parts.ToArray()));
        }

        // anyOn: something is ticked, so there is something to keep after a reboot.
        private void SetAppliedMessage(string summary, bool autoApply, bool anyOn)
        {
            string tail;
            Color color = AccentGreen;
            if (!anyOn)
                tail = "";
            else if (!autoApply)
                tail = L.T("Not kept after a reboot (tick Auto-apply to keep it).");
            else if (StartupTask.IsEnabled())
                tail = L.T("Kept after reboot and sleep (60 s safety check).");
            else
            {
                tail = L.T("To keep it after a reboot, turn on Run on Startup in the main window.");
                color = AccentAmber;
            }
            _lblRyzenResult.Text = L.F("Applied: {0}. {1}", summary, tail).TrimEnd();
            _lblRyzenResult.ForeColor = color;
        }

        private static string IntelLimitsText(IntelMsrDiagnostics d, double mmioPl1, double mmioPl2)
        {
            // The CPU obeys the lower of MSR 0x610 and the firmware's MMIO copy; show the one that actually wins.
            double pl1 = mmioPl1 > 0 ? Math.Min(d.Pl1Watts, mmioPl1) : d.Pl1Watts;
            double pl2 = mmioPl2 > 0 ? Math.Min(d.Pl2Watts, mmioPl2) : d.Pl2Watts;
            bool capped = pl1 + 0.5 < d.Pl1Watts || pl2 + 0.5 < d.Pl2Watts;
            return capped
                ? L.FI("Limits now: PL1 {0:F0} W · PL2 {1:F0} W · {2}°C (power mode cap)", pl1, pl2, d.EffectiveTempLimitC)
                : L.FI("Limits now: PL1 {0:F0} W · PL2 {1:F0} W · {2}°C", pl1, pl2, d.EffectiveTempLimitC);
        }

        private void StartIntelLiveTimer()
        {
            if (_intel == null) return;
            _intel.TryReadLivePower(out _intelLiveW, out _intelLiveBits); // baseline sample
            _intelLiveTimer = new System.Windows.Forms.Timer { Interval = 1500 };
            _intelLiveTimer.Tick += delegate { RefreshIntelLive(); };
            _intelLiveTimer.Start();
        }

        private double _intelLiveW;
        private uint _intelLiveBits;

        private void ShowActiveUv(bool ok, int core, int cache)
        {
            _lblUvActive.Text = !ok ? L.T("Active in the CPU now: can't be read")
                : core == cache ? L.FI("Active in the CPU now: {0} mV", core)
                : L.FI("Active in the CPU now: core {0} mV · cache {1} mV", core, cache);
        }

        private void RefreshIntelLive()
        {
            if (_intelLiveBusy || _intel == null || IsDisposed) return;
            _intelLiveBusy = true;
            // Every 6 s only: reading it goes through the same mailbox other undervolt tools write to.
            bool readUv = _lblUvActive != null && _uvReadIn-- <= 0;
            if (readUv) _uvReadIn = 3;
            ThreadPool.QueueUserWorkItem(delegate
            {
                double watts; uint bits;
                int uvCore = 0, uvCache = 0;
                bool uvOk = false;
                bool ok = false;
                IntelMsrDiagnostics diag = null;
                double mPl1 = 0, mPl2 = 0;
                try
                {
                    ok = _intel.TryReadLivePower(out watts, out bits);
                    diag = _intel.ReadDiagnostics();
                    string uvErr;
                    if (readUv) uvOk = _intel.TryReadVoltageOffsets(out uvCore, out uvCache, out uvErr);
                    if (ok) { _intelLiveW = watts; _intelLiveBits = bits; }
                    double m1, m2; bool m1On, m2On; ulong mRaw; string mErr;
                    if (_intel.TryReadMmioPowerLimits(out m1, out m1On, out m2, out m2On, out mRaw, out mErr))
                    {
                        if (m1On) mPl1 = m1;
                        if (m2On) mPl2 = m2;
                    }
                }
                catch { }
                try
                {
                    if (IsDisposed || !IsHandleCreated) { _intelLiveBusy = false; return; }
                    BeginInvoke((Action)(() =>
                    {
                        _intelLiveBusy = false;
                        if (IsDisposed || _lblIntelLive == null) return;
                        if (ok)
                        {
                            string reason = IntelMsrController.DescribeLimitReason(_intelLiveBits);
                            _lblIntelLive.Text = reason != null
                                ? L.FI("Using {0:F0} W · {1}", _intelLiveW, L.T(reason))
                                : L.FI("Using {0:F0} W", _intelLiveW);
                            _lblIntelLive.ForeColor = reason == "temp limit" ? AccentAmber : AccentBlue;
                        }
                        if (readUv) ShowActiveUv(uvOk, uvCore, uvCache);
                        if (diag != null && diag.Ok && !diag.PowerLimitLocked && !_installingPawnIo)
                            _lblPawnStatus.Text = IntelLimitsText(diag, mPl1, mPl2);
                        if (diag != null && diag.Ok && !_intelResetShown)
                        {
                            string reset = DescribeIntelReset(diag);
                            if (reset != null)
                            {
                                _intelResetShown = true;
                                _lblRyzenResult.Text = reset;
                                _lblRyzenResult.ForeColor = AccentAmber;
                            }
                        }
                    }));
                }
                catch { _intelLiveBusy = false; }
            });
        }

        private void RefreshWinPower()
        {
            if (_btnBoostOff == null) return;
            CpuBoostMode b = SystemTuning.GetCpuBoostMode();
            StyleButton(_btnBoostOff, b == CpuBoostMode.Disabled, AccentGreen);
            StyleButton(_btnBoostEff, b == CpuBoostMode.EfficientEnabled || b == CpuBoostMode.EfficientAggressive, AccentBlue);
            StyleButton(_btnBoostAgg, b == CpuBoostMode.Aggressive || b == CpuBoostMode.Enabled, AccentRed);

            WindowsPowerMode p = SystemTuning.GetWindowsPowerMode();
            StyleButton(_btnPwrEff, p == WindowsPowerMode.BestPowerEfficiency, AccentGreen);
            StyleButton(_btnPwrBal, p == WindowsPowerMode.Balanced, AccentBlue);
            StyleButton(_btnPwrPerf, p == WindowsPowerMode.BestPerformance, AccentRed);
            RefreshMaxClock();
        }

        private void UpdateManualFanLabels()
        {
            CustomFanSettings fixedSpeed;
            if (_lblFanManualVal != null && _sldFanManual != null)
            {
                if (_sldFanManual.IsDragging || _fanKeyInput)
                {
                    int val = _sldFanManual.Value;
                    Color accent = val >= 135 ? AccentRed : (val > 100 ? AccentAmber : AccentBlue);
                    _sldFanManual.SetAccentColor(accent);
                    _lblFanManualVal.ForeColor = accent;
                    _lblFanManualVal.Text = val > 100
                        ? L.F("Manual: {0}% (Boost)", val)
                        : L.F("Manual: {0}%", val);
                }
                else if (_liveCoolerBoost)
                {
                    _sldFanManual.SetValueSilently(FanMax);
                    _sldFanManual.SetAccentColor(AccentRed);
                    _lblFanManualVal.ForeColor = AccentRed;
                    _lblFanManualVal.Text = L.T("Cooler Boost (Max)");
                }
                else if (_liveFanMode == FanMode.Auto)
                {
                    int shown = _liveDutyPct >= 0
                        ? Math.Max(0, Math.Min(FanMax, _liveDutyPct))
                        : _sldFanManual.Value;
                    _sldFanManual.SetValueSilently(shown);
                    _sldFanManual.SetAccentColor(AccentGreen);
                    _lblFanManualVal.ForeColor = AccentGreen;
                    _lblFanManualVal.Text = L.F("Auto ({0}%)", shown);
                }
                else if (_liveFanMode == FanMode.Silent)
                {
                    int shown = _liveDutyPct >= 0
                        ? Math.Max(0, Math.Min(FanMax, _liveDutyPct))
                        : _sldFanManual.Value;
                    _sldFanManual.SetValueSilently(shown);
                    _sldFanManual.SetAccentColor(AccentGreen);
                    _lblFanManualVal.ForeColor = AccentGreen;
                    _lblFanManualVal.Text = L.F("Silent ({0}%)", shown);
                }
                else if (!FixedSpeedActive(fixedSpeed = _settings.GetCustomFanSettings()))
                {
                    // A drawn curve (or a table set outside M-Helper): no fixed speed to show, so follow the fan.
                    if (_liveDutyPct >= 0) _sldFanManual.SetValueSilently(Math.Min(FanMax, _liveDutyPct));
                    _sldFanManual.SetAccentColor(AccentBlue);
                    _lblFanManualVal.ForeColor = AccentBlue;
                    _lblFanManualVal.Text = CurveSpeedText(_liveDutyPct);
                }
                else
                {
                    // The saved speed, not what the slider was left at: Cooler Boost and Auto move it too.
                    _sldFanManual.SetValueSilently(Math.Max(fixedSpeed.CpuSpeeds[0], fixedSpeed.GpuSpeeds[0]));
                    int val = _sldFanManual.Value;
                    Color accent = val >= 135 ? AccentRed : (val > 100 ? AccentAmber : AccentBlue);
                    _sldFanManual.SetAccentColor(accent);
                    _lblFanManualVal.ForeColor = accent;
                    _lblFanManualVal.Text = val > 100
                        ? L.F("Manual: {0}% (Boost)", val)
                        : L.F("Manual: {0}%", val);
                }
            }
            if (_fanLink == FanLinkState.Separate && _sldFanCpu != null)
            {
                UpdateSepFanLabel(_sldFanCpu, _lblFanCpuVal, "CPU fan", _liveDutyPct, _liveCpuRpm, AccentBlue);
                UpdateSepFanLabel(_sldFanGpu, _lblFanGpuVal, "GPU fan", _liveGpuDutyPct, _liveGpuRpm, AccentGreen);
            }
            if (_btnResetAuto != null)
            {
                bool autoActive = _liveFanMode == FanMode.Auto && !_liveCoolerBoost;
                _btnResetAuto.Text = autoActive ? L.T("Auto Fan Control (Active)") : L.T("Switch Back to Auto");
                StyleButton(_btnResetAuto, autoActive, AccentGreen);
            }
            if (_lblCpuRpmLive != null)
            {
                _lblCpuRpmLive.Text = L.F("CPU Fan: {0}", _liveCpuRpm >= 0 ? (_liveCpuRpm + " RPM") : "-- RPM");
            }
            if (_lblGpuRpmLive != null)
            {
                _lblGpuRpmLive.Text = L.F("GPU Fan: {0}", _liveGpuRpm >= 0 ? (_liveGpuRpm + " RPM") : "-- RPM");
            }
        }

        private void RefreshFanRpmsAsync()
        {
            if (_acpi == null || IsDisposed || !IsHandleCreated) return;
            if (Interlocked.CompareExchange(ref _rpmReadInFlight, 1, 0) != 0) return;
            int gen = _fanApplyGen;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    int c, g, duty;
                    FanMode fm;
                    bool cb;
                    if (_acpi.TryReadFanLiveState(out c, out g, out duty, out fm, out cb) && !IsDisposed && IsHandleCreated)
                    {
                        byte? gd = _fanLink == FanLinkState.Separate ? _acpi.ReadEc(MsiAcpi.RegGpuFanLiveDuty) : null;
                        int gduty = gd.HasValue ? gd.Value : -1;
                        try
                        {
                            BeginInvoke((Action)(() =>
                            {
                                // A fan write happened after this read started: it may show the old state.
                                if (IsDisposed || gen != _fanApplyGen) return;
                                _liveCpuRpm = c;
                                _liveGpuRpm = g;
                                _liveDutyPct = duty;
                                _liveGpuDutyPct = gduty;
                                _liveFanMode = fm;
                                _liveCoolerBoost = cb;
                                UpdateManualFanLabels();
                            }));
                        }
                        catch { }
                    }
                }
                finally
                {
                    Interlocked.Exchange(ref _rpmReadInFlight, 0);
                }
            });
        }

        /// <summary>A drawn curve is saved (kept even while a fixed speed or Auto is in use).</summary>
        private bool HasDrawnCurve()
        {
            int[] c, g;
            return _settings.TryGetDrawnFanCurve(out c, out g);
        }

        /// <summary>The fans run the drawn curve now (not Auto, not a fixed speed).</summary>
        private static bool DrawnCurveActive(CustomFanSettings fs)
        {
            return fs.Enabled && fs.CpuSpeeds != null && fs.GpuSpeeds != null &&
                   !(FanLink.IsManualSpeed(fs.CpuSpeeds) && FanLink.IsManualSpeed(fs.GpuSpeeds));
        }

        /// <summary>A fixed speed from the manual slider is the saved setting (slot 0 holds it, see FanLink.IsManualSpeed).</summary>
        private static bool FixedSpeedActive(CustomFanSettings fs)
        {
            return fs.Enabled && fs.CpuSpeeds != null && fs.GpuSpeeds != null && !DrawnCurveActive(fs);
        }

        /// <summary>Label while the fans run a curve: "Custom Curve (45%)", without the number if it can't be read.</summary>
        private string CurveSpeedText(int duty)
        {
            string name = _liveFanMode == FanMode.Advanced ? L.T("Custom Curve") : L.T("Auto");
            return duty >= 0 ? name + " (" + Math.Min(FanMax, duty) + "%)" : name;
        }

        /// <summary>
        /// Auto on a laptop whose own Auto table M-Helper never read: the EC runs a generic table. Used to say "restart to
        /// get its own curve back", which users read as "your curve applies after a restart", and a restart may not
        /// bring the table back on every EC (tomek #1).
        /// </summary>
        internal static string GenericAutoCurveNote(bool drawnCurveKept)
        {
            return drawnCurveKept
                ? L.T("Generic fan curve in use. Your custom curve is kept.")
                : L.T("Generic fan curve in use (this laptop's own is unknown).");
        }

        internal void SetFanTab(bool manualMode)
        {
            _fanManualMode = manualMode;
            if (_pnlFanManual != null) _pnlFanManual.Visible = manualMode;
            if (_pnlFanCurve != null) _pnlFanCurve.Visible = !manualMode;
            if (_btnFanTabManual != null) StyleButton(_btnFanTabManual, manualMode, AccentBlue);
            if (_btnFanTabCurve != null) StyleButton(_btnFanTabCurve, !manualMode, AccentBlue);
            if (_btnApplyFans != null)
            {
                _btnApplyFans.Visible = !manualMode;
                if (_btnFanPresets != null) _btnFanPresets.Visible = !manualMode;
                if (manualMode) HidePresetNamePanel();
                if (!manualMode)
                {
                    _btnApplyFans.Text = L.T("Apply Custom Curves");
                    StyleButton(_btnApplyFans, true, AccentBlue);
                }
            }
            if (!manualMode) ApplyCurveLock();
            if (_btnResetAuto != null)
            {
                if (manualMode)
                {
                    _btnResetAuto.Location = new Point(_fanCpad, S(186));
                    _btnResetAuto.Size = new Size(_fanCardW - _fanCpad * 2, S(30));
                }
                else
                {
                    int autoX = _fanCpad + PresetBtnW + ApplyBtnW + S(16);
                    _btnResetAuto.Location = new Point(autoX, S(186));
                    _btnResetAuto.Size = new Size(_fanCardW - _fanCpad - autoX, S(30));
                }
                UiFit.Apply(_btnResetAuto);   // the narrow curve-tab size needs its own text fit
            }
            UpdateManualFanLabels();
            if (_lblFanResult != null)
            {
                if (!_fanTableOk)
                {
                    _lblFanResult.Text = L.T("Fan control unavailable on this laptop.");
                    _lblFanResult.ForeColor = AccentAmber;
                }
                else
                {
                    CustomFanSettings saved = _settings.GetCustomFanSettings();
                    bool savedIdle = HasDrawnCurve() && !DrawnCurveActive(saved);
                    _lblFanResult.Text = manualMode
                        ? L.T("Applies on release (0–100% normal, 101–150% boost). Hover ⓘ for details.")
                        : savedIdle ? L.T("Your saved curve, not in use now. Click Apply Custom Curves to use it.")
                        : L.T("Edit speeds (0–150%) per temp, then click Apply. Hover ⓘ for details.");
                    _lblFanResult.ForeColor = TextMuted;
                }
            }
        }

        private void ApplyManualFanSpeed()
        {
            if (_lblFanResult == null || _sldFanManual == null) return;
            if (_acpi == null || !_acpi.CanWrite)
            {
                _lblFanResult.Text = L.T("EC writes are locked.");
                _lblFanResult.ForeColor = AccentAmber;
                return;
            }

            if (FanCheckBusy) return;
            bool sep = _fanLink == FanLinkState.Separate && _sldFanCpu != null;
            int cpuPct = sep ? _sldFanCpu.Value : _sldFanManual.Value;
            int gpuPct = sep ? _sldFanGpu.Value : _sldFanManual.Value;
            int pct = Math.Max(cpuPct, gpuPct);
            string what = cpuPct == gpuPct ? cpuPct + "%" : L.F("CPU {0}% / GPU {1}%", cpuPct, gpuPct);
            int[] cpu = FanLink.Flat(cpuPct);
            int[] gpu = FanLink.Flat(gpuPct);

            _fanApplyGen++;
            FanApplyResult res = _acpi.ApplyCustomFanSpeeds(cpu, gpu);
            if (res.Ok)
            {
                // With "follow the hotter chip" on, the read-back may already hold raised values: show what was applied.
                FanTables verified = null;
                bool follow = _settings.GetExtraBool(FanLink.KeyFollowHotter, false);
                int[] shownCpu = !follow && _acpi.TryReadFanTables(out verified) ? verified.CpuSpeeds : res.AppliedCpuSpeeds;
                int[] shownGpu = verified != null ? verified.GpuSpeeds : res.AppliedGpuSpeeds;
                // The curve editor keeps the drawn curve: a fixed speed must not end up there and be applied over it.
                int[] drawnCpu, drawnGpu;
                if (_settings.TryGetDrawnFanCurve(out drawnCpu, out drawnGpu)) { shownCpu = drawnCpu; shownGpu = drawnGpu; }

                for (int i = 0; i < 7; i++)
                {
                    _cpuNum[i].Value = Math.Max(0, Math.Min(FanMax, shownCpu[i]));
                    _gpuNum[i].Value = Math.Max(0, Math.Min(FanMax, shownGpu[i]));
                }
                ApplyCurveLock();
                _settings.UpdateCustomFanSettings(true, res.AppliedCpuSpeeds, res.AppliedGpuSpeeds);
                string saveErr;
                bool saved = _settings.Save(out saveErr);

                _liveFanMode = FanMode.Advanced;
                _liveCoolerBoost = false;
                _liveDutyPct = cpuPct;
                _liveGpuDutyPct = gpuPct;
                UpdateManualFanLabels();
                if (!saved)
                {
                    _lblFanResult.Text = L.F("Fans set to {0}, but save failed: {1}", what, saveErr);
                    _lblFanResult.ForeColor = AccentAmber;
                }
                else
                {
                    if (pct < 60)
                        _lblFanResult.Text = L.F("Fans set to {0} & saved (will still speed up if temps get high).", what);
                    else if (pct <= 100)
                        _lblFanResult.Text = L.F("Fans set to {0} & saved (auto-restored on startup/wake).", what);
                    else
                        _lblFanResult.Text = L.F("Fans set to {0} & saved (high-speed range — switch to Extreme if capped).", what);
                    _lblFanResult.ForeColor = AccentGreen;
                }
                RefreshFanRpmsAsync();
                if (_onChanged != null) _onChanged();
            }
            else
            {
                _lblFanResult.Text = res.Message;
                _lblFanResult.ForeColor = AccentAmber;
            }
        }

        private bool ApplyFanCurves()
        {
            if (_lblFanResult == null || FanCheckBusy) return false;
            if (_acpi == null || !_acpi.CanWrite)
            {
                _lblFanResult.Text = L.T("EC writes are locked.");
                _lblFanResult.ForeColor = AccentAmber;
                return false;
            }

            int[] cpu, gpu;
            ReadEditorCurve(out cpu, out gpu);

            _fanApplyGen++;
            FanApplyResult res = _acpi.ApplyCustomFanSpeeds(cpu, gpu);
            if (res.Ok)
            {
                // With "follow the hotter chip" on, the read-back may already hold raised values: show what was applied.
                FanTables verified = null;
                bool follow = _settings.GetExtraBool(FanLink.KeyFollowHotter, false);
                int[] shownCpu = !follow && _acpi.TryReadFanTables(out verified) ? verified.CpuSpeeds : res.AppliedCpuSpeeds;
                int[] shownGpu = verified != null ? verified.GpuSpeeds : res.AppliedGpuSpeeds;

                for (int i = 0; i < 7; i++)
                {
                    _cpuNum[i].Value = Math.Max(0, Math.Min(FanMax, shownCpu[i]));
                    _gpuNum[i].Value = Math.Max(0, Math.Min(FanMax, shownGpu[i]));
                }
                ApplyCurveLock();
                _settings.UpdateCustomFanSettings(true, res.AppliedCpuSpeeds, res.AppliedGpuSpeeds);
                string saveErr;
                bool saved = _settings.Save(out saveErr);

                _liveFanMode = FanMode.Advanced;
                _liveCoolerBoost = false;
                UpdateManualFanLabels();
                if (saved)
                {
                    _lblFanResult.Text = L.T("Custom CPU & GPU fan curves applied & saved (auto-restored on startup/wake).");
                    _lblFanResult.ForeColor = AccentGreen;
                }
                else
                {
                    _lblFanResult.Text = L.F("Custom fan curves applied, but save failed: {0}", saveErr);
                    _lblFanResult.ForeColor = AccentAmber;
                }
                RefreshFanRpmsAsync();
                if (_onChanged != null) _onChanged();
                return saved;
            }
            _lblFanResult.Text = res.Message;
            _lblFanResult.ForeColor = AccentAmber;
            return false;
        }

        // ---- saved curves (tomek #1): keep curves under a name, pick one to load and apply it ----

        private int PresetBtnW { get { return S(124); } }
        private int ApplyBtnW { get { return S(176); } }

        /// <summary>The curve in the editor. "Same curve for both fans": the GPU uses the CPU values whatever its boxes hold.</summary>
        private void ReadEditorCurve(out int[] cpu, out int[] gpu)
        {
            bool curveLock = _fanLink == FanLinkState.Separate && _chkCurveLock != null && _chkCurveLock.Checked;
            cpu = new int[7];
            gpu = new int[7];
            for (int i = 0; i < 7; i++)
            {
                cpu[i] = (int)_cpuNum[i].Value;
                gpu[i] = curveLock ? cpu[i] : (int)_gpuNum[i].Value;
            }
        }

        private static bool SameSpeeds(int[] a, int[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        private void ShowCurveTabHint()
        {
            if (_lblFanResult == null || _fanManualMode) return;
            _lblFanResult.Text = L.T("Edit speeds (0–150%) per temp, then click Apply. Hover ⓘ for details.");
            _lblFanResult.ForeColor = TextMuted;
        }

        private void ShowFanPresetMenu()
        {
            if (FanCheckBusy || _btnFanPresets == null) return;
            HidePresetNamePanel();
            if (_presetMenu != null) _presetMenu.Dispose();
            _presetMenu = new ModernDarkMenuStrip();

            List<AppSettings.FanPreset> presets = _settings.GetFanPresets();
            int[] curCpu, curGpu;
            ReadEditorCurve(out curCpu, out curGpu);
            curCpu = MsiAcpi.SanitizeFanSpeeds(curCpu);
            curGpu = MsiAcpi.SanitizeFanSpeeds(curGpu);
            string current = null;
            foreach (AppSettings.FanPreset p in presets)
                if (current == null && SameSpeeds(p.Cpu, curCpu) && SameSpeeds(p.Gpu, curGpu)) current = p.Name;
            // The editor holds a curve saved under no name: loading another would replace it without a trace (tomek #1).
            bool editorUnsaved = current == null;

            if (presets.Count == 0)
                _presetMenu.Items.Add(new ToolStripMenuItem(L.T("No saved curves yet")) { Enabled = false });
            foreach (AppSettings.FanPreset p in presets)
            {
                AppSettings.FanPreset pick = p;
                var item = new ToolStripMenuItem((p.Name == current ? "✓ " : "") + MenuText(p.Name));
                item.Click += delegate { LoadFanPreset(pick, editorUnsaved); };
                _presetMenu.Items.Add(item);
            }

            _presetMenu.Items.Add(new ToolStripSeparator());
            string suggest = current;
            var save = new ToolStripMenuItem(L.T("Save current curve as..."));
            // After the menu has closed, or closing it takes the focus back from the name box.
            save.Click += delegate { BeginInvoke((Action)(() => { if (!IsDisposed) ShowPresetNamePanel(suggest); })); };
            _presetMenu.Items.Add(save);

            if (presets.Count > 0)
            {
                var del = new ToolStripMenuItem(L.T("Delete"));
                var dd = del.DropDown as ToolStripDropDownMenu;
                if (dd != null) { dd.ShowImageMargin = false; dd.ShowCheckMargin = false; }
                del.DropDown.BackColor = _presetMenu.BackColor;
                del.DropDown.ForeColor = _presetMenu.ForeColor;
                del.DropDown.Font = _presetMenu.Font;
                del.DropDown.Renderer = new ModernDarkMenuRenderer();
                foreach (AppSettings.FanPreset p in presets)
                {
                    AppSettings.FanPreset pick = p;
                    var item = new ToolStripMenuItem(MenuText(p.Name));
                    item.Click += delegate { DeleteFanPreset(pick); };
                    del.DropDownItems.Add(item);
                }
                _presetMenu.Items.Add(del);
            }
            _presetMenu.Show(_btnFanPresets, new Point(0, _btnFanPresets.Height));
        }

        /// <summary>A name as menu text: '&' would underline the next letter.</summary>
        private static string MenuText(string name)
        {
            return (name ?? "").Replace("&", "&&");
        }

        private void LoadFanPreset(AppSettings.FanPreset p, bool editorUnsaved)
        {
            if (p == null || FanCheckBusy || _lblFanResult == null) return;
            if (editorUnsaved && MessageBox.Show(this,
                    L.F("The curve in the editor is not saved under a name. Load \"{0}\" and replace it?", p.Name), "M-Helper",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                if (IsDisposed) return;   // closed by a mode / Game switch while the question was open
                _lblFanResult.Text = L.T("Nothing changed. To keep the editor's curve, use Save current curve as... first.");
                _lblFanResult.ForeColor = TextMuted;
                return;
            }
            if (IsDisposed || FanCheckBusy) return;
            // A curve with different CPU and GPU speeds: "Same curve for both fans" would overwrite the GPU half.
            if (!SameSpeeds(p.Cpu, p.Gpu) && _fanLink == FanLinkState.Separate && _chkCurveLock != null && _chkCurveLock.Checked)
                _chkCurveLock.Checked = false;
            for (int i = 0; i < 7; i++)
            {
                _cpuNum[i].Value = Math.Max(0, Math.Min(FanMax, p.Cpu[i]));
                _gpuNum[i].Value = Math.Max(0, Math.Min(FanMax, p.Gpu[i]));
            }
            ApplyCurveLock();
            if (ApplyFanCurves())
            {
                _lblFanResult.Text = L.F("Curve \"{0}\" in use (also after a restart).", p.Name);
                _lblFanResult.ForeColor = AccentGreen;
            }
        }

        private void DeleteFanPreset(AppSettings.FanPreset p)
        {
            if (p == null || _lblFanResult == null) return;
            if (MessageBox.Show(this, L.F("Delete the saved curve \"{0}\"?", p.Name), "M-Helper",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            if (IsDisposed) return;
            _settings.DeleteFanPreset(p.Name);
            string err;
            bool ok = _settings.Save(out err);
            _lblFanResult.Text = ok ? L.F("Deleted \"{0}\". The fans keep their current curve.", p.Name) : L.F("Could not save the settings: {0}", err);
            _lblFanResult.ForeColor = ok ? TextMuted : AccentAmber;
        }

        // Inline name box over the button row (no extra window).
        private void BuildPresetNamePanel(int w, int cpad)
        {
            _pnlPresetName = new Panel { Location = new Point(cpad, S(186)), Size = new Size(w - cpad * 2, S(30)), BackColor = BgCard, Visible = false };
            int bw = S(90), pw = _pnlPresetName.Width;
            _txtPresetName = new TextBox
            {
                MaxLength = AppSettings.MaxFanPresetName,
                BackColor = BgButton, ForeColor = TextPrimary,
                BorderStyle = BorderStyle.FixedSingle,
                Font = UiFonts.Regular86
            };
            _txtPresetName.Size = new Size(pw - bw * 2 - S(16), _txtPresetName.PreferredHeight);
            _txtPresetName.Location = new Point(0, Math.Max(0, (S(30) - _txtPresetName.Height) / 2));
            _txtPresetName.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.Handled = true; e.SuppressKeyPress = true; SaveFanPresetFromEditor(); }
            };
            var btnSave = CreateButton(L.T("Save"), pw - bw * 2 - S(8), 0, bw, S(30));
            StyleButton(btnSave, true, AccentBlue);
            btnSave.Click += delegate { SaveFanPresetFromEditor(); };
            var btnCancel = CreateButton(L.T("Cancel"), pw - bw, 0, bw, S(30));
            btnCancel.Click += delegate { HidePresetNamePanel(); ShowCurveTabHint(); };
            _pnlPresetName.Controls.AddRange(new Control[] { _txtPresetName, btnSave, btnCancel });
        }

        private void ShowPresetNamePanel(string suggestion)
        {
            if (_pnlPresetName == null || _fanManualMode) return;
            // The saved curve the editor matches (Save then updates it), else the next free "Curve N".
            string name = suggestion;
            if (string.IsNullOrEmpty(name))
            {
                int n = _settings.GetFanPresets().Count + 1;
                do name = L.F("Curve {0}", n++); while (_settings.HasFanPreset(name));
            }
            _txtPresetName.Text = name;
            _btnFanPresets.Visible = false;
            _btnApplyFans.Visible = false;
            _btnResetAuto.Visible = false;
            _pnlPresetName.Visible = true;
            _pnlPresetName.BringToFront();
            _lblFanResult.Text = L.T("Name for the curve in the editor (the same name replaces that saved curve).");
            _lblFanResult.ForeColor = TextMuted;
            _txtPresetName.Focus();
            _txtPresetName.SelectAll();
        }

        private void HidePresetNamePanel()
        {
            if (_pnlPresetName == null || !_pnlPresetName.Visible) return;
            _pnlPresetName.Visible = false;
            bool curve = !_fanManualMode;
            _btnFanPresets.Visible = curve;
            _btnApplyFans.Visible = curve;
            _btnResetAuto.Visible = true;
        }

        private void SaveFanPresetFromEditor()
        {
            if (_txtPresetName == null || _lblFanResult == null) return;
            string name = AppSettings.CleanFanPresetName(_txtPresetName.Text);
            if (name.Length == 0)
            {
                _lblFanResult.Text = L.T("Type a name for the curve.");
                _lblFanResult.ForeColor = AccentAmber;
                return;
            }
            bool replacing = _settings.HasFanPreset(name);
            if (!replacing && _settings.GetFanPresets().Count >= AppSettings.MaxFanPresets)
            {
                _lblFanResult.Text = L.F("You can keep up to {0} curves. Delete one first.", AppSettings.MaxFanPresets);
                _lblFanResult.ForeColor = AccentAmber;
                return;
            }
            int[] cpu, gpu;
            ReadEditorCurve(out cpu, out gpu);
            if (!_settings.SaveFanPreset(name, cpu, gpu))
            {
                _lblFanResult.Text = L.T("Could not keep the curve: the settings file is full.");
                _lblFanResult.ForeColor = AccentAmber;
                return;
            }
            string err;
            if (!_settings.Save(out err))
            {
                _lblFanResult.Text = L.F("Could not save the settings: {0}", err);
                _lblFanResult.ForeColor = AccentAmber;
                return;
            }
            HidePresetNamePanel();
            _lblFanResult.Text = replacing ? L.F("Saved curve \"{0}\" updated.", name) : L.F("Curve saved as \"{0}\".", name);
            _lblFanResult.ForeColor = AccentGreen;
        }

        // ---- separate fans: two sliders + lock, curve lock, follow the hotter chip, fan check ----

        private void BuildSeparateFanControls(FanTables tables, bool canEdit)
        {
            int x = _fanInnerX, iw = _fanInnerW, pw = _pnlFanManual.Width;
            int c0 = tables != null ? Math.Max(0, Math.Min(FanMax, tables.CpuSpeeds[0])) : 50;
            int g0 = tables != null ? Math.Max(0, Math.Min(FanMax, tables.GpuSpeeds[0])) : 50;
            bool locked = _settings.GetExtraBool(FanLink.KeyLock, true);
            if (locked) g0 = c0 = Math.Max(c0, g0);

            var lblCpu = new Label { Text = L.T("CPU fan"), ForeColor = AccentBlue, Font = UiFonts.Semibold85, Location = new Point(x, S(4)), AutoSize = true, UseMnemonic = false };
            _lblFanCpuVal = new Label { ForeColor = AccentBlue, Font = UiFonts.Semibold85, TextAlign = ContentAlignment.TopRight, Location = new Point(pw - x - S(260), S(4)), Size = new Size(S(260), S(18)), UseMnemonic = false };
            _sldFanCpu = new ModernSlider(0, FanMax, c0, 5, AccentBlue) { BackColor = BgCard, Enabled = canEdit, Location = new Point(x - S(4), S(22)), Size = new Size(iw + S(8), S(26)) };
            var lblGpu = new Label { Text = L.T("GPU fan"), ForeColor = AccentGreen, Font = UiFonts.Semibold85, Location = new Point(x, S(52)), AutoSize = true, UseMnemonic = false };
            _lblFanGpuVal = new Label { ForeColor = AccentGreen, Font = UiFonts.Semibold85, TextAlign = ContentAlignment.TopRight, Location = new Point(pw - x - S(260), S(52)), Size = new Size(S(260), S(18)), UseMnemonic = false };
            _sldFanGpu = new ModernSlider(0, FanMax, g0, 5, AccentGreen) { BackColor = BgCard, Enabled = canEdit, Location = new Point(x - S(4), S(70)), Size = new Size(iw + S(8), S(26)) };
            _chkFanLock = new DarkCheckBox { Text = L.T("Lock both fans to the same speed"), ForeColor = TextPrimary, Font = UiFonts.Regular80, Location = new Point(x, S(100)), AutoSize = true, Checked = locked, Enabled = canEdit, UseMnemonic = false };

            _sldFanCpu.ValueChanged += delegate { OnSepSliderMoved(_sldFanCpu, _sldFanGpu); };
            _sldFanGpu.ValueChanged += delegate { OnSepSliderMoved(_sldFanGpu, _sldFanCpu); };
            _sldFanCpu.ValueCommitted += delegate { ApplyManualFanSpeed(); };
            _sldFanGpu.ValueCommitted += delegate { ApplyManualFanSpeed(); };
            HookFanSliderInput(_sldFanCpu);
            HookFanSliderInput(_sldFanGpu);
            _chkFanLock.CheckedChanged += delegate
            {
                _settings.SetExtra(FanLink.KeyLock, _chkFanLock.Checked);
                string e; _settings.Save(out e);
                if (_chkFanLock.Checked && _sldFanCpu.Value != _sldFanGpu.Value)
                {
                    int v = Math.Max(_sldFanCpu.Value, _sldFanGpu.Value);
                    _sldFanCpu.SetValueSilently(v); _sldFanGpu.SetValueSilently(v);
                    // Not while a drawn curve runs: the sliders only show its speed, and applying them would replace the curve.
                    if (_liveFanMode == FanMode.Advanced && FixedSpeedActive(_settings.GetCustomFanSettings())) ApplyManualFanSpeed();
                }
            };

            _btnFanCheck = CreateButton(L.T("Check fans"), 0, 0, S(120), S(22));
            _btnFanCheck.Font = UiFonts.Regular80;
            _btnFanCheck.Enabled = canEdit;
            _btnFanCheck.Click += delegate { RunFanCheck(false); };
            _toolTip.SetToolTip(_btnFanCheck,
                L.F("Checks whether this laptop can run the CPU and GPU fans at different speeds (about {0} s).\nThe GPU fan gets louder for a moment, then everything goes back to how it was.", FanLink.CheckSeconds));
            _toolTip.SetToolTip(_chkFanLock, L.T("Moving one slider moves the other, e.g. 70% for both."));

            _fanSepCtrls.AddRange(new Control[] { lblCpu, _lblFanCpuVal, _sldFanCpu, lblGpu, _lblFanGpuVal, _sldFanGpu, _chkFanLock });
            _pnlFanManual.Controls.AddRange(_fanSepCtrls.ToArray());
            _pnlFanManual.Controls.Add(_btnFanCheck);
            _btnFanCheck.BringToFront();
        }

        private void BuildCurveLinkControls(bool canEdit)
        {
            int x = _fanInnerX;
            _chkCurveLock = new DarkCheckBox { Text = L.T("Same curve for both fans"), ForeColor = TextPrimary, Font = UiFonts.Regular80, Location = new Point(x, S(104)), AutoSize = true, Enabled = canEdit, Checked = _settings.GetExtraBool(FanLink.KeyCurveLock, false), UseMnemonic = false };
            _chkFollowHot = new DarkCheckBox { Text = L.T("Both fans follow the hotter chip"), ForeColor = TextPrimary, Font = UiFonts.Regular80, AutoSize = true, Enabled = canEdit, Checked = _settings.GetExtraBool(FanLink.KeyFollowHotter, false), UseMnemonic = false };
            _chkFollowHot.Location = new Point(_pnlFanCurve.Width - x - _chkFollowHot.PreferredSize.Width, S(104));
            _toolTip.SetToolTip(_chkCurveLock, L.T("The GPU fan uses the same speeds as the CPU fan (each still reacts to its own chip's temperature)."));
            _toolTip.SetToolTip(_chkFollowHot,
                L.T("When one chip gets hot, both fans speed up together, so the CPU and GPU fans never drift far apart.\nWorks with the custom curve after you click Apply. M-Helper checks every 2 s."));
            _chkCurveLock.CheckedChanged += delegate
            {
                _settings.SetExtra(FanLink.KeyCurveLock, _chkCurveLock.Checked);
                string e; _settings.Save(out e);
                ApplyCurveLock();
            };
            _chkFollowHot.CheckedChanged += delegate
            {
                _settings.SetExtra(FanLink.KeyFollowHotter, _chkFollowHot.Checked);
                string e; _settings.Save(out e);
                if (_lblFanResult != null)
                {
                    _lblFanResult.Text = _chkFollowHot.Checked
                        ? (_settings.GetCustomFanSettings().Enabled ? L.T("Both fans now follow the hotter chip.") : L.T("Click Apply Custom Curves to start following the hotter chip."))
                        : L.T("Each fan follows its own chip again.");
                    _lblFanResult.ForeColor = AccentGreen;
                }
                if (_onChanged != null) _onChanged();
            };
            _pnlFanCurve.Controls.AddRange(new Control[] { _chkCurveLock, _chkFollowHot });
        }

        private void ApplyCurveLock()
        {
            bool on = _fanLink == FanLinkState.Separate && _chkCurveLock != null && _chkCurveLock.Checked;
            for (int i = 0; i < 7; i++)
            {
                if (_gpuNum[i] == null) continue;
                if (on) _gpuNum[i].Value = _cpuNum[i].Value;
                _gpuNum[i].Enabled = !on && _fanTableOk && _acpi != null && _acpi.CanWrite;
            }
        }

        // Arrow/Home/End keys move a slider without IsDragging, so the label refresh snapped it back to the
        // live speed before ValueCommitted applied it. ModernSlider raises these events before it moves: flag the
        // change as user input until this message is handled. Programmatic refreshes never set the flag.
        private void HookFanSliderInput(ModernSlider s)
        {
            s.KeyDown += delegate { MarkFanKeyInput(); };
        }

        private void MarkFanKeyInput()
        {
            _fanKeyInput = true;
            try { BeginInvoke((Action)(() => { _fanKeyInput = false; })); }
            catch { _fanKeyInput = false; }
        }

        private void OnSepSliderMoved(ModernSlider moved, ModernSlider other)
        {
            if (_chkFanLock != null && _chkFanLock.Checked && other.Value != moved.Value) other.SetValueSilently(moved.Value);
            if (moved.IsDragging && _lblFanResult != null)
            {
                _lblFanResult.Text = _chkFanLock.Checked
                    ? L.F("Release slider to set both fans to {0}%...", moved.Value)
                    : L.F("Release slider to set CPU {0}% / GPU {1}%...", _sldFanCpu.Value, _sldFanGpu.Value);
                _lblFanResult.ForeColor = moved.Value > 100 ? AccentAmber : AccentBlue;
            }
            UpdateManualFanLabels();
        }

        private void UpdateSepFanLabel(ModernSlider sld, Label lbl, string name, int duty, int rpm, Color baseColor)
        {
            string rpmText = rpm >= 0 ? " · " + rpm + " RPM" : "";
            // The EC can ask for 0% while the fan still turns (linked, or slowing down): move the slider, leave the number out.
            bool showPct = duty > 0 || (duty == 0 && rpm <= 0);
            bool dragging = _sldFanCpu.IsDragging || _sldFanGpu.IsDragging || _fanKeyInput;
            // Same order as the one-slider label: dragging, then Cooler Boost, then the fan mode.
            if (!dragging && _liveCoolerBoost)
            {
                sld.SetValueSilently(FanMax);
                sld.SetAccentColor(AccentRed);
                lbl.ForeColor = AccentRed;
                lbl.Text = L.T("Cooler Boost") + rpmText;
            }
            else if (!dragging && _liveFanMode == FanMode.Advanced && !FixedSpeedActive(_settings.GetCustomFanSettings()))
            {
                if (duty >= 0) sld.SetValueSilently(Math.Min(FanMax, duty));
                sld.SetAccentColor(baseColor);
                lbl.ForeColor = baseColor;
                lbl.Text = CurveSpeedText(showPct ? duty : -1) + rpmText;
            }
            else if (dragging || _liveFanMode == FanMode.Advanced)
            {
                if (!dragging)
                {
                    CustomFanSettings fs = _settings.GetCustomFanSettings();
                    sld.SetValueSilently(sld == _sldFanGpu ? fs.GpuSpeeds[0] : fs.CpuSpeeds[0]);
                }
                int v = sld.Value;
                Color accent = v >= 135 ? AccentRed : (v > 100 ? AccentAmber : baseColor);
                sld.SetAccentColor(accent);
                lbl.ForeColor = accent;
                lbl.Text = (v > 100 ? L.F("Manual {0}% (Boost)", v) : L.F("Manual {0}%", v)) + rpmText;
            }
            else
            {
                bool silent = _liveFanMode == FanMode.Silent;
                string m = silent ? L.T("Silent") : L.T("Auto");
                if (duty >= 0) sld.SetValueSilently(Math.Min(FanMax, duty));
                if (showPct) { m = silent ? L.F("Silent ({0}%)", duty) : L.F("Auto ({0}%)", duty); }
                sld.SetAccentColor(baseColor);
                lbl.ForeColor = baseColor;
                lbl.Text = m + rpmText;
            }
        }

        // Shows two sliders when the fans are separate, one when linked / not checked yet.
        private void ApplyFanLinkLayout()
        {
            if (_pnlFanManual == null || _btnFanCheck == null) return;
            bool sep = _fanLink == FanLinkState.Separate;
            int layout = sep ? 1 : 0;
            if (_fanLayout >= 0 && _fanLayout != layout && _sldFanManual != null && _sldFanCpu != null)
            {
                // Switched after Check fans: the newly shown sliders start from the ones that were shown.
                if (sep) { _sldFanCpu.SetValueSilently(_sldFanManual.Value); _sldFanGpu.SetValueSilently(_sldFanManual.Value); }
                else _sldFanManual.SetValueSilently(Math.Max(_sldFanCpu.Value, _sldFanGpu.Value));
            }
            _fanLayout = layout;
            foreach (Control c in _fanSingleCtrls) c.Visible = !sep;
            foreach (Control c in _fanSepCtrls) c.Visible = sep;
            if (_lblGpuRpmLive != null) _lblGpuRpmLive.Visible = !sep && _fanLink != FanLinkState.Single;   // one fan: always 0 RPM
            int pw = _pnlFanManual.Width;
            _btnFanCheck.Text = _fanLink == FanLinkState.Unknown ? L.T("Check fans") : L.T("Check again");
            _btnFanCheck.Location = sep
                ? new Point(pw - _fanInnerX - _btnFanCheck.Width, S(97))
                : new Point(_fanInnerX + S(150), S(5));
            _btnFanCheck.BringToFront();
            if (_chkCurveLock != null) { _chkCurveLock.Visible = sep; _chkFollowHot.Visible = sep; }
            ApplyCurveLock();
            UpdateManualFanLabels();
        }

        private Panel _pnlFanAsk;

        // Inline question over the manual slider: nothing runs until the user clicks "Check now".
        private void ShowFanCheckPrompt()
        {
            int x = _fanInnerX, iw = _fanInnerW;
            _pnlFanAsk = new Panel { Location = Point.Empty, Size = _pnlFanManual.Size, BackColor = BgCard };
            var lbl = new Label
            {
                Text = L.F("Can your CPU and GPU fans run at different speeds? M-Helper can check (about {0} s). The GPU fan gets loud for a moment, then everything goes back to how it was. If they can, you get a slider for each fan.", FanLink.CheckSeconds),
                ForeColor = TextPrimary, Font = UiFonts.Regular80,
                Location = new Point(x, S(4)), Size = new Size(iw, S(64)), UseMnemonic = false
            };
            var btnYes = CreateButton(L.T("Check now"), x, S(76), S(150), S(30));
            StyleButton(btnYes, true, AccentBlue);
            var btnNo = CreateButton(L.T("Not now"), x + S(160), S(76), S(120), S(30));
            btnYes.Click += delegate { HideFanCheckPrompt(); RunFanCheck(false); };
            btnNo.Click += delegate
            {
                _settings.SetExtra(FanLink.KeyLinkTried, FanLink.FwId(_acpi));
                string e; _settings.Save(out e);
                HideFanCheckPrompt();
                _lblFanResult.Text = L.T("OK. You can check later with the Check fans button.");
                _lblFanResult.ForeColor = TextMuted;
            };
            _pnlFanAsk.Controls.AddRange(new Control[] { lbl, btnYes, btnNo });
            _pnlFanManual.Controls.Add(_pnlFanAsk);
            _pnlFanAsk.BringToFront();
        }

        private void HideFanCheckPrompt()
        {
            if (_pnlFanAsk == null) return;
            _pnlFanManual.Controls.Remove(_pnlFanAsk);
            _pnlFanAsk.Dispose();
            _pnlFanAsk = null;
        }

        private void RunFanCheck(bool automatic)
        {
            if (FanCheckBusy || _acpi == null || !_acpi.CanWrite) return;
            _fanCheckRunning = true;
            _settings.SetExtra(FanLink.KeyLinkTried, FanLink.FwId(_acpi));
            _btnFanCheck.Enabled = false;
            if (_btnResetAuto != null) _btnResetAuto.Enabled = false;   // Auto now would spoil the measurement
            _sldFanManual.Enabled = false;
            if (_sldFanCpu != null) { _sldFanCpu.Enabled = false; _sldFanGpu.Enabled = false; }
            if (_chkFollowHot != null) _chkFollowHot.Enabled = false;   // the follower must not start mid-measurement
            string intro = automatic ? L.T("First run: checking whether your fans can be set separately") : L.T("Checking the fans");
            _lblFanResult.Text = L.F("{0}... ({1} s, the GPU fan gets louder for a moment)", intro, FanLink.CheckSeconds);
            _lblFanResult.ForeColor = AccentBlue;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string msg;
                FanLinkState st = FanLinkState.Unknown;
                try
                {
                    st = FanLink.Check(_acpi, s =>
                    {
                        if (IsDisposed || !IsHandleCreated) return;
                        try { BeginInvoke((Action)(() => { if (!IsDisposed) _lblFanResult.Text = L.F("{0}... {1} s left (the GPU fan gets louder for a moment)", intro, s); })); } catch { }
                    }, saved =>
                    {
                        // M-Helper ended during the check: the next start puts this back (ScheduleFanCheckCleanup).
                        _settings.SetExtra(FanLink.KeyCheckBefore, saved);
                        string e1; _settings.Save(out e1);
                    }, out msg);
                }
                catch (Exception ex) { msg = L.F("Fan check failed: {0}", ex.Message); }
                if (st != FanLinkState.Unknown) FanLink.Set(_settings, _acpi, st);
                _settings.SetExtra(FanLink.KeyCheckBefore, null);
                string e0; _settings.Save(out e0);
                if (IsDisposed || !IsHandleCreated) { _fanCheckRunning = false; return; }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        _fanCheckRunning = false;
                        _fanApplyGen++;   // a reading taken during the check shows its test speeds
                        if (_btnResetAuto != null) _btnResetAuto.Enabled = _acpi.CanWrite;
                        if (st != FanLinkState.Unknown) _fanLink = st;
                        bool can = _fanTableOk && _acpi.CanWrite;
                        _btnFanCheck.Enabled = can;
                        _sldFanManual.Enabled = can;
                        if (_sldFanCpu != null) { _sldFanCpu.Enabled = can; _sldFanGpu.Enabled = can; }
                        if (_chkFollowHot != null) _chkFollowHot.Enabled = can;
                        ApplyFanLinkLayout();
                        _lblFanResult.Text = msg;
                        _lblFanResult.ForeColor = st == FanLinkState.Unknown ? AccentAmber : AccentGreen;
                        RefreshFanRpmsAsync();
                        if (_onChanged != null) _onChanged();
                    }));
                }
                catch { _fanCheckRunning = false; }
            });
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
                Font = UiFonts.Semibold83, Cursor = Cursors.Hand, TabStop = false, UseMnemonic = false
            };
            btn.FlatAppearance.BorderColor = BorderSubtle;
            btn.FlatAppearance.BorderSize = 1;
            btn.FlatAppearance.MouseOverBackColor = BgButtonHover;
            return btn;
        }

        private InfoBadge CreateInfoBadge(int x, int y, string tipText)
        {
            int sz = S(18);
            var badge = new InfoBadge
            {
                Location = new Point(x, y),
                Size = new Size(sz, sz),
                BackColor = BgCard
            };
            badge.SetTip(tipText, _dpi);
            return badge;
        }

        private NumericUpDown CreateFanInput(int x, int y, int w, int val, bool enabled)
        {
            var n = new NumericUpDown
            {
                Minimum = 0, Maximum = FanMax, Increment = 5,
                Value = Math.Max(0, Math.Min(FanMax, val)),
                Enabled = enabled,
                Location = new Point(x, y), Size = new Size(w, S(24)),
                BackColor = BgButton, ForeColor = TextPrimary,
                BorderStyle = BorderStyle.FixedSingle,
                TextAlign = HorizontalAlignment.Center
            };
            UiScroll.KeepWheelOff(n);
            return n;
        }

        private void StyleButton(Button btn, bool active, Color activeColor)
        {
            btn.BackColor = active ? activeColor : BgButton;
            btn.FlatAppearance.MouseOverBackColor = active ? activeColor : BgButtonHover;
            btn.FlatAppearance.BorderColor = active ? activeColor : BorderSubtle;
        }
    }
}

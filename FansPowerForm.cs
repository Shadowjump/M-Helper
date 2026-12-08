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
        private Label _lblFanResult;
        private System.Windows.Forms.Timer _rpmTimer;
        private System.Windows.Forms.Timer _intelLiveTimer;
        private Label _lblIntelLive;
        private bool _intelLiveBusy;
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
        private int _rpmReadInFlight;
        private int _fanCardW;
        private int _fanCpad;
        private readonly ToolTip _toolTip = new ToolTip { AutoPopDelay = 25000, InitialDelay = 120, ReshowDelay = 50, ShowAlways = true };

        private int S(int px) { return (int)Math.Round(px * _dpi); }

        public FansPowerForm(MsiAcpi acpi, RyzenSmuController smu, IntelMsrController intel, AppSettings settings, Action onChanged)
        {
            _acpi = acpi;
            _smu = smu;
            _intel = intel;
            _isIntelMode = intel != null && intel.IsCpuSupported;
            _settings = settings;
            _cats = settings.GetCategories();
            _onChanged = onChanged;

            AutoScaleMode = AutoScaleMode.None;
            _dpi = UiDpi.GetScale(this);

            Text = "M-Helper — Fans + Power";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            BackColor = BgWindow;
            ForeColor = TextPrimary;
            Font = UiFonts.DialogBody;
            DoubleBuffered = true;
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape && !_installingPawnIo) Close(); };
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
            if (_cats.ShowRyzenTuning) subParts.Add(_isIntelMode ? "Intel Power" : "Ryzen SMU");
            if (_cats.ShowWindowsPower) subParts.Add("Windows Power");
            if (_cats.ShowCustomFanCurves) subParts.Add("Fan Control");

            // --- CUSTOM DRAGGABLE DARK HEADER ---
            var hdr = new Panel { Location = new Point(1, 1), Size = new Size(ClientSize.Width - 2, S(40)), BackColor = BgWindow };
            var lblHdr = new Label
            {
                Text = "Fans + Power",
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
            btnClose.Click += delegate { if (!_installingPawnIo) Close(); };

            hdr.MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            lblHdr.MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            lblHdrSub.MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            hdr.Controls.AddRange(new Control[] { lblHdr, lblHdrSub, btnClose });
            Controls.Add(hdr);

            var body = new Panel { Location = new Point(1, hdr.Bottom), Width = ClientSize.Width - 2, BackColor = BgWindow };
            int y = S(4);

            // --- CARD 1: CPU TUNING (RYZEN SMU OR INTEL PL1/PL2 + TEMP) ---
            if (_cats.ShowRyzenTuning)
            {
                string cardTitle = _isIntelMode
                    ? "INTEL CPU TUNING (PL1 / PL2, TEMP & UNDERVOLT)"
                    : IsStrix ? "RYZEN AI CPU TUNING (TEST BUILD, READ-ONLY)"
                    : "RYZEN CPU TUNING (CURVE OPTIMIZER + TDP LIMITER)";
                string cardTip = _isIntelMode
                    ? "• PL1 / PL2 Watt Limits: Caps sustained (PL1) and short burst (PL2) CPU power in Watts via MSR 0x610.\n" +
                      "• CPU Temp Limit: Sets PROCHOT TCC Activation Offset via MSR 0x1A2 so the CPU throttles at your target °C.\n" +
                      "• BIOS Locks: If your BIOS locks MSR 0x610 or 0x1A2, unlock it in MSI Advanced BIOS (Left Alt + Right Ctrl + Right Shift + F2).\n" +
                      "• 60s Safety Guard: Startup/wake auto-apply automatically disables itself if the system crashes within 60 seconds."
                    : "• Curve Optimizer (CO): Negative values undervolt all CPU cores for lower temps and higher clocks.\n" +
                      "• TDP / Temp Limits: Caps sustained package power (W) and max CPU temperature (°C).\n" +
                      "• 60s Safety Guard: Startup/wake auto-apply automatically disables itself if the system crashes within 60 seconds.";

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
                    statusText = (_isIntelMode ? "IntelMSR.bin " : "RyzenSMU.bin ") + modStatus + " — CPU writes disabled";
                    statusColor = AccentAmber;
                }
                else if (pawnVer != null)
                {
                    statusText = IsStrix
                        ? "PawnIO v" + pawnVer + " installed — ready for the Hardware Report"
                        : "PawnIO v" + pawnVer + " (WHQL-signed, HVCI safe) — Ready";
                    statusColor = AccentGreen;
                    if (_isIntelMode)
                    {
                        IntelMsrDiagnostics diag = _intel.ReadDiagnostics();
                        if (diag.Ok)
                        {
                            if (diag.PowerLimitLocked && diag.TccOffsetLocked)
                            {
                                statusText = "Power & temp limits are locked by the BIOS";
                                statusColor = AccentAmber;
                            }
                            else if (diag.PowerLimitLocked)
                            {
                                statusText = string.Format("Power limits BIOS-locked · Temp limit {0}°C", diag.EffectiveTempLimitC);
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
                        ? "PawnIO driver not installed (needed for Intel Watt & Temp limits)"
                        : IsStrix ? "PawnIO driver not installed (needed to read the CPU for the report)"
                        : "PawnIO driver not installed (needed for Ryzen SMU undervolt & TDP)";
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

                // Intel: live measured CPU power + what is holding it back, on the right of the status row
                if (_isIntelMode && cpuSupported && modOk && pawnVer != null)
                {
                    _lblPawnStatus.Size = new Size(w - cpad - S(206), S(18));
                    _lblIntelLive = new Label
                    {
                        Text = "Using -- W",
                        Font = UiFonts.Semibold90,
                        ForeColor = AccentBlue,
                        TextAlign = ContentAlignment.TopRight,
                        Location = new Point(w - S(202), cy - S(1)),
                        Size = new Size(S(190), S(20)),
                        UseMnemonic = false
                    };
                    _toolTip.SetToolTip(_lblIntelLive,
                        "CPU power measured right now (updates every 1.5 s).\n" +
                        "\"power limit\" = held back by your PL1 / PL2 watt limits.\n" +
                        "\"temp limit\" = slowing down to stay under the temp limit.\n" +
                        "\"laptop limit\" = held back by the laptop's own power delivery.");
                    cardRyzen.Controls.Add(_lblIntelLive);
                    StartIntelLiveTimer();
                }

                if (cpuSupported && modOk && pawnVer == null)
                {
                    _btnInstallPawn = CreateButton("Install PawnIO", w - S(118), cy - S(3), S(106), S(24));
                    _btnInstallPawn.BackColor = AccentBlue;
                    _btnInstallPawn.FlatAppearance.BorderColor = AccentBlue;
                    _btnInstallPawn.Click += delegate { RunPawnIoInstall(); };
                    cardRyzen.Controls.Add(_btnInstallPawn);
                }

                cy += S(26);
                int pw = (w - cpad * 2 - gap * 3) / 4;
                if (_isIntelMode)
                {
                    var btnP1 = CreateButton("Quiet 35/45W", cpad, cy, pw, S(26));
                    var btnP2 = CreateButton("Cool 45/65W", cpad + pw + gap, cy, pw, S(26));
                    var btnP3 = CreateButton("Perf 65/95W", cpad + (pw + gap) * 2, cy, pw, S(26));
                    var btnP4 = CreateButton("Max 115/150W", cpad + (pw + gap) * 3, cy, pw, S(26));
                    btnP1.Click += delegate { LoadPreset(true, 35, true, 45, true, 80, null); };
                    btnP2.Click += delegate { LoadPreset(true, 45, true, 65, true, 85, null); };
                    btnP3.Click += delegate { LoadPreset(true, 65, true, 95, true, 90, null); };
                    btnP4.Click += delegate { LoadPreset(true, 115, true, 150, true, 95, "Preset loaded (115W / 150W, 95°C) — reboot restores stock BIOS power defaults."); };
                    cardRyzen.Controls.AddRange(new Control[] { btnP1, btnP2, btnP3, btnP4 });

                    cy += S(36);
                    _chkCo = new CheckBox { Text = "Sustained Watt Limit (PL1)", ForeColor = TextPrimary, Location = new Point(cpad, cy), AutoSize = true, UseMnemonic = false };
                    _lblCoVal = new Label { Text = "45 W", Font = UiFonts.Semibold90, ForeColor = AccentBlue, TextAlign = ContentAlignment.TopRight, Location = new Point(w - S(84), cy), Size = new Size(S(72), S(18)), UseMnemonic = false };
                    _sldCo = new ModernSlider(IntelMsrController.MinPl1W, IntelMsrController.MaxPl1W, 45, 5, AccentBlue)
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
                    _chkTdp = new CheckBox { Text = "Turbo Burst Limit (PL2)", ForeColor = TextPrimary, Location = new Point(cpad, cy), AutoSize = true, UseMnemonic = false };
                    _lblTdpVal = new Label { Text = "65 W", Font = UiFonts.Semibold90, ForeColor = AccentAmber, TextAlign = ContentAlignment.TopRight, Location = new Point(w - S(84), cy), Size = new Size(S(72), S(18)), UseMnemonic = false };
                    _sldTdp = new ModernSlider(IntelMsrController.MinPl2W, IntelMsrController.MaxPl2W, 65, 5, AccentAmber)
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
                    _chkTemp = new CheckBox { Text = "CPU Temp Limit (PROCHOT / TCC)", ForeColor = TextPrimary, Location = new Point(cpad, cy), AutoSize = true, UseMnemonic = false };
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
                    _chkUv = new CheckBox { Text = "CPU Undervolt (experimental)", ForeColor = TextPrimary, Location = new Point(cpad, cy), AutoSize = true, UseMnemonic = false };
                    _chkUvLink = new CheckBox { Text = "Cache same as core", ForeColor = TextMuted, Font = UiFonts.Regular80, AutoSize = true, Checked = true, UseMnemonic = false };
                    _chkUvLink.Location = new Point(w - cpad - _chkUvLink.PreferredSize.Width, cy + S(2));
                    int uvLblW = S(46);
                    int uvSldX = cpad + uvLblW - S(4);
                    int uvSldW = w - S(88) - uvSldX;
                    var lblUvCore = new Label { Text = "Core", Font = UiFonts.Regular80, ForeColor = TextMuted, Location = new Point(cpad, cy + S(27)), AutoSize = true, UseMnemonic = false };
                    _lblUvVal = new Label { Text = "0 mV", Font = UiFonts.Semibold90, ForeColor = AccentRed, TextAlign = ContentAlignment.TopRight, Location = new Point(w - S(84), cy + S(25)), Size = new Size(S(72), S(18)), UseMnemonic = false };
                    _sldUv = new ModernSlider(IntelMsrController.MinUvMv, IntelMsrController.MaxUvMv, 0, 5, AccentRed)
                    {
                        BackColor = BgCard,
                        Location = new Point(uvSldX, cy + S(22)),
                        Size = new Size(uvSldW, S(24))
                    };
                    var lblUvCache = new Label { Text = "Cache", Font = UiFonts.Regular80, ForeColor = TextMuted, Location = new Point(cpad, cy + S(53)), AutoSize = true, UseMnemonic = false };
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
                        "Lowers CPU voltage for lower temps and less fan noise.\n" +
                        "Start small (-30 to -50 mV) and test. Too much can freeze or crash the laptop;\n" +
                        "a restart always resets it, and the 60 s safety guard stops auto-apply after a crash.\n" +
                        "To remove it now: set 0 mV and Apply (or restart with Auto-apply off).\n" +
                        "Many laptops block undervolting in the BIOS (Intel Undervolt Protection).");
                    _toolTip.SetToolTip(_chkUvLink,
                        "On most Intel CPUs the cores and the cache share one voltage,\n" +
                        "so keep them the same unless you know your CPU handles them separately.");
                    cardRyzen.Controls.AddRange(new Control[] { _chkUv, _chkUvLink, lblUvCore, _lblUvVal, _sldUv, lblUvCache, _lblUvCacheVal, _sldUvCache });
                    cy += S(26);
                }
                else
                {
                    var btnP1 = CreateButton("Quiet 35W (-25)", cpad, cy, pw, S(26));
                    var btnP2 = CreateButton("Game 75C (-25)", cpad + pw + gap, cy, pw, S(26));
                    var btnP3 = CreateButton("Only -25 CO", cpad + (pw + gap) * 2, cy, pw, S(26));
                    var btnP4 = CreateButton("0 CO / 115W", cpad + (pw + gap) * 3, cy, pw, S(26));
                    btnP1.Click += delegate { LoadPreset(true, -25, true, 35, true, 75, null); };
                    btnP2.Click += delegate { LoadPreset(true, -25, false, 35, true, 75, null); };
                    btnP3.Click += delegate { LoadPreset(true, -25, false, 115, false, 95, null); };
                    btnP4.Click += delegate { LoadPreset(true, 0, true, 115, true, 95, "Preset loaded (0 CO, 115W, 95°C) — reboot restores true BIOS fused power defaults."); };
                    cardRyzen.Controls.AddRange(new Control[] { btnP1, btnP2, btnP3, btnP4 });

                    cy += S(36);
                    _chkCo = new CheckBox { Text = "All-Core Undervolt (CO)", ForeColor = TextPrimary, Location = new Point(cpad, cy), AutoSize = true, UseMnemonic = false };
                    _lblCoVal = new Label { Text = "-25", Font = UiFonts.Semibold90, ForeColor = AccentBlue, TextAlign = ContentAlignment.TopRight, Location = new Point(w - S(84), cy), Size = new Size(S(72), S(18)), UseMnemonic = false };
                    _sldCo = new ModernSlider(RyzenSmuController.MinCo, RyzenSmuController.MaxCo, -25, 1, AccentBlue)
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
                    _chkTdp = new CheckBox { Text = "TDP Watt Limit (STAPM / PPT)", ForeColor = TextPrimary, Location = new Point(cpad, cy), AutoSize = true, UseMnemonic = false };
                    _lblTdpVal = new Label { Text = "35 W", Font = UiFonts.Semibold90, ForeColor = AccentAmber, TextAlign = ContentAlignment.TopRight, Location = new Point(w - S(84), cy), Size = new Size(S(72), S(18)), UseMnemonic = false };
                    _sldTdp = new ModernSlider(RyzenSmuController.MinTdpW, RyzenSmuController.MaxTdpW, 35, 5, AccentAmber)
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
                    _chkTemp = new CheckBox { Text = "CPU Temp Limit (Tctl / cHTC)", ForeColor = TextPrimary, Location = new Point(cpad, cy), AutoSize = true, UseMnemonic = false };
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
                _chkAutoApply = new CheckBox { Text = "Auto-apply on startup / wake (60s guard)", ForeColor = TextMuted, Location = new Point(cpad, cy + S(4)), AutoSize = true, UseMnemonic = false };
                var btnApplyRyzen = CreateButton(_isIntelMode ? "Apply Intel Tuning" : "Apply Ryzen Tuning", w - S(166), cy, S(154), S(28));
                btnApplyRyzen.BackColor = AccentRed;
                btnApplyRyzen.FlatAppearance.BorderColor = AccentRed;
                btnApplyRyzen.Enabled = cpuSupported && modOk;
                btnApplyRyzen.Click += delegate { if (_isIntelMode) ApplyIntelTuning(); else ApplyRyzenTuning(); };
                cardRyzen.Controls.AddRange(new Control[] { _chkAutoApply, btnApplyRyzen });

                cy += S(30);
                _lblRyzenResult = new Label { Text = "", Font = UiFonts.Regular80, ForeColor = TextMuted, Location = new Point(cpad, cy), Size = new Size(w - cpad * 2, S(30)), UseMnemonic = false };
                cardRyzen.Controls.Add(_lblRyzenResult);

                if (IsStrix)
                {
                    // Diagnostic build: nothing here writes to the CPU until a Hardware Report confirms the SMU layout.
                    // Only the status row, Install PawnIO and the instruction stay; the card shrinks to fit.
                    foreach (Control c in cardRyzen.Controls)
                    {
                        if (c == _lblPawnStatus || c == _btnInstallPawn || c == _lblRyzenResult) continue;
                        if (c is Button || c is CheckBox || c is ModernSlider || (c is Label && c.Top > S(40))) { c.Enabled = false; c.Visible = false; }
                    }
                    _lblRyzenResult.Location = new Point(cpad, S(56));
                    _lblRyzenResult.Size = new Size(w - cpad * 2, S(34));
                    cardRyzen.Height = S(98);
                }

                body.Controls.Add(cardRyzen);
                y += cardRyzen.Height + S(10);
            }

            // --- CARD 2: WINDOWS POWER & CPU BOOST ---
            if (_cats.ShowWindowsPower)
            {
                int winCardH = _cats.ShowRyzenTuning ? S(116) : S(138);
                var cardWin = CreateCard(pad - 1, y, w, winCardH, "WINDOWS POWER MODE & CPU TURBO BOOST");
                int bw3 = (w - cpad * 2 - gap * 2) / 3;
                var lblB = new Label { Text = "CPU Turbo Boost:", ForeColor = TextMuted, Font = UiFonts.Regular83, Location = new Point(cpad, S(27)), AutoSize = true, UseMnemonic = false };
                _btnBoostOff = CreateButton("Disabled", cpad, S(46), bw3, S(26));
                _btnBoostEff = CreateButton("Efficient", cpad + bw3 + gap, S(46), bw3, S(26));
                _btnBoostAgg = CreateButton("Aggressive", cpad + (bw3 + gap) * 2, S(46), bw3, S(26));
                _btnBoostOff.Click += delegate { ApplyCpuBoost(CpuBoostMode.Disabled); };
                _btnBoostEff.Click += delegate { ApplyCpuBoost(CpuBoostMode.EfficientEnabled); };
                _btnBoostAgg.Click += delegate { ApplyCpuBoost(CpuBoostMode.Aggressive); };

                _btnPwrEff = CreateButton("Best Efficiency", cpad, S(78), bw3, S(26));
                _btnPwrBal = CreateButton("Balanced", cpad + bw3 + gap, S(78), bw3, S(26));
                _btnPwrPerf = CreateButton("Best Performance", cpad + (bw3 + gap) * 2, S(78), bw3, S(26));
                _btnPwrEff.Click += delegate { ApplyWinPower(WindowsPowerMode.BestPowerEfficiency); };
                _btnPwrBal.Click += delegate { ApplyWinPower(WindowsPowerMode.Balanced); };
                _btnPwrPerf.Click += delegate { ApplyWinPower(WindowsPowerMode.BestPerformance); };

                cardWin.Controls.AddRange(new Control[] { lblB, _btnBoostOff, _btnBoostEff, _btnBoostAgg, _btnPwrEff, _btnPwrBal, _btnPwrPerf });

                if (!_cats.ShowRyzenTuning)
                {
                    _lblWinPowerStatus = new Label
                    {
                        Text = "",
                        Font = UiFonts.Regular80,
                        ForeColor = TextMuted,
                        Location = new Point(cpad, S(110)),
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
                var cardFan = CreateCard(pad - 1, y, w, S(258), "FAN CONTROL (MANUAL SLIDER & CUSTOM CURVES)");
                cardFan.Controls.Add(CreateInfoBadge(w - cpad - S(18), S(7),
                    "• 0–150% Fan Scale: MSI uses 0–100% for normal quiet-to-medium speeds and 101–150% for high-speed overdrive up toward Cooler Boost (~5,000+ RPM).\n" +
                    "• Linked Fans: On shared-heatpipe MSI laptops (such as Vector A18 HX), firmware couples the GPU fan to match the CPU fan, so one manual slider controls both.\n" +
                    "• Performance Mode Cap: Balanced mode may limit peak RPM; switch to Extreme (or Cooler Boost) on the main panel for maximum fan speed.\n" +
                    "• Overheat Protection: Even at low manual speeds, fans still ramp up automatically if temperatures get high."));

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
                _btnFanTabManual = CreateButton("Manual Speed", cpad, S(28), tabW, S(26));
                _btnFanTabCurve = CreateButton("Custom Curve", cpad + tabW + gap, S(28), w - cpad * 2 - tabW - gap, S(26));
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
                    ? Math.Max(0, Math.Min(MsiAcpi.MaxFanSpeedPct, (int)Math.Round(Math.Max(tables.CpuSpeeds[0], tables.GpuSpeeds[0]) / 5.0) * 5))
                    : 50;

                var lblFanMan = new Label
                {
                    Text = "Manual Fan Speed",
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
                _sldFanManual = new ModernSlider(0, MsiAcpi.MaxFanSpeedPct, initMan, 5, AccentBlue)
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
                        _lblFanResult.Text = string.Format("Release slider to set fans to {0}%...", _sldFanManual.Value);
                        _lblFanResult.ForeColor = _sldFanManual.Value > 100 ? AccentAmber : AccentBlue;
                    }
                };
                _sldFanManual.ValueCommitted += delegate { ApplyManualFanSpeed(); };

                var lblTick0 = new Label
                {
                    Text = "0%",
                    ForeColor = TextMuted,
                    Font = UiFonts.Regular80,
                    Location = new Point(innerX, S(60)),
                    AutoSize = true,
                    UseMnemonic = false
                };
                int midX = innerX + (int)Math.Round(innerW * (100.0 / MsiAcpi.MaxFanSpeedPct)) - S(44);
                var lblTick100 = new Label
                {
                    Text = "100% (Normal)",
                    ForeColor = TextMuted,
                    Font = UiFonts.Regular80,
                    TextAlign = ContentAlignment.TopCenter,
                    Location = new Point(midX, S(60)),
                    Size = new Size(S(88), S(16)),
                    UseMnemonic = false
                };
                var lblTick150 = new Label
                {
                    Text = "150% (Max)",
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

                int leftLabelW = S(64);
                int colW = (w - leftLabelW - cpad) / 7;
                var lblCpuRow = new Label { Text = "CPU %", ForeColor = AccentBlue, Font = UiFonts.Semibold85, Location = new Point(innerX, S(25)), AutoSize = true, UseMnemonic = false };
                var lblGpuRow = new Label { Text = "GPU %", ForeColor = AccentGreen, Font = UiFonts.Semibold85, Location = new Point(innerX, S(83)), AutoSize = true, UseMnemonic = false };
                _pnlFanCurve.Controls.AddRange(new Control[] { lblCpuRow, lblGpuRow });

                for (int i = 0; i < 7; i++)
                {
                    int cx = leftLabelW - 1 + i * colW;
                    string cpuHeader = fanTableOk ? (i == 0 ? ("<" + tables.CpuTemps[0] + "°") : (tables.CpuTemps[i - 1] + "°")) : "--°";
                    string gpuHeader = fanTableOk ? (i == 0 ? ("<" + tables.GpuTemps[0] + "°") : (tables.GpuTemps[i - 1] + "°")) : "--°";
                    int cpuSpeed = fanTableOk ? tables.CpuSpeeds[i] : MsiAcpi.MinSafeFanFloor[i];
                    int gpuSpeed = fanTableOk ? tables.GpuSpeeds[i] : MsiAcpi.MinSafeFanFloor[i];

                    _pnlFanCurve.Controls.Add(new Label { Text = cpuHeader, ForeColor = TextMuted, Font = UiFonts.Regular80, Location = new Point(cx, S(4)), Size = new Size(colW - S(4), S(17)), TextAlign = ContentAlignment.MiddleCenter, UseMnemonic = false });
                    _cpuNum[i] = CreateFanInput(cx, S(22), colW - S(6), cpuSpeed, canEditFans);
                    _pnlFanCurve.Controls.Add(_cpuNum[i]);

                    _pnlFanCurve.Controls.Add(new Label { Text = gpuHeader, ForeColor = TextMuted, Font = UiFonts.Regular80, Location = new Point(cx, S(62)), Size = new Size(colW - S(4), S(17)), TextAlign = ContentAlignment.MiddleCenter, UseMnemonic = false });
                    _gpuNum[i] = CreateFanInput(cx, S(80), colW - S(6), gpuSpeed, canEditFans);
                    _pnlFanCurve.Controls.Add(_gpuNum[i]);
                    int k = i;
                    _cpuNum[i].ValueChanged += delegate { if (_chkCurveLock != null && _chkCurveLock.Visible && _chkCurveLock.Checked) _gpuNum[k].Value = _cpuNum[k].Value; };
                }
                BuildCurveLinkControls(canEditFans);

                _btnApplyFans = CreateButton("Apply Custom Curves", cpad, S(186), S(268), S(30));
                _btnApplyFans.BackColor = AccentBlue;
                _btnApplyFans.FlatAppearance.BorderColor = AccentBlue;
                _btnApplyFans.Enabled = canEditFans;
                _btnApplyFans.Click += delegate { ApplyFanCurves(); };

                _btnResetAuto = CreateButton("Switch Back to Auto", cpad, S(186), w - cpad * 2, S(30));
                _btnResetAuto.Enabled = _acpi != null && _acpi.CanWrite;
                _btnResetAuto.Click += delegate
                {
                    if (_acpi != null && _acpi.CanWrite)
                    {
                        bool autoOk = _acpi.RestoreAutoFanMode(FanMode.Auto);
                        if (autoOk)
                        {
                            _settings.ClearCustomFanAutoApply();
                            string ignoreErr;
                            _settings.Save(out ignoreErr);

                            FanTables restoredTables;
                            if (_acpi.TryReadFanTables(out restoredTables))
                            {
                                for (int i = 0; i < 7; i++)
                                {
                                    _cpuNum[i].Value = Math.Max(0, Math.Min(MsiAcpi.MaxFanSpeedPct, restoredTables.CpuSpeeds[i]));
                                    _gpuNum[i].Value = Math.Max(0, Math.Min(MsiAcpi.MaxFanSpeedPct, restoredTables.GpuSpeeds[i]));
                                }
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
                            _lblFanResult.Text = "Automatic fan control restored — fans will slow down over a few seconds.";
                            _lblFanResult.ForeColor = AccentGreen;
                        }
                        else
                        {
                            _lblFanResult.Text = "Failed to switch back to automatic fan control.";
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
                    Location = new Point(cpad, S(224)),
                    Size = new Size(w - cpad * 2, S(24)),
                    UseMnemonic = false
                };

                cardFan.Controls.AddRange(new Control[] { _btnFanTabManual, _btnFanTabCurve, _pnlFanManual, _pnlFanCurve, _btnApplyFans, _btnResetAuto, _lblFanResult });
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
            SetWinPowerFeedback(ok ? ("CPU Turbo Boost set to " + mode + ".") : "Failed to set CPU Turbo Boost.", ok);
            RefreshWinPower();
        }

        private void ApplyWinPower(WindowsPowerMode mode)
        {
            bool ok = SystemTuning.SetWindowsPowerMode(mode);
            SetWinPowerFeedback(ok ? ("Windows Power Mode set to " + mode + ".") : "Failed to set Windows Power Mode.", ok);
            RefreshWinPower();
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

                    if (s.CrashGuardTriggered)
                    {
                        _lblRyzenResult.Text = "Auto-apply was turned off: the PC crashed or lost power right after your CPU tuning was applied. Tick it again if the tuning wasn't the cause.";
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
                        _sldCo.SetValueSilently(s.CoAllCore);
                        _lblCoVal.Text = _sldCo.Value.ToString();

                        _chkTdp.Checked = s.TdpEnabled;
                        _sldTdp.SetValueSilently(s.TdpWatts);
                        _lblTdpVal.Text = _sldTdp.Value + " W";

                        _chkTemp.Checked = s.TempEnabled;
                        _sldTemp.SetValueSilently(s.TempLimitC);
                        _lblTempVal.Text = _sldTemp.Value + " °C";

                        _chkAutoApply.Checked = s.AutoApplyOnStartup;
                    }
                    finally
                    {
                        _loading = false;
                    }

                    if (s.CrashGuardTriggered)
                    {
                        _lblRyzenResult.Text = "Auto-apply was turned off: the PC crashed or lost power right after your CPU tuning was applied. Tick it again if the tuning wasn't the cause.";
                        _lblRyzenResult.ForeColor = AccentAmber;
                    }

                    if (IsStrix)
                    {
                        _loading = true;
                        try { _chkCo.Checked = false; _chkTdp.Checked = false; _chkTemp.Checked = false; _chkAutoApply.Checked = false; }
                        finally { _loading = false; }
                        bool pawn = RyzenSmuController.IsPawnIoInstalled();
                        _lblRyzenResult.Text = pawn
                            ? "Ryzen AI 300 tuning is being tested. Please send a Hardware Report: tray icon → Save Hardware Report."
                            : "Ryzen AI 300 tuning is being tested. Click Install PawnIO above, then send a Hardware Report (tray icon → Save Hardware Report).";
                        _lblRyzenResult.ForeColor = AccentAmber;
                    }
                }
            }

            if (_cats.ShowWindowsPower)
            {
                RefreshWinPower();
            }
        }

        private bool IsStrix { get { return !_isIntelMode && _smu != null && _smu.CpuKind == RyzenCpuKind.StrixPoint; } }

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
                ? "Preset loaded — click 'Apply Intel Tuning' to write power & temp limits."
                : "Preset loaded — click 'Apply Ryzen Tuning' to send to SMU.");
            _lblRyzenResult.ForeColor = AccentBlue;
        }

        private void RunPawnIoInstall()
        {
            if (_btnInstallPawn == null || _installingPawnIo) return;
            _installingPawnIo = true;
            _btnInstallPawn.Enabled = false;
            _btnInstallPawn.Text = "Installing...";
            _lblPawnStatus.ForeColor = AccentBlue;
            _lblPawnStatus.Text = "Downloading pinned PawnIO v2.2.0...";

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
                                string ver = RyzenSmuController.GetInstalledPawnIoVersion() ?? "installed";
                                _lblPawnStatus.Text = "PawnIO v" + ver + " (WHQL-signed, HVCI safe) — Ready";
                                _lblPawnStatus.ForeColor = AccentGreen;
                                _btnInstallPawn.Visible = false;
                                _lblRyzenResult.Text = IsStrix
                                    ? "PawnIO installed. Now save a Hardware Report (tray icon → Save Hardware Report) and send us the file."
                                    : _isIntelMode
                                    ? "PawnIO installed & verified! You can apply Intel Watt & Temp limits now."
                                    : "PawnIO installed & verified! You can apply Ryzen CO & TDP tuning now.";
                                _lblRyzenResult.ForeColor = AccentGreen;
                            }
                            else
                            {
                                _lblPawnStatus.Text = "PawnIO install failed";
                                _lblPawnStatus.ForeColor = AccentAmber;
                                _lblRyzenResult.Text = err;
                                _lblRyzenResult.ForeColor = AccentAmber;
                                _btnInstallPawn.Text = "Retry Install";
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

        private void ApplyRyzenTuning()
        {
            if (_chkCo == null) return;

            if (!_chkCo.Checked && !_chkTdp.Checked && !_chkTemp.Checked)
            {
                if (!_chkAutoApply.Checked)
                {
                    _settings.UpdateRyzenPreferences(false, false, _sldCo.Value, false, _sldTdp.Value, false, _sldTemp.Value);
                    string disErr;
                    if (_settings.Save(out disErr))
                    {
                        _lblRyzenResult.Text = "Auto-apply disabled; check CO, TDP, or Temp to apply SMU values.";
                        _lblRyzenResult.ForeColor = TextMuted;
                    }
                    else
                    {
                        _lblRyzenResult.Text = "Failed to save settings: " + disErr;
                        _lblRyzenResult.ForeColor = AccentAmber;
                    }
                    return;
                }

                _lblRyzenResult.Text = "Check at least one option (CO, TDP, or Temp) to apply.";
                _lblRyzenResult.ForeColor = AccentAmber;
                return;
            }

            RyzenApplyResult res = _settings.ApplyWithCrashGuard(
                _smu,
                _chkCo.Checked ? (int?)_sldCo.Value : null,
                _chkTdp.Checked ? (int?)_sldTdp.Value : null,
                _chkTemp.Checked ? (int?)_sldTemp.Value : null);

            bool enableAuto = _chkAutoApply.Checked && res.Ok;
            if (_chkAutoApply.Checked && !res.Ok)
            {
                _loading = true;
                _chkAutoApply.Checked = false;
                _loading = false;
            }

            _settings.UpdateRyzenPreferences(
                enableAuto,
                _chkCo.Checked, _sldCo.Value,
                _chkTdp.Checked, _sldTdp.Value,
                _chkTemp.Checked, _sldTemp.Value);

            string saveErr;
            bool saved = _settings.Save(out saveErr);

            if (!res.Ok)
            {
                _lblRyzenResult.Text = res.Summary;
                _lblRyzenResult.ForeColor = AccentAmber;
            }
            else if (!saved)
            {
                _lblRyzenResult.Text = "Applied (" + res.Summary + "), but settings save failed: " + saveErr;
                _lblRyzenResult.ForeColor = AccentAmber;
            }
            else
            {
                SetAppliedMessage(res.Summary, enableAuto);
            }
        }

        private void ApplyIntelTuning()
        {
            if (_chkCo == null) return;

            bool uvChecked = _chkUv != null && _chkUv.Checked;
            if (!_chkCo.Checked && !_chkTdp.Checked && !_chkTemp.Checked && !uvChecked)
            {
                if (!_chkAutoApply.Checked)
                {
                    _settings.UpdateIntelPreferences(false, false, _sldCo.Value, false, _sldTdp.Value, false, _sldTemp.Value);
                    if (_sldUv != null) _settings.UpdateIntelUndervolt(false, _sldUv.Value, _sldUvCache.Value, _chkUvLink.Checked);
                    string disErr;
                    if (_settings.Save(out disErr))
                    {
                        _lblRyzenResult.Text = "Auto-apply disabled; check PL1, PL2, or Temp to apply Intel limits.";
                        _lblRyzenResult.ForeColor = TextMuted;
                    }
                    else
                    {
                        _lblRyzenResult.Text = "Failed to save settings: " + disErr;
                        _lblRyzenResult.ForeColor = AccentAmber;
                    }
                    return;
                }

                _lblRyzenResult.Text = "Check at least one option (PL1, PL2, Temp or Undervolt) to apply.";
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

            // Undervolt blocked by the BIOS/CPU: untick it so auto-apply doesn't retry it on every boot.
            if (res.UndervoltBlocked && _chkUv != null)
            {
                _loading = true;
                _chkUv.Checked = false;
                _loading = false;
                uvChecked = false;
            }

            bool enableAuto = _chkAutoApply.Checked && res.Ok;
            if (_chkAutoApply.Checked && !res.Ok)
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

            if (!res.Ok)
            {
                _lblRyzenResult.Text = res.Summary;
                _lblRyzenResult.ForeColor = AccentAmber;
            }
            else if (!saved)
            {
                _lblRyzenResult.Text = "Applied (" + res.Summary + "), but settings save failed: " + saveErr;
                _lblRyzenResult.ForeColor = AccentAmber;
            }
            else
            {
                SetAppliedMessage(res.Summary, enableAuto);
                if (res.UndervoltBlocked) _lblRyzenResult.ForeColor = AccentAmber;
            }

            // Remember what was applied so the live poll can tell when something else resets it.
            if (res.Ok)
            {
                if (res.PowerLimitsChanged && saved) _lblRyzenResult.Text += " " + IntelApplyResult.HwinfoHint;
                _intelWantPl1 = _chkCo.Checked ? (int?)_sldCo.Value : null;
                _intelWantPl2 = _chkTdp.Checked ? (int?)_sldTdp.Value : null;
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
                parts.Add(string.Format(CultureInfo.InvariantCulture, "PL1 is {0:F0} W", d.Pl1Watts));
            if (_intelWantPl2.HasValue && Math.Abs(d.Pl2Watts - _intelWantPl2.Value) > 1.5)
                parts.Add(string.Format(CultureInfo.InvariantCulture, "PL2 is {0:F0} W", d.Pl2Watts));
            if (_intelWantTemp.HasValue && d.TjMaxC > 0 && d.EffectiveTempLimitC != Math.Max(IntelMsrController.MinTempC, Math.Min(_intelWantTemp.Value, d.TjMaxC)))
                parts.Add(string.Format(CultureInfo.InvariantCulture, "temp limit is {0}°C", d.EffectiveTempLimitC));
            if (parts.Count == 0) return null;
            return "Something changed your limits again (" + string.Join(", ", parts.ToArray()) +
                   "). Close other tuning apps (ThrottleStop, XTU) or check the laptop's power mode, then Apply again.";
        }

        private void SetAppliedMessage(string summary, bool autoApply)
        {
            string tail;
            Color color = AccentGreen;
            if (!autoApply)
                tail = " Not kept after a reboot (tick Auto-apply to keep it).";
            else if (StartupTask.IsEnabled())
                tail = " Kept after reboot and sleep (60 s safety check).";
            else
            {
                tail = " To keep it after a reboot, turn on Run on Startup in the main window.";
                color = AccentAmber;
            }
            _lblRyzenResult.Text = "Applied: " + summary + "." + tail;
            _lblRyzenResult.ForeColor = color;
        }

        private static string IntelLimitsText(IntelMsrDiagnostics d, double mmioPl1, double mmioPl2)
        {
            // The CPU obeys the lower of MSR 0x610 and the firmware's MMIO copy; show the one that actually wins.
            double pl1 = mmioPl1 > 0 ? Math.Min(d.Pl1Watts, mmioPl1) : d.Pl1Watts;
            double pl2 = mmioPl2 > 0 ? Math.Min(d.Pl2Watts, mmioPl2) : d.Pl2Watts;
            bool capped = pl1 + 0.5 < d.Pl1Watts || pl2 + 0.5 < d.Pl2Watts;
            return string.Format(CultureInfo.InvariantCulture, "Limits now: PL1 {0:F0} W · PL2 {1:F0} W · {2}°C", pl1, pl2, d.EffectiveTempLimitC) +
                   (capped ? " (power mode cap)" : "");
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

        private void RefreshIntelLive()
        {
            if (_intelLiveBusy || _intel == null || IsDisposed) return;
            _intelLiveBusy = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                double watts; uint bits;
                bool ok = false;
                IntelMsrDiagnostics diag = null;
                double mPl1 = 0, mPl2 = 0;
                try
                {
                    ok = _intel.TryReadLivePower(out watts, out bits);
                    diag = _intel.ReadDiagnostics();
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
                            _lblIntelLive.Text = string.Format(CultureInfo.InvariantCulture, "Using {0:F0} W", _intelLiveW) + (reason != null ? " · " + reason : "");
                            _lblIntelLive.ForeColor = reason == "temp limit" ? AccentAmber : AccentBlue;
                        }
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
        }

        private void UpdateManualFanLabels()
        {
            if (_lblFanManualVal != null && _sldFanManual != null)
            {
                if (_sldFanManual.IsDragging)
                {
                    int val = _sldFanManual.Value;
                    Color accent = val >= 135 ? AccentRed : (val > 100 ? AccentAmber : AccentBlue);
                    _sldFanManual.SetAccentColor(accent);
                    _lblFanManualVal.ForeColor = accent;
                    _lblFanManualVal.Text = val > 100
                        ? string.Format("Manual: {0}% (Boost)", val)
                        : string.Format("Manual: {0}%", val);
                }
                else if (_liveCoolerBoost)
                {
                    _sldFanManual.SetValueSilently(MsiAcpi.MaxFanSpeedPct);
                    _sldFanManual.SetAccentColor(AccentRed);
                    _lblFanManualVal.ForeColor = AccentRed;
                    _lblFanManualVal.Text = "Cooler Boost (Max)";
                }
                else if (_liveFanMode == FanMode.Auto)
                {
                    int shown = _liveDutyPct >= 0
                        ? Math.Max(0, Math.Min(MsiAcpi.MaxFanSpeedPct, _liveDutyPct))
                        : _sldFanManual.Value;
                    _sldFanManual.SetValueSilently(shown);
                    _sldFanManual.SetAccentColor(AccentGreen);
                    _lblFanManualVal.ForeColor = AccentGreen;
                    _lblFanManualVal.Text = string.Format("Auto ({0}%)", shown);
                }
                else if (_liveFanMode == FanMode.Silent)
                {
                    int shown = _liveDutyPct >= 0
                        ? Math.Max(0, Math.Min(MsiAcpi.MaxFanSpeedPct, _liveDutyPct))
                        : _sldFanManual.Value;
                    _sldFanManual.SetValueSilently(shown);
                    _sldFanManual.SetAccentColor(AccentGreen);
                    _lblFanManualVal.ForeColor = AccentGreen;
                    _lblFanManualVal.Text = string.Format("Silent ({0}%)", shown);
                }
                else
                {
                    int val = _sldFanManual.Value;
                    Color accent = val >= 135 ? AccentRed : (val > 100 ? AccentAmber : AccentBlue);
                    _sldFanManual.SetAccentColor(accent);
                    _lblFanManualVal.ForeColor = accent;
                    _lblFanManualVal.Text = val > 100
                        ? string.Format("Manual: {0}% (Boost)", val)
                        : string.Format("Manual: {0}%", val);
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
                _btnResetAuto.Text = autoActive ? "Auto Fan Control (Active)" : "Switch Back to Auto";
                StyleButton(_btnResetAuto, autoActive, AccentGreen);
            }
            if (_lblCpuRpmLive != null)
            {
                _lblCpuRpmLive.Text = "CPU Fan: " + (_liveCpuRpm >= 0 ? (_liveCpuRpm + " RPM") : "-- RPM");
            }
            if (_lblGpuRpmLive != null)
            {
                _lblGpuRpmLive.Text = "GPU Fan: " + (_liveGpuRpm >= 0 ? (_liveGpuRpm + " RPM") : "-- RPM");
            }
        }

        private void RefreshFanRpmsAsync()
        {
            if (_acpi == null || IsDisposed || !IsHandleCreated) return;
            if (Interlocked.CompareExchange(ref _rpmReadInFlight, 1, 0) != 0) return;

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
                                if (IsDisposed) return;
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
                if (!manualMode)
                {
                    _btnApplyFans.Text = "Apply Custom Curves";
                    StyleButton(_btnApplyFans, true, AccentBlue);
                }
            }
            if (_btnResetAuto != null)
            {
                if (manualMode)
                {
                    _btnResetAuto.Location = new Point(_fanCpad, S(186));
                    _btnResetAuto.Size = new Size(_fanCardW - _fanCpad * 2, S(30));
                }
                else
                {
                    _btnResetAuto.Location = new Point(_fanCpad + S(276), S(186));
                    _btnResetAuto.Size = new Size(_fanCardW - _fanCpad * 2 - S(276), S(30));
                }
            }
            UpdateManualFanLabels();
            if (_lblFanResult != null)
            {
                if (!_fanTableOk)
                {
                    _lblFanResult.Text = "Fan control unavailable on this laptop.";
                    _lblFanResult.ForeColor = AccentAmber;
                }
                else
                {
                    _lblFanResult.Text = manualMode
                        ? "Applies on release (0–100% normal, 101–150% boost). Hover ⓘ for details."
                        : "Edit speeds (0–150%) per temp, then click Apply. Hover ⓘ for details.";
                    _lblFanResult.ForeColor = TextMuted;
                }
            }
        }

        private void ApplyManualFanSpeed()
        {
            if (_lblFanResult == null || _sldFanManual == null) return;
            if (_acpi == null || !_acpi.CanWrite)
            {
                _lblFanResult.Text = "EC writes are locked.";
                _lblFanResult.ForeColor = AccentAmber;
                return;
            }

            if (_fanCheckRunning) return;
            bool sep = _fanLink == FanLinkState.Separate && _sldFanCpu != null;
            int cpuPct = sep ? _sldFanCpu.Value : _sldFanManual.Value;
            int gpuPct = sep ? _sldFanGpu.Value : _sldFanManual.Value;
            int pct = Math.Max(cpuPct, gpuPct);
            string what = cpuPct == gpuPct ? cpuPct + "%" : "CPU " + cpuPct + "% / GPU " + gpuPct + "%";
            int[] cpu = FanLink.Flat(cpuPct);
            int[] gpu = FanLink.Flat(gpuPct);

            FanApplyResult res = _acpi.ApplyCustomFanSpeeds(cpu, gpu);
            if (res.Ok)
            {
                FanTables verified;
                int[] shownCpu = _acpi.TryReadFanTables(out verified) ? verified.CpuSpeeds : res.AppliedCpuSpeeds;
                int[] shownGpu = verified != null ? verified.GpuSpeeds : res.AppliedGpuSpeeds;

                for (int i = 0; i < 7; i++)
                {
                    _cpuNum[i].Value = Math.Max(0, Math.Min(MsiAcpi.MaxFanSpeedPct, shownCpu[i]));
                    _gpuNum[i].Value = Math.Max(0, Math.Min(MsiAcpi.MaxFanSpeedPct, shownGpu[i]));
                }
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
                    _lblFanResult.Text = string.Format("Fans set to {0}, but save failed: {1}", what, saveErr);
                    _lblFanResult.ForeColor = AccentAmber;
                }
                else
                {
                    if (pct < 60)
                        _lblFanResult.Text = string.Format("Fans set to {0} & saved (will still speed up if temps get high).", what);
                    else if (pct <= 100)
                        _lblFanResult.Text = string.Format("Fans set to {0} & saved (auto-restored on startup/wake).", what);
                    else
                        _lblFanResult.Text = string.Format("Fans set to {0} & saved (high-speed range — switch to Extreme if capped).", what);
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

        private void ApplyFanCurves()
        {
            if (_lblFanResult == null || _fanCheckRunning) return;
            if (_acpi == null || !_acpi.CanWrite)
            {
                _lblFanResult.Text = "EC writes are locked.";
                _lblFanResult.ForeColor = AccentAmber;
                return;
            }

            int[] cpu = new int[7];
            int[] gpu = new int[7];
            for (int i = 0; i < 7; i++)
            {
                cpu[i] = (int)_cpuNum[i].Value;
                gpu[i] = (int)_gpuNum[i].Value;
            }

            FanApplyResult res = _acpi.ApplyCustomFanSpeeds(cpu, gpu);
            if (res.Ok)
            {
                FanTables verified;
                int[] shownCpu = _acpi.TryReadFanTables(out verified) ? verified.CpuSpeeds : res.AppliedCpuSpeeds;
                int[] shownGpu = verified != null ? verified.GpuSpeeds : res.AppliedGpuSpeeds;

                for (int i = 0; i < 7; i++)
                {
                    _cpuNum[i].Value = Math.Max(0, Math.Min(MsiAcpi.MaxFanSpeedPct, shownCpu[i]));
                    _gpuNum[i].Value = Math.Max(0, Math.Min(MsiAcpi.MaxFanSpeedPct, shownGpu[i]));
                }
                _settings.UpdateCustomFanSettings(true, res.AppliedCpuSpeeds, res.AppliedGpuSpeeds);
                string saveErr;
                bool saved = _settings.Save(out saveErr);

                _liveFanMode = FanMode.Advanced;
                _liveCoolerBoost = false;
                UpdateManualFanLabels();
                if (saved)
                {
                    _lblFanResult.Text = "Custom CPU & GPU fan curves applied & saved (auto-restored on startup/wake).";
                    _lblFanResult.ForeColor = AccentGreen;
                }
                else
                {
                    _lblFanResult.Text = "Custom fan curves applied, but save failed: " + saveErr;
                    _lblFanResult.ForeColor = AccentAmber;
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

        // ---- separate fans: two sliders + lock, curve lock, follow the hotter chip, fan check ----

        private void BuildSeparateFanControls(FanTables tables, bool canEdit)
        {
            int x = _fanInnerX, iw = _fanInnerW, pw = _pnlFanManual.Width;
            int c0 = tables != null ? Math.Max(0, Math.Min(MsiAcpi.MaxFanSpeedPct, tables.CpuSpeeds[0])) : 50;
            int g0 = tables != null ? Math.Max(0, Math.Min(MsiAcpi.MaxFanSpeedPct, tables.GpuSpeeds[0])) : 50;
            bool locked = _settings.GetExtraBool(FanLink.KeyLock, true);
            if (locked) g0 = c0 = Math.Max(c0, g0);

            var lblCpu = new Label { Text = "CPU fan", ForeColor = AccentBlue, Font = UiFonts.Semibold85, Location = new Point(x, S(4)), AutoSize = true, UseMnemonic = false };
            _lblFanCpuVal = new Label { ForeColor = AccentBlue, Font = UiFonts.Semibold85, TextAlign = ContentAlignment.TopRight, Location = new Point(pw - x - S(260), S(4)), Size = new Size(S(260), S(18)), UseMnemonic = false };
            _sldFanCpu = new ModernSlider(0, MsiAcpi.MaxFanSpeedPct, c0, 5, AccentBlue) { BackColor = BgCard, Enabled = canEdit, Location = new Point(x - S(4), S(22)), Size = new Size(iw + S(8), S(26)) };
            var lblGpu = new Label { Text = "GPU fan", ForeColor = AccentGreen, Font = UiFonts.Semibold85, Location = new Point(x, S(52)), AutoSize = true, UseMnemonic = false };
            _lblFanGpuVal = new Label { ForeColor = AccentGreen, Font = UiFonts.Semibold85, TextAlign = ContentAlignment.TopRight, Location = new Point(pw - x - S(260), S(52)), Size = new Size(S(260), S(18)), UseMnemonic = false };
            _sldFanGpu = new ModernSlider(0, MsiAcpi.MaxFanSpeedPct, g0, 5, AccentGreen) { BackColor = BgCard, Enabled = canEdit, Location = new Point(x - S(4), S(70)), Size = new Size(iw + S(8), S(26)) };
            _chkFanLock = new CheckBox { Text = "Lock both fans to the same speed", ForeColor = TextPrimary, Font = UiFonts.Regular80, Location = new Point(x, S(100)), AutoSize = true, Checked = locked, Enabled = canEdit, UseMnemonic = false };

            _sldFanCpu.ValueChanged += delegate { OnSepSliderMoved(_sldFanCpu, _sldFanGpu); };
            _sldFanGpu.ValueChanged += delegate { OnSepSliderMoved(_sldFanGpu, _sldFanCpu); };
            _sldFanCpu.ValueCommitted += delegate { ApplyManualFanSpeed(); };
            _sldFanGpu.ValueCommitted += delegate { ApplyManualFanSpeed(); };
            _chkFanLock.CheckedChanged += delegate
            {
                _settings.SetExtra(FanLink.KeyLock, _chkFanLock.Checked);
                string e; _settings.Save(out e);
                if (_chkFanLock.Checked && _sldFanCpu.Value != _sldFanGpu.Value)
                {
                    int v = Math.Max(_sldFanCpu.Value, _sldFanGpu.Value);
                    _sldFanCpu.SetValueSilently(v); _sldFanGpu.SetValueSilently(v);
                    if (_liveFanMode == FanMode.Advanced) ApplyManualFanSpeed();
                }
            };

            _btnFanCheck = CreateButton("Check fans", 0, 0, S(120), S(22));
            _btnFanCheck.Font = UiFonts.Regular80;
            _btnFanCheck.Enabled = canEdit;
            _btnFanCheck.Click += delegate { RunFanCheck(false); };
            _toolTip.SetToolTip(_btnFanCheck,
                "Checks whether this laptop can run the CPU and GPU fans at different speeds (about " + FanLink.CheckSeconds + " s).\n" +
                "The GPU fan gets louder for a moment, then everything goes back to how it was.");
            _toolTip.SetToolTip(_chkFanLock, "Moving one slider moves the other, e.g. 70% for both.");

            _fanSepCtrls.AddRange(new Control[] { lblCpu, _lblFanCpuVal, _sldFanCpu, lblGpu, _lblFanGpuVal, _sldFanGpu, _chkFanLock });
            _pnlFanManual.Controls.AddRange(_fanSepCtrls.ToArray());
            _pnlFanManual.Controls.Add(_btnFanCheck);
            _btnFanCheck.BringToFront();
        }

        private void BuildCurveLinkControls(bool canEdit)
        {
            int x = _fanInnerX;
            _chkCurveLock = new CheckBox { Text = "Same curve for both fans", ForeColor = TextPrimary, Font = UiFonts.Regular80, Location = new Point(x, S(104)), AutoSize = true, Enabled = canEdit, Checked = _settings.GetExtraBool(FanLink.KeyCurveLock, false), UseMnemonic = false };
            _chkFollowHot = new CheckBox { Text = "Both fans follow the hotter chip", ForeColor = TextPrimary, Font = UiFonts.Regular80, AutoSize = true, Enabled = canEdit, Checked = _settings.GetExtraBool(FanLink.KeyFollowHotter, false), UseMnemonic = false };
            _chkFollowHot.Location = new Point(_pnlFanCurve.Width - x - _chkFollowHot.PreferredSize.Width, S(104));
            _toolTip.SetToolTip(_chkCurveLock, "The GPU fan uses the same speeds as the CPU fan (each still reacts to its own chip's temperature).");
            _toolTip.SetToolTip(_chkFollowHot,
                "When one chip gets hot, both fans speed up together, so the CPU and GPU fans never drift far apart.\n" +
                "Works with the custom curve after you click Apply. M-Helper checks every 2 s.");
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
                        ? (_settings.GetCustomFanSettings().Enabled ? "Both fans now follow the hotter chip." : "Click Apply Custom Curves to start following the hotter chip.")
                        : "Each fan follows its own chip again.";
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

        private void OnSepSliderMoved(ModernSlider moved, ModernSlider other)
        {
            if (_chkFanLock != null && _chkFanLock.Checked && other.Value != moved.Value) other.SetValueSilently(moved.Value);
            if (moved.IsDragging && _lblFanResult != null)
            {
                _lblFanResult.Text = _chkFanLock.Checked
                    ? string.Format("Release slider to set both fans to {0}%...", moved.Value)
                    : string.Format("Release slider to set CPU {0}% / GPU {1}%...", _sldFanCpu.Value, _sldFanGpu.Value);
                _lblFanResult.ForeColor = moved.Value > 100 ? AccentAmber : AccentBlue;
            }
            UpdateManualFanLabels();
        }

        private void UpdateSepFanLabel(ModernSlider sld, Label lbl, string name, int duty, int rpm, Color baseColor)
        {
            string rpmText = rpm >= 0 ? " · " + rpm + " RPM" : "";
            bool dragging = _sldFanCpu.IsDragging || _sldFanGpu.IsDragging;
            if (dragging || _liveFanMode == FanMode.Advanced)
            {
                int v = sld.Value;
                Color accent = v >= 135 ? AccentRed : (v > 100 ? AccentAmber : baseColor);
                sld.SetAccentColor(accent);
                lbl.ForeColor = accent;
                lbl.Text = (v > 100 ? "Manual " + v + "% (Boost)" : "Manual " + v + "%") + rpmText;
            }
            else if (_liveCoolerBoost)
            {
                sld.SetValueSilently(MsiAcpi.MaxFanSpeedPct);
                sld.SetAccentColor(AccentRed);
                lbl.ForeColor = AccentRed;
                lbl.Text = "Cooler Boost" + rpmText;
            }
            else
            {
                string m = _liveFanMode == FanMode.Silent ? "Silent" : "Auto";
                if (duty > 0) { sld.SetValueSilently(Math.Min(MsiAcpi.MaxFanSpeedPct, duty)); m += " (" + duty + "%)"; }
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
            foreach (Control c in _fanSingleCtrls) c.Visible = !sep;
            foreach (Control c in _fanSepCtrls) c.Visible = sep;
            int pw = _pnlFanManual.Width;
            _btnFanCheck.Text = _fanLink == FanLinkState.Unknown ? "Check fans" : "Check again";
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
                Text = "Can your CPU and GPU fans run at different speeds? M-Helper can check (about " + FanLink.CheckSeconds +
                       " s). The GPU fan gets loud for a moment, then everything goes back to how it was. " +
                       "If they can, you get a slider for each fan.",
                ForeColor = TextPrimary, Font = UiFonts.Regular80,
                Location = new Point(x, S(4)), Size = new Size(iw, S(64)), UseMnemonic = false
            };
            var btnYes = CreateButton("Check now", x, S(76), S(150), S(30));
            StyleButton(btnYes, true, AccentBlue);
            var btnNo = CreateButton("Not now", x + S(160), S(76), S(120), S(30));
            btnYes.Click += delegate { HideFanCheckPrompt(); RunFanCheck(false); };
            btnNo.Click += delegate
            {
                _settings.SetExtra(FanLink.KeyLinkTried, FanLink.FwId(_acpi));
                string e; _settings.Save(out e);
                HideFanCheckPrompt();
                _lblFanResult.Text = "OK. You can check later with the Check fans button.";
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
            if (_fanCheckRunning || _acpi == null || !_acpi.CanWrite) return;
            _fanCheckRunning = true;
            _settings.SetExtra(FanLink.KeyLinkTried, FanLink.FwId(_acpi));
            _btnFanCheck.Enabled = false;
            _sldFanManual.Enabled = false;
            if (_sldFanCpu != null) { _sldFanCpu.Enabled = false; _sldFanGpu.Enabled = false; }
            string intro = automatic ? "First run: checking whether your fans can be set separately" : "Checking the fans";
            _lblFanResult.Text = intro + "... (" + FanLink.CheckSeconds + " s, the GPU fan gets louder for a moment)";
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
                        try { BeginInvoke((Action)(() => { if (!IsDisposed) _lblFanResult.Text = intro + "... " + s + " s left (the GPU fan gets louder for a moment)"; })); } catch { }
                    }, out msg);
                }
                catch (Exception ex) { msg = "Fan check failed: " + ex.Message; }
                if (IsDisposed || !IsHandleCreated) { if (st != FanLinkState.Unknown) { FanLink.Set(_settings, _acpi, st); string e0; _settings.Save(out e0); } _fanCheckRunning = false; return; }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        _fanCheckRunning = false;
                        if (st != FanLinkState.Unknown) { FanLink.Set(_settings, _acpi, st); _fanLink = st; }
                        string e; _settings.Save(out e);
                        bool can = _fanTableOk && _acpi.CanWrite;
                        _btnFanCheck.Enabled = can;
                        _sldFanManual.Enabled = can;
                        if (_sldFanCpu != null) { _sldFanCpu.Enabled = can; _sldFanGpu.Enabled = can; }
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
            var btn = new Button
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
            _toolTip.SetToolTip(badge, tipText);
            badge.Click += delegate { _toolTip.Show(tipText, badge, badge.Width / 2, badge.Height + S(4), 12000); };
            return badge;
        }

        private NumericUpDown CreateFanInput(int x, int y, int w, int val, bool enabled)
        {
            return new NumericUpDown
            {
                Minimum = 0, Maximum = MsiAcpi.MaxFanSpeedPct, Increment = 5,
                Value = Math.Max(0, Math.Min(MsiAcpi.MaxFanSpeedPct, val)),
                Enabled = enabled,
                Location = new Point(x, y), Size = new Size(w, S(24)),
                BackColor = BgButton, ForeColor = TextPrimary,
                BorderStyle = BorderStyle.FixedSingle,
                TextAlign = HorizontalAlignment.Center
            };
        }

        private void StyleButton(Button btn, bool active, Color activeColor)
        {
            btn.BackColor = active ? activeColor : BgButton;
            btn.FlatAppearance.MouseOverBackColor = active ? activeColor : BgButtonHover;
            btn.FlatAppearance.BorderColor = active ? activeColor : BorderSubtle;
        }
    }
}

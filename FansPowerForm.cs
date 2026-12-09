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
        private static readonly Color BgWindow = UiTheme.BgWindow;
        private static readonly Color BgCard = UiTheme.BgCard;
        private static readonly Color BgButton = UiTheme.BgButton;
        private static readonly Color BgButtonHover = UiTheme.BgButtonHover;
        private static readonly Color BorderSubtle = UiTheme.BorderSubtle;
        private static readonly Color TextPrimary = UiTheme.TextPrimary;
        private static readonly Color TextMuted = UiTheme.TextMuted;
        private static readonly Color AccentBlue = UiTheme.AccentBlue;
        private static readonly Color AccentRed = UiTheme.AccentRed;
        private static readonly Color AccentGreen = UiTheme.AccentGreen;
        private static readonly Color AccentAmber = UiTheme.AccentAmber;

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
        private DarkCheckBox _chkCo;
        private Label _lblCoVal;
        private ModernSlider _sldCo;
        private DarkCheckBox _chkTdp;
        private Label _lblTdpVal;
        private ModernSlider _sldTdp;
        private DarkCheckBox _chkTemp;
        private Label _lblTempVal;
        private ModernSlider _sldTemp;
        private DarkCheckBox _chkUv;       // Intel only
        private DarkCheckBox _chkAutoApply;
        private SegmentedPillTrack _segModeProfile;
        private int _selectedModeProfile = 1;
        private Label _lblRyzenResult;

        // Windows Power & Boost (null if ShowWindowsPower == false)
        private Button _btnBoostOff, _btnBoostEff, _btnBoostAgg;
        private Button _btnPwrEff, _btnPwrBal, _btnPwrPerf;
        private ModernSlider _sldEpp;
        private Label _lblEppVal;
        private ModernSlider _sldMaxFreq;
        private Label _lblMaxFreqVal;
        private DarkNumericBox _numPl1;
        private DarkNumericBox _numPl2;
        private DarkNumericBox _numTemp;
        private DarkNumericBox _numUv;
        private DarkNumericBox _numEpp;
        private DarkNumericBox _numMaxFreq;
        private DarkCheckBox _chkAutoAcDc;
        private DarkCheckBox _chkBdProchot;
        private DarkCheckBox _chkModeDgpuSleep;
        private Label _lblWinPowerStatus;

        // Fan curves & manual sliders (unused if ShowCustomFanCurves == false)
        private readonly DarkNumericBox[] _cpuNum = new DarkNumericBox[7];
        private readonly DarkNumericBox[] _gpuNum = new DarkNumericBox[7];
        private FanCurveGraph _fanGraph;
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
        private FanMode _liveFanMode = FanMode.Unknown;
        private bool _liveCoolerBoost;
        private int _rpmReadInFlight;
        private int _fanCardW;
        private int _fanCpad;
        private Panel _hdr;
        private Button _btnClose;
        private Panel _body;
        private Panel _cardFan;
        private int _fanCardTopY;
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
            UiTheme.ConfigureDarkToolTip(_toolTip);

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
            Shown += delegate { ActiveControl = null; };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            UiChrome.ApplyRoundedDarkBorder(Handle, BorderSubtle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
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
            if (_cats.ShowWindowsPower && !(_isIntelMode && _cats.ShowRyzenTuning)) subParts.Add("Windows Power");
            if (_cats.ShowCustomFanCurves) subParts.Add("Fan Control");

            // --- CUSTOM DRAGGABLE DARK HEADER ---
            _hdr = new Panel { Location = new Point(1, 1), Size = new Size(ClientSize.Width - 2, S(40)), BackColor = BgWindow };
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
                Location = new Point(lblHdr.Left + lblHdr.PreferredWidth + S(12), S(14)),
                AutoSize = true,
                UseMnemonic = false
            };
            _btnClose = new PillButton
            {
                Text = "✕",
                CornerRadius = 8,
                InactiveFill = BgWindow,
                HoverFill = BgButtonHover,
                ForeColor = TextMuted,
                Size = new Size(S(28), S(26)),
                Location = new Point(_hdr.Width - pad - S(28), S(7)),
                Font = UiFonts.Semibold85
            };
            _btnClose.Click += delegate { if (!_installingPawnIo) Close(); };

            _hdr.MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            lblHdr.MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            lblHdrSub.MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            _hdr.Controls.AddRange(new Control[] { lblHdr, lblHdrSub, _btnClose });
            Controls.Add(_hdr);

            _body = new Panel { Location = new Point(1, _hdr.Bottom), Width = ClientSize.Width - 2, BackColor = BgWindow };
            _body.HandleCreated += delegate { UiTheme.ApplyDarkScrollBar(_body.Handle); };
            int y = S(4);

            // --- CARD 1: CPU TUNING (RYZEN SMU OR INTEL PL1/PL2 + TEMP) ---
            if (_cats.ShowRyzenTuning)
            {
                string cardTitle = _isIntelMode
                    ? "INTEL CPU TUNING (PL1 / PL2, TEMP & UNDERVOLT)"
                    : "RYZEN CPU TUNING (CURVE OPTIMIZER + TDP LIMITER)";
                string cardTip = _isIntelMode
                    ? "• PL1 / PL2 Watt Limits: Caps sustained (PL1) and short burst (PL2) CPU power in Watts via MSR 0x610.\n" +
                      "• CPU Temp Limit: Sets PROCHOT TCC Activation Offset via MSR 0x1A2 so the CPU throttles at your target °C.\n" +
                      "• BIOS Locks: If your BIOS locks MSR 0x610 or 0x1A2, unlock it in MSI Advanced BIOS (Left Alt + Right Ctrl + Right Shift + F2).\n" +
                      "• 60s Safety Guard: Startup/wake auto-apply automatically disables itself if the system crashes within 60 seconds."
                    : "• Curve Optimizer (CO): Negative values undervolt all CPU cores for lower temps and higher clocks.\n" +
                      "• TDP / Temp Limits: Caps sustained package power (W) and max CPU temperature (°C).\n" +
                      "• 60s Safety Guard: Startup/wake auto-apply automatically disables itself if the system crashes within 60 seconds.";

                var cardRyzen = CreateCard(pad - 1, y, w, _isIntelMode ? S(334) : S(312), _isIntelMode ? "CPU & POWER PROFILE (PER-MODE)" : cardTitle);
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
                    statusText = "PawnIO v" + pawnVer + " (WHQL-signed, HVCI safe) — Ready";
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
                    UiTheme.StylePillButton(_btnInstallPawn, false, AccentBlue, true);
                    _btnInstallPawn.Click += delegate { RunPawnIoInstall(); };
                    cardRyzen.Controls.Add(_btnInstallPawn);
                }

                cy += S(24);
                if (_isIntelMode)
                {
                    _segModeProfile = new SegmentedPillTrack("Extreme", "Balanced", "Silent", "Battery")
                    {
                        Location = new Point(cpad, cy),
                        Size = new Size(w - cpad * 2, S(28)),
                        SelectedIndex = _selectedModeProfile
                    };
                    _segModeProfile.SetSegmentAccents(AccentRed, AccentBlue, AccentGreen, AccentGreen);
                    _segModeProfile.SegmentClicked += delegate(int idx) { LoadModeProfileIntoUi(idx); };
                    cardRyzen.Controls.Add(_segModeProfile);

                    int colGap = S(14);
                    int colW = (w - cpad * 2 - colGap) / 2;
                    int col1X = cpad;
                    int col2X = cpad + colW + colGap;
                    int numW = S(80);
                    int numH = S(24);

                    cy += S(34);
                    _chkCo = new DarkCheckBox { Text = "PL1 (W)", ForeColor = TextPrimary, BackColor = BgCard, Font = UiFonts.Regular83, AutoSize = true, UseMnemonic = false };
                    _chkCo.Location = new Point(col1X, cy + Math.Max(0, (numH - _chkCo.Height) / 2));
                    _numPl1 = CreateTuningNum(col1X + colW - numW, cy, numW, IntelMsrController.MinPl1W, IntelMsrController.MaxPl1W, 5, 45);
                    _numPl1.ValueChanged += delegate { if (!_loading) _chkCo.Checked = true; };

                    _chkTdp = new DarkCheckBox { Text = "PL2 (W)", ForeColor = TextPrimary, BackColor = BgCard, Font = UiFonts.Regular83, AutoSize = true, UseMnemonic = false };
                    _chkTdp.Location = new Point(col2X, cy + Math.Max(0, (numH - _chkTdp.Height) / 2));
                    _numPl2 = CreateTuningNum(col2X + colW - numW, cy, numW, IntelMsrController.MinPl2W, IntelMsrController.MaxPl2W, 5, 65);
                    _numPl2.ValueChanged += delegate { if (!_loading) _chkTdp.Checked = true; };

                    cy += S(29);
                    _chkTemp = new DarkCheckBox { Text = "Temp (°C)", ForeColor = TextPrimary, BackColor = BgCard, Font = UiFonts.Regular83, AutoSize = true, UseMnemonic = false };
                    _chkTemp.Location = new Point(col1X, cy + Math.Max(0, (numH - _chkTemp.Height) / 2));
                    _numTemp = CreateTuningNum(col1X + colW - numW, cy, numW, IntelMsrController.MinTempC, IntelMsrController.MaxTempC, 1, 85);
                    _numTemp.ValueChanged += delegate { if (!_loading) _chkTemp.Checked = true; };

                    _chkUv = new DarkCheckBox { Text = "Undervolt (mV)", ForeColor = TextPrimary, BackColor = BgCard, Font = UiFonts.Regular83, AutoSize = true, UseMnemonic = false };
                    _chkUv.Location = new Point(col2X, cy + Math.Max(0, (numH - _chkUv.Height) / 2));
                    _numUv = CreateTuningNum(col2X + colW - numW, cy, numW, IntelMsrController.MinUvMv, IntelMsrController.MaxUvMv, 5, 0);
                    _numUv.ValueChanged += delegate { if (!_loading) _chkUv.Checked = true; };

                    cy += S(29);
                    var lblEpp = new Label { Text = "Speed Shift EPP (%)", ForeColor = TextMuted, BackColor = BgCard, Font = UiFonts.Regular82, Location = new Point(col1X, cy), Size = new Size(colW - numW - S(6), numH), TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };
                    _numEpp = CreateTuningNum(col1X + colW - numW, cy, numW, 0, 100, 5, SystemTuning.GetSpeedShiftEppPct());
                    _toolTip.SetToolTip(lblEpp, "0% = Max Performance, 100% = Max Battery / Cool");

                    int curFreq = SystemTuning.GetMaxCpuFreqMhz();
                    int initFreqVal = (curFreq <= 0 || curFreq > 4800) ? 0 : Math.Max(1200, Math.Min(4800, curFreq));
                    var lblFreq = new Label { Text = "Max MHz (0 = Max)", ForeColor = TextMuted, BackColor = BgCard, Font = UiFonts.Regular82, Location = new Point(col2X, cy), Size = new Size(colW - numW - S(6), numH), TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };
                    _numMaxFreq = CreateTuningNum(col2X + colW - numW, cy, numW, 0, 4800, 100, initFreqVal);
                    _toolTip.SetToolTip(lblFreq, "0 = Unlimited; or set e.g. 2200–3500 MHz to cap max CPU clock.");

                    cardRyzen.Controls.AddRange(new Control[] { _chkCo, _numPl1, _chkTdp, _numPl2, _chkTemp, _numTemp, _chkUv, _numUv, lblEpp, _numEpp, lblFreq, _numMaxFreq });

                    cy += S(33);
                    int bw3 = (w - cpad * 2 - gap * 2) / 3;
                    _btnBoostOff = CreateButton("Boost: Off", cpad, cy, bw3, S(25));
                    _btnBoostEff = CreateButton("Boost: Efficient", cpad + bw3 + gap, cy, bw3, S(25));
                    _btnBoostAgg = CreateButton("Boost: Aggressive", cpad + (bw3 + gap) * 2, cy, bw3, S(25));
                    _btnBoostOff.Click += delegate { ApplyCpuBoost(CpuBoostMode.Disabled); };
                    _btnBoostEff.Click += delegate { ApplyCpuBoost(CpuBoostMode.EfficientEnabled); };
                    _btnBoostAgg.Click += delegate { ApplyCpuBoost(CpuBoostMode.Aggressive); };
                    cardRyzen.Controls.AddRange(new Control[] { _btnBoostOff, _btnBoostEff, _btnBoostAgg });

                    cy += S(30);
                    _btnPwrEff = CreateButton("Win: Efficiency", cpad, cy, bw3, S(25));
                    _btnPwrBal = CreateButton("Win: Balanced", cpad + bw3 + gap, cy, bw3, S(25));
                    _btnPwrPerf = CreateButton("Win: Performance", cpad + (bw3 + gap) * 2, cy, bw3, S(25));
                    _btnPwrEff.Click += delegate { ApplyWinPower(WindowsPowerMode.BestPowerEfficiency); };
                    _btnPwrBal.Click += delegate { ApplyWinPower(WindowsPowerMode.Balanced); };
                    _btnPwrPerf.Click += delegate { ApplyWinPower(WindowsPowerMode.BestPerformance); };
                    cardRyzen.Controls.AddRange(new Control[] { _btnPwrEff, _btnPwrBal, _btnPwrPerf });

                    cy += S(32);
                    _chkAutoApply = new DarkCheckBox { Text = "Auto-apply boot", ForeColor = TextMuted, BackColor = BgCard, Font = UiFonts.Regular80, Location = new Point(cpad, cy), AutoSize = true, UseMnemonic = false };
                    _chkAutoAcDc = new DarkCheckBox { Text = "Auto AC/DC", Checked = _settings.GetAutoAcDcEnabled(), ForeColor = TextMuted, BackColor = BgCard, Font = UiFonts.Regular80, Location = new Point(_chkAutoApply.Right + S(20), cy), AutoSize = true, UseMnemonic = false };
                    _chkAutoAcDc.CheckedChanged += delegate
                    {
                        if (_loading) return;
                        _settings.SetAutoAcDcEnabled(_chkAutoAcDc.Checked);
                        string saveErr;
                        _settings.Save(out saveErr);
                    };
                    _chkBdProchot = new DarkCheckBox { Text = "BD PROCHOT", Checked = true, ForeColor = TextMuted, BackColor = BgCard, Font = UiFonts.Regular80, Location = new Point(_chkAutoAcDc.Right + S(20), cy), AutoSize = true, UseMnemonic = false };
                    _chkBdProchot.CheckedChanged += delegate
                    {
                        if (_loading || _intel == null) return;
                        string bdErr;
                        if (!_intel.SetBdProchot(_chkBdProchot.Checked, out bdErr))
                        {
                            _loading = true; _chkBdProchot.Checked = !_chkBdProchot.Checked; _loading = false;
                            SetWinPowerFeedback(bdErr ?? "Failed to toggle BD PROCHOT.", false);
                        }
                    };
                    cardRyzen.Controls.AddRange(new Control[] { _chkAutoApply, _chkAutoAcDc, _chkBdProchot });

                    cy += S(22);
                    _chkModeDgpuSleep = new DarkCheckBox
                    {
                        Text = "Put dGPU to sleep in this mode (iGPU only)",
                        ForeColor = TextPrimary,
                        BackColor = BgCard,
                        Font = UiFonts.Regular80,
                        Location = new Point(cpad, cy),
                        AutoSize = true,
                        UseMnemonic = false
                    };
                    _toolTip.SetToolTip(_chkModeDgpuSleep, "Disables discrete NVIDIA GPU when this mode activates (Battery mode defaults to ON).");
                    cardRyzen.Controls.Add(_chkModeDgpuSleep);

                    cy += S(24);
                    var btnResetMode = CreateButton("Reset Mode", cpad, cy, bw3, S(27));
                    btnResetMode.Click += delegate { ResetSelectedModeToDefault(); };
                    var btnSaveMode = CreateButton("Save to Mode", cpad + bw3 + gap, cy, bw3, S(27));
                    btnSaveMode.Click += delegate { SaveCurrentToSelectedMode(); };
                    var btnApplyRyzen = CreateButton("Apply Now", cpad + (bw3 + gap) * 2, cy, bw3, S(27));
                    UiTheme.StylePillButton(btnApplyRyzen, false, AccentRed, true);
                    btnApplyRyzen.Enabled = cpuSupported && modOk;
                    btnApplyRyzen.Click += delegate
                    {
                        SaveCurrentToSelectedMode();
                        ApplyIntelTuning();
                        bool wantSleep = _chkModeDgpuSleep != null && _chkModeDgpuSleep.Checked;
                        ThreadPool.QueueUserWorkItem(delegate
                        {
                            string dgpuErr;
                            DgpuSleepController.SetSleep(wantSleep, out dgpuErr);
                        });
                    };
                    cardRyzen.Controls.AddRange(new Control[] { btnResetMode, btnSaveMode, btnApplyRyzen });

                    cy += S(32);
                }
                else
                {
                    int pw = (w - cpad * 2 - gap * 3) / 4;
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
                    _chkCo = new DarkCheckBox { Text = "All-Core Undervolt (CO)", ForeColor = TextPrimary, BackColor = BgCard, Location = new Point(cpad, cy), AutoSize = true, UseMnemonic = false };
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
                    _chkTdp = new DarkCheckBox { Text = "TDP Watt Limit (STAPM / PPT)", ForeColor = TextPrimary, BackColor = BgCard, Location = new Point(cpad, cy), AutoSize = true, UseMnemonic = false };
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
                    _chkTemp = new DarkCheckBox { Text = "CPU Temp Limit (Tctl / cHTC)", ForeColor = TextPrimary, BackColor = BgCard, Location = new Point(cpad, cy), AutoSize = true, UseMnemonic = false };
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

                    cy += S(50);
                    _chkAutoApply = new DarkCheckBox { Text = "Auto-apply on startup / wake (60s guard)", ForeColor = TextMuted, BackColor = BgCard, Location = new Point(cpad, cy + S(4)), AutoSize = true, UseMnemonic = false };
                    var btnApplyRyzen = CreateButton("Apply Ryzen Tuning", w - S(166), cy, S(154), S(28));
                    UiTheme.StylePillButton(btnApplyRyzen, false, AccentRed, true);
                    btnApplyRyzen.Enabled = cpuSupported && modOk;
                    btnApplyRyzen.Click += delegate { ApplyRyzenTuning(); };
                    cardRyzen.Controls.AddRange(new Control[] { _chkAutoApply, btnApplyRyzen });
                    cy += S(32);
                }

                _lblRyzenResult = new Label { Text = "", Font = UiFonts.Regular80, ForeColor = TextMuted, Location = new Point(cpad, cy), Size = new Size(w - cpad * 2, S(28)), UseMnemonic = false };
                cardRyzen.Controls.Add(_lblRyzenResult);
                cardRyzen.Height = _lblRyzenResult.Bottom + S(8);

                _body.Controls.Add(cardRyzen);
                y += cardRyzen.Height + S(10);
            }

            // --- CARD 2: WINDOWS POWER & CPU BOOST ---
            if (_cats.ShowWindowsPower && !(_isIntelMode && _cats.ShowRyzenTuning))
            {
                int winCardH = _cats.ShowRyzenTuning ? S(226) : S(248);
                var cardWin = CreateCard(pad - 1, y, w, winCardH, "WINDOWS POWER, SPEED SHIFT EPP & MAX CPU CLOCK");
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

                int initEpp = SystemTuning.GetSpeedShiftEppPct();
                var lblEpp = new Label { Text = "Speed Shift EPP (0% = Max Perf, 100% = Cool/Battery)", ForeColor = TextMuted, Font = UiFonts.Regular80, Location = new Point(cpad, S(111)), AutoSize = true, UseMnemonic = false };
                _lblEppVal = new Label { Text = initEpp + "%", ForeColor = AccentGreen, Font = UiFonts.Semibold85, TextAlign = ContentAlignment.TopRight, Location = new Point(w - cpad - S(60), S(110)), Size = new Size(S(60), S(16)), UseMnemonic = false };
                _sldEpp = new ModernSlider(0, 100, initEpp, 5, AccentGreen)
                {
                    BackColor = BgCard,
                    Location = new Point(cpad - S(4), S(128)),
                    Size = new Size(w - cpad * 2 + S(8), S(22))
                };
                _sldEpp.ValueChanged += delegate { _lblEppVal.Text = _sldEpp.Value + "%"; };
                _sldEpp.ValueCommitted += delegate
                {
                    bool ok = SystemTuning.SetSpeedShiftEppPct(_sldEpp.Value);
                    SetWinPowerFeedback(ok ? ("Speed Shift EPP set to " + _sldEpp.Value + "%.") : "Failed to set Speed Shift EPP.", ok);
                };

                int initFreq = SystemTuning.GetMaxCpuFreqMhz();
                int initFreqSlider = (initFreq <= 0 || initFreq > 4800) ? 4900 : Math.Max(1200, Math.Min(4800, initFreq));
                var lblMaxFreq = new Label { Text = "Max CPU Speed Cap (4900 = Unlimited)", ForeColor = TextMuted, Font = UiFonts.Regular80, Location = new Point(cpad, S(155)), AutoSize = true, UseMnemonic = false };
                _lblMaxFreqVal = new Label { Text = FormatFreqCap(initFreqSlider), ForeColor = AccentBlue, Font = UiFonts.Semibold85, TextAlign = ContentAlignment.TopRight, Location = new Point(w - cpad - S(96), S(154)), Size = new Size(S(96), S(16)), UseMnemonic = false };
                _sldMaxFreq = new ModernSlider(1200, 4900, initFreqSlider, 100, AccentBlue)
                {
                    BackColor = BgCard,
                    Location = new Point(cpad - S(4), S(172)),
                    Size = new Size(w - cpad * 2 + S(8), S(22))
                };
                _sldMaxFreq.ValueChanged += delegate { _lblMaxFreqVal.Text = FormatFreqCap(_sldMaxFreq.Value); };
                _sldMaxFreq.ValueCommitted += delegate
                {
                    int mhz = _sldMaxFreq.Value >= 4900 ? 0 : _sldMaxFreq.Value;
                    bool ok = SystemTuning.SetMaxCpuFreqMhz(mhz);
                    SetWinPowerFeedback(ok ? ("Max CPU Speed set to " + FormatFreqCap(_sldMaxFreq.Value) + ".") : "Failed to set Max CPU Speed.", ok);
                };

                _chkAutoAcDc = new DarkCheckBox
                {
                    Text = "Auto AC / Battery Profile",
                    Checked = _settings.GetAutoAcDcEnabled(),
                    ForeColor = TextPrimary,
                    BackColor = BgCard,
                    Font = UiFonts.Regular82,
                    Location = new Point(cpad, S(198)),
                    AutoSize = true,
                    UseMnemonic = false
                };
                _chkAutoAcDc.CheckedChanged += delegate
                {
                    if (_loading) return;
                    _settings.SetAutoAcDcEnabled(_chkAutoAcDc.Checked);
                    string saveErr;
                    _settings.Save(out saveErr);
                    SetWinPowerFeedback(_chkAutoAcDc.Checked ? "Auto AC / Battery switching enabled." : "Auto AC / Battery switching disabled.", true);
                };

                cardWin.Controls.AddRange(new Control[] { lblB, _btnBoostOff, _btnBoostEff, _btnBoostAgg, _btnPwrEff, _btnPwrBal, _btnPwrPerf, lblEpp, _lblEppVal, _sldEpp, lblMaxFreq, _lblMaxFreqVal, _sldMaxFreq, _chkAutoAcDc });

                if (_isIntelMode)
                {
                    _chkBdProchot = new DarkCheckBox
                    {
                        Text = "BD PROCHOT",
                        Checked = true,
                        ForeColor = TextPrimary,
                        BackColor = BgCard,
                        Font = UiFonts.Regular82,
                        Location = new Point(w - cpad - S(116), S(198)),
                        AutoSize = true,
                        UseMnemonic = false
                    };
                    _toolTip.SetToolTip(_chkBdProchot, "Bi-directional PROCHOT (MSR 0x1FC). Uncheck only if external sensor/charger causes false 400 MHz throttling.");
                    _chkBdProchot.CheckedChanged += delegate
                    {
                        if (_loading || _intel == null) return;
                        string bdErr;
                        bool ok = _intel.SetBdProchot(_chkBdProchot.Checked, out bdErr);
                        if (!ok)
                        {
                            _loading = true;
                            _chkBdProchot.Checked = !_chkBdProchot.Checked;
                            _loading = false;
                            SetWinPowerFeedback(bdErr ?? "Failed to toggle BD PROCHOT.", false);
                        }
                        else
                        {
                            SetWinPowerFeedback("BD PROCHOT " + (_chkBdProchot.Checked ? "enabled." : "disabled."), true);
                        }
                    };
                    cardWin.Controls.Add(_chkBdProchot);
                }

                if (!_cats.ShowRyzenTuning)
                {
                    _lblWinPowerStatus = new Label
                    {
                        Text = "",
                        Font = UiFonts.Regular80,
                        ForeColor = TextMuted,
                        Location = new Point(cpad, S(222)),
                        Size = new Size(w - cpad * 2, S(18)),
                        UseMnemonic = false
                    };
                    cardWin.Controls.Add(_lblWinPowerStatus);
                }

                _body.Controls.Add(cardWin);
                y += cardWin.Height + S(10);
            }

            // --- CARD 3: FAN CONTROL (MANUAL SLIDER & CUSTOM CURVES) ---
            if (_cats.ShowCustomFanCurves)
            {
                _fanCardW = w;
                _fanCpad = cpad;
                _fanCardTopY = y;
                bool singleFan = _acpi != null && _acpi.IsSingleFanModel;
                _cardFan = CreateCard(pad - 1, y, w, S(228), singleFan ? "FAN CONTROL (SINGLE-FAN HYBRID)" : "FAN CONTROL (MANUAL SLIDER & CUSTOM CURVES)");
                _cardFan.Controls.Add(CreateInfoBadge(w - cpad - S(18), S(7),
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
                    Size = new Size(w - 2, S(100)),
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
                    Location = new Point(innerX, S(5)),
                    AutoSize = true,
                    UseMnemonic = false
                };
                _lblFanManualVal = new Label
                {
                    Text = "",
                    ForeColor = AccentBlue,
                    Font = UiFonts.Semibold90,
                    TextAlign = ContentAlignment.TopRight,
                    Location = new Point(w - 2 - innerX - S(160), S(4)),
                    Size = new Size(S(160), S(18)),
                    UseMnemonic = false
                };
                _sldFanManual = new ModernSlider(0, MsiAcpi.MaxFanSpeedPct, initMan, 5, AccentBlue)
                {
                    BackColor = BgCard,
                    Enabled = canEditFans,
                    Location = new Point(innerX - S(4), S(27)),
                    Size = new Size(innerW + S(8), S(24))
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
                    Location = new Point(innerX, S(53)),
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
                    Location = new Point(midX, S(53)),
                    Size = new Size(S(88), S(16)),
                    UseMnemonic = false
                };
                var lblTick150 = new Label
                {
                    Text = "150% (Max)",
                    ForeColor = TextMuted,
                    Font = UiFonts.Regular80,
                    TextAlign = ContentAlignment.TopRight,
                    Location = new Point(w - 2 - innerX - S(72), S(53)),
                    Size = new Size(S(72), S(16)),
                    UseMnemonic = false
                };

                _lblCpuRpmLive = new Label
                {
                    Text = "",
                    ForeColor = AccentBlue,
                    Font = UiFonts.Semibold85,
                    Location = new Point(innerX, S(77)),
                    Size = new Size(innerW / 2 - S(4), S(18)),
                    UseMnemonic = false
                };
                _lblGpuRpmLive = new Label
                {
                    Text = "",
                    ForeColor = AccentGreen,
                    Font = UiFonts.Semibold85,
                    TextAlign = ContentAlignment.TopRight,
                    Location = new Point(innerX + innerW / 2 + S(4), S(77)),
                    Size = new Size(innerW / 2 - S(4), S(18)),
                    UseMnemonic = false
                };

                UpdateManualFanLabels();
                _pnlFanManual.Controls.AddRange(new Control[]
                {
                    lblFanMan, _lblFanManualVal, _sldFanManual,
                    lblTick0, lblTick100, lblTick150,
                    _lblCpuRpmLive, _lblGpuRpmLive
                });

                _pnlFanCurve = new Panel
                {
                    Location = new Point(1, S(60)),
                    Size = new Size(w - 2, S(146)),
                    BackColor = BgCard,
                    Visible = false
                };

                string[] tempLabels = new string[7];
                int[] initCpuSpeeds = new int[7];
                for (int i = 0; i < 7; i++)
                {
                    tempLabels[i] = fanTableOk ? (i == 0 ? ("<" + tables.CpuTemps[0] + "°") : (tables.CpuTemps[i - 1] + "°")) : "--°";
                    initCpuSpeeds[i] = fanTableOk ? tables.CpuSpeeds[i] : MsiAcpi.MinSafeFanFloor[i];
                }

                _fanGraph = new FanCurveGraph
                {
                    UiScale = _dpi,
                    Location = new Point(innerX, S(2)),
                    Size = new Size(innerW, S(110)),
                    Enabled = canEditFans
                };
                _fanGraph.SetData(initCpuSpeeds, MsiAcpi.MinSafeFanFloor, tempLabels, MsiAcpi.MaxFanSpeedPct);
                _fanGraph.PointChanged += delegate(int ptIdx, int pct)
                {
                    if (ptIdx >= 0 && ptIdx < 7 && _cpuNum[ptIdx] != null)
                    {
                        _cpuNum[ptIdx].Value = Math.Max(0, Math.Min(MsiAcpi.MaxFanSpeedPct, pct));
                        if (_acpi != null && _acpi.IsSingleFanModel && _gpuNum[ptIdx] != null)
                            _gpuNum[ptIdx].Value = _cpuNum[ptIdx].Value;
                    }
                };
                _pnlFanCurve.Controls.Add(_fanGraph);

                int leftLabelW = singleFan ? S(46) : S(52);
                int availInputW = innerW - leftLabelW;
                int boxGap = S(5);
                int boxW = (availInputW - boxGap * 6) / 7;
                var lblCpuRow = new Label { Text = singleFan ? "Fan %" : "CPU %", ForeColor = AccentGreen, Font = UiFonts.Semibold85, Location = new Point(innerX, S(115)), Size = new Size(leftLabelW - S(4), S(24)), TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };
                _pnlFanCurve.Controls.Add(lblCpuRow);

                for (int i = 0; i < 7; i++)
                {
                    int idx = i;
                    int cx = innerX + leftLabelW + i * (boxW + boxGap);
                    int cw = (i == 6) ? (innerX + innerW - cx) : boxW;
                    int cpuSpeed = initCpuSpeeds[i];
                    int gpuSpeed = fanTableOk ? tables.GpuSpeeds[i] : MsiAcpi.MinSafeFanFloor[i];

                    _cpuNum[i] = CreateFanInput(cx, S(115), cw, cpuSpeed, canEditFans);
                    _cpuNum[i].ValueChanged += delegate
                    {
                        if (_fanGraph != null) _fanGraph.SetPointSpeed(idx, (int)_cpuNum[idx].Value);
                        if (singleFan && _gpuNum[idx] != null) _gpuNum[idx].Value = _cpuNum[idx].Value;
                    };
                    _pnlFanCurve.Controls.Add(_cpuNum[i]);

                    _gpuNum[i] = CreateFanInput(cx, S(115), cw, singleFan ? cpuSpeed : gpuSpeed, canEditFans);
                    _gpuNum[i].Visible = false;
                    _pnlFanCurve.Controls.Add(_gpuNum[i]);
                }

                int halfBtnW = (w - cpad * 2 - gap) / 2;
                _btnApplyFans = CreateButton("Apply Custom Curves", cpad, S(166), halfBtnW, S(28));
                UiTheme.StylePillButton(_btnApplyFans, false, AccentBlue, true);
                _btnApplyFans.Enabled = canEditFans;
                _btnApplyFans.Click += delegate { ApplyFanCurves(); };

                _btnResetAuto = CreateButton("Switch Back to Auto", cpad, S(166), w - cpad * 2, S(28));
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
                    Location = new Point(cpad, S(244)),
                    Size = new Size(w - cpad * 2, S(24)),
                    UseMnemonic = false
                };

                _cardFan.Controls.AddRange(new Control[] { _btnFanTabManual, _btnFanTabCurve, _pnlFanManual, _pnlFanCurve, _btnApplyFans, _btnResetAuto, _lblFanResult });
                _body.Controls.Add(_cardFan);
                SetFanTab(true);
                y = _cardFan.Bottom + S(10);

                if (_acpi != null)
                {
                    _rpmTimer = new System.Windows.Forms.Timer { Interval = 1500 };
                    _rpmTimer.Tick += delegate { RefreshFanRpmsAsync(); };
                    _rpmTimer.Start();
                }
            }

            UpdateFormHeight(y + S(2));
        }

        private void UpdateFormHeight(int bodyContentH)
        {
            if (_body == null || _hdr == null) return;
            int pad = S(14);
            int baseW = S(540);
            Rectangle wa = (Screen.FromPoint(Cursor.Position) ?? Screen.PrimaryScreen).WorkingArea;
            int maxTotalH = Math.Max(S(240), wa.Height - S(36));
            int desiredTotalH = _hdr.Bottom + bodyContentH + 1;
            if (desiredTotalH > maxTotalH)
            {
                int bodyH = maxTotalH - _hdr.Bottom - 1;
                int totalW = baseW + SystemInformation.VerticalScrollBarWidth;
                _body.AutoScroll = false;
                _body.Size = new Size(totalW - 2, bodyH);
                _body.AutoScroll = true;
                if (_body.IsHandleCreated) UiTheme.ApplyDarkScrollBar(_body.Handle);
                if (!Controls.Contains(_body)) Controls.Add(_body);
                ClientSize = new Size(totalW, maxTotalH);
                _hdr.Width = ClientSize.Width - 2;
                if (_btnClose != null) _btnClose.Left = _hdr.Width - pad - S(28);
            }
            else
            {
                _body.AutoScroll = false;
                _body.Size = new Size(baseW - 2, bodyContentH);
                if (!Controls.Contains(_body)) Controls.Add(_body);
                ClientSize = new Size(baseW, desiredTotalH);
                _hdr.Width = ClientSize.Width - 2;
                if (_btnClose != null) _btnClose.Left = _hdr.Width - pad - S(28);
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
                        if (_numPl1 != null) _numPl1.Value = Math.Max(_numPl1.Minimum, Math.Min(_numPl1.Maximum, s.Pl1Watts));

                        _chkTdp.Checked = s.Pl2Enabled;
                        if (_numPl2 != null) _numPl2.Value = Math.Max(_numPl2.Minimum, Math.Min(_numPl2.Maximum, s.Pl2Watts));

                        _chkTemp.Checked = s.TempEnabled;
                        if (_numTemp != null) _numTemp.Value = Math.Max(_numTemp.Minimum, Math.Min(_numTemp.Maximum, s.TempLimitC));

                        if (_chkUv != null && _numUv != null)
                        {
                            _chkUv.Checked = s.UvEnabled;
                            _numUv.Value = Math.Max(_numUv.Minimum, Math.Min(_numUv.Maximum, s.UvMv));
                        }

                        _chkAutoApply.Checked = s.AutoApplyOnStartup;
                    }
                    finally
                    {
                        _loading = false;
                    }

                    if (_chkBdProchot != null && _intel != null)
                    {
                        bool bdEnabled;
                        string bdErr;
                        if (_intel.TryReadBdProchot(out bdEnabled, out bdErr))
                        {
                            _loading = true;
                            _chkBdProchot.Checked = bdEnabled;
                            _loading = false;
                        }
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

                    if (_chkBdProchot != null && _intel != null)
                    {
                        bool bdEnabled;
                        string bdErr;
                        if (_intel.TryReadBdProchot(out bdEnabled, out bdErr))
                        {
                            _loading = true;
                            _chkBdProchot.Checked = bdEnabled;
                            _loading = false;
                        }
                    }

                    if (s.CrashGuardTriggered)
                    {
                        _lblRyzenResult.Text = "Auto-apply was turned off: the PC crashed or lost power right after your CPU tuning was applied. Tick it again if the tuning wasn't the cause.";
                        _lblRyzenResult.ForeColor = AccentAmber;
                    }
                }
            }

            if (_btnBoostOff != null)
            {
                RefreshWinPower();
            }
        }

        private DarkNumericBox CreateTuningNum(int x, int y, int w, int min, int max, int inc, int val)
        {
            return new DarkNumericBox
            {
                Minimum = min,
                Maximum = max,
                Increment = inc,
                Value = Math.Max(min, Math.Min(max, val)),
                Location = new Point(x, y),
                Size = new Size(w, S(24)),
                BackColor = UiTheme.BgInset,
                ForeColor = TextPrimary,
                TextAlign = HorizontalAlignment.Center,
                Font = UiFonts.Semibold85
            };
        }

        private void ResetSelectedModeToDefault()
        {
            ModeTuningProfile def = ModeTuningProfile.CreateDefault(_selectedModeProfile);
            _settings.UpdateModeProfile(_selectedModeProfile, def);
            string saveErr;
            _settings.Save(out saveErr);
            LoadModeProfileIntoUi(_selectedModeProfile);
            if (_lblRyzenResult != null)
            {
                _lblRyzenResult.Text = string.Format("Reset {0} mode to default ({1}W / {2}W, {3}°C, EPP {4}%, {5}).",
                    ModeProfileName(_selectedModeProfile), def.Pl1Watts, def.Pl2Watts, def.TempLimitC, def.EppPct,
                    def.DgpuSleep ? "dGPU Sleep" : "dGPU Awake");
                _lblRyzenResult.ForeColor = AccentGreen;
            }
        }

        private void LoadModeProfileIntoUi(int idx)
        {
            _selectedModeProfile = Math.Max(0, Math.Min(3, idx));
            if (_segModeProfile != null) _segModeProfile.SelectedIndex = _selectedModeProfile;
            ModeTuningProfile mp = _settings.GetModeProfile(_selectedModeProfile);
            LoadPreset(mp.Enabled, mp.Pl1Watts, mp.Enabled, mp.Pl2Watts, mp.Enabled, mp.TempLimitC,
                string.Format("Loaded {0} profile ({1}W / {2}W, {3}°C, EPP {4}%, {5}, {6}).",
                    ModeProfileName(_selectedModeProfile), mp.Pl1Watts, mp.Pl2Watts, mp.TempLimitC, mp.EppPct,
                    mp.MaxCpuFreqMhz <= 0 ? "Unlimited MHz" : (mp.MaxCpuFreqMhz + " MHz"),
                    mp.DgpuSleep ? "dGPU Sleep" : "dGPU Awake"));
            if (_chkModeDgpuSleep != null) _chkModeDgpuSleep.Checked = mp.DgpuSleep;
            if (_numEpp != null) _numEpp.Value = Math.Max(0, Math.Min(100, mp.EppPct));
            if (_numMaxFreq != null)
            {
                int fv = mp.MaxCpuFreqMhz <= 0 ? 0 : Math.Max(1200, Math.Min(4800, mp.MaxCpuFreqMhz));
                _numMaxFreq.Value = fv;
            }
            if (_sldEpp != null)
            {
                _sldEpp.SetValueSilently(mp.EppPct);
                if (_lblEppVal != null) _lblEppVal.Text = mp.EppPct + "%";
            }
            if (_sldMaxFreq != null)
            {
                int sliderVal = (mp.MaxCpuFreqMhz <= 0 || mp.MaxCpuFreqMhz > 4800) ? 4900 : Math.Max(1200, Math.Min(4800, mp.MaxCpuFreqMhz));
                _sldMaxFreq.SetValueSilently(sliderVal);
                if (_lblMaxFreqVal != null) _lblMaxFreqVal.Text = FormatFreqCap(sliderVal);
            }
        }

        private static string FormatFreqCap(int sliderVal)
        {
            return sliderVal >= 4900 ? "Unlimited" : (sliderVal + " MHz");
        }

        private void SaveCurrentToSelectedMode()
        {
            if (!_isIntelMode || _numPl1 == null || _numPl2 == null || _numTemp == null) return;
            int rawFreq = _numMaxFreq != null ? (int)_numMaxFreq.Value : 0;
            if (rawFreq > 0 && rawFreq < 1200) rawFreq = 1200;
            var mp = new ModeTuningProfile
            {
                Enabled = _chkCo.Checked || _chkTdp.Checked || _chkTemp.Checked,
                Pl1Watts = (int)_numPl1.Value,
                Pl2Watts = (int)_numPl2.Value,
                TempLimitC = (int)_numTemp.Value,
                EppPct = _numEpp != null ? (int)_numEpp.Value : SystemTuning.GetSpeedShiftEppPct(),
                BoostMode = SystemTuning.GetCpuBoostMode(),
                MaxCpuFreqMhz = rawFreq,
                DgpuSleep = _chkModeDgpuSleep != null && _chkModeDgpuSleep.Checked
            };
            _settings.UpdateModeProfile(_selectedModeProfile, mp);
            string saveErr;
            bool saved = _settings.Save(out saveErr);
            if (_lblRyzenResult != null)
            {
                _lblRyzenResult.Text = saved
                    ? string.Format("Saved {0}: {1}W / {2}W, {3}°C, EPP {4}%, {5}, {6}.",
                        ModeProfileName(_selectedModeProfile), mp.Pl1Watts, mp.Pl2Watts, mp.TempLimitC, mp.EppPct,
                        mp.MaxCpuFreqMhz <= 0 ? "Unlimited MHz" : (mp.MaxCpuFreqMhz + " MHz"),
                        mp.DgpuSleep ? "dGPU Sleep" : "dGPU Awake")
                    : ("Save failed: " + saveErr);
                _lblRyzenResult.ForeColor = saved ? AccentGreen : AccentAmber;
            }
        }

        private static string ModeProfileName(int idx)
        {
            switch (idx)
            {
                case 0: return "Extreme";
                case 2: return "Silent";
                case 3: return "Battery";
                default: return "Balanced";
            }
        }

        private void LoadPreset(bool coEn, int co, bool tdpEn, int tdp, bool tempEn, int temp, string customNote)
        {
            if (_chkCo == null) return;
            _loading = true;
            try
            {
                _chkCo.Checked = coEn;
                if (_isIntelMode && _numPl1 != null)
                    _numPl1.Value = Math.Max(_numPl1.Minimum, Math.Min(_numPl1.Maximum, co));
                else if (_sldCo != null)
                {
                    _sldCo.SetValueSilently(co);
                    _lblCoVal.Text = _sldCo.Value.ToString();
                }

                _chkTdp.Checked = tdpEn;
                if (_isIntelMode && _numPl2 != null)
                    _numPl2.Value = Math.Max(_numPl2.Minimum, Math.Min(_numPl2.Maximum, tdp));
                else if (_sldTdp != null)
                {
                    _sldTdp.SetValueSilently(tdp);
                    _lblTdpVal.Text = _sldTdp.Value + " W";
                }

                _chkTemp.Checked = tempEn;
                if (_isIntelMode && _numTemp != null)
                    _numTemp.Value = Math.Max(_numTemp.Minimum, Math.Min(_numTemp.Maximum, temp));
                else if (_sldTemp != null)
                {
                    _sldTemp.SetValueSilently(temp);
                    _lblTempVal.Text = _sldTemp.Value + " °C";
                }
            }
            finally
            {
                _loading = false;
            }

            _lblRyzenResult.Text = customNote ?? (_isIntelMode
                ? "Preset loaded — click 'Apply Now' to write power & temp limits."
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
                                _lblRyzenResult.Text = _isIntelMode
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
            int pl1Val = _numPl1 != null ? (int)_numPl1.Value : 45;
            int pl2Val = _numPl2 != null ? (int)_numPl2.Value : 65;
            int tempVal = _numTemp != null ? (int)_numTemp.Value : 85;
            int uvVal = _numUv != null ? (int)_numUv.Value : 0;

            if (_numEpp != null) SystemTuning.SetSpeedShiftEppPct((int)_numEpp.Value);
            if (_numMaxFreq != null)
            {
                int mf = (int)_numMaxFreq.Value;
                SystemTuning.SetMaxCpuFreqMhz(mf <= 0 ? 0 : Math.Max(1200, Math.Min(4800, mf)));
            }

            if (!_chkCo.Checked && !_chkTdp.Checked && !_chkTemp.Checked && !uvChecked)
            {
                if (!_chkAutoApply.Checked)
                {
                    _settings.UpdateIntelPreferences(false, false, pl1Val, false, pl2Val, false, tempVal);
                    if (_numUv != null) _settings.UpdateIntelUndervolt(false, uvVal);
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
                _chkCo.Checked ? (int?)pl1Val : null,
                _chkTdp.Checked ? (int?)pl2Val : null,
                _chkTemp.Checked ? (int?)tempVal : null,
                uvChecked ? (int?)uvVal : null);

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
                _chkCo.Checked, pl1Val,
                _chkTdp.Checked, pl2Val,
                _chkTemp.Checked, tempVal);
            if (_numUv != null) _settings.UpdateIntelUndervolt(uvChecked, uvVal);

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
                _intelWantPl1 = _chkCo.Checked ? (int?)pl1Val : null;
                _intelWantPl2 = _chkTdp.Checked ? (int?)pl2Val : null;
                _intelWantTemp = _chkTemp.Checked ? (int?)tempVal : null;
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
            if (_btnResetAuto != null)
            {
                bool autoActive = _liveFanMode == FanMode.Auto && !_liveCoolerBoost;
                _btnResetAuto.Text = autoActive ? "Auto Fan Control (Active)" : "Switch Back to Auto";
                StyleButton(_btnResetAuto, autoActive, AccentGreen);
            }
            if (_lblCpuRpmLive != null)
            {
                bool singleFan = _acpi != null && _acpi.IsSingleFanModel;
                _lblCpuRpmLive.Text = (singleFan ? "System Fan: " : "CPU Fan: ") + (_liveCpuRpm >= 0 ? (_liveCpuRpm + " RPM") : "-- RPM");
            }
            if (_lblGpuRpmLive != null)
            {
                bool singleFan = _acpi != null && _acpi.IsSingleFanModel;
                if (singleFan)
                {
                    _lblGpuRpmLive.Text = "Single-fan chassis";
                    _lblGpuRpmLive.ForeColor = TextMuted;
                }
                else
                {
                    _lblGpuRpmLive.Text = "GPU Fan: " + (_liveGpuRpm >= 0 ? (_liveGpuRpm + " RPM") : "-- RPM");
                    _lblGpuRpmLive.ForeColor = AccentGreen;
                }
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
                        try
                        {
                            BeginInvoke((Action)(() =>
                            {
                                if (IsDisposed) return;
                                _liveCpuRpm = c;
                                _liveGpuRpm = g;
                                _liveDutyPct = duty;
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

            int activeBottom = manualMode
                ? (_pnlFanManual != null ? _pnlFanManual.Bottom : S(160))
                : (_pnlFanCurve != null ? _pnlFanCurve.Bottom : S(202));
            int btnY = activeBottom + S(6);
            int btnH = S(28);
            int gap = S(6);

            if (_btnApplyFans != null)
            {
                _btnApplyFans.Visible = !manualMode;
                if (!manualMode)
                {
                    int halfW = (_fanCardW - _fanCpad * 2 - gap) / 2;
                    _btnApplyFans.Location = new Point(_fanCpad, btnY);
                    _btnApplyFans.Size = new Size(halfW, btnH);
                    _btnApplyFans.Text = "Apply Custom Curves";
                    UiTheme.StylePillButton(_btnApplyFans, false, AccentBlue, true);
                }
            }
            if (_btnResetAuto != null)
            {
                if (manualMode)
                {
                    _btnResetAuto.Location = new Point(_fanCpad, btnY);
                    _btnResetAuto.Size = new Size(_fanCardW - _fanCpad * 2, btnH);
                }
                else
                {
                    int halfW = (_fanCardW - _fanCpad * 2 - gap) / 2;
                    int rightX = _fanCpad + halfW + gap;
                    _btnResetAuto.Location = new Point(rightX, btnY);
                    _btnResetAuto.Size = new Size(_fanCardW - _fanCpad - rightX, btnH);
                }
            }
            if (_lblFanResult != null)
            {
                _lblFanResult.Location = new Point(_fanCpad, btnY + btnH + S(6));
            }
            if (_cardFan != null && _lblFanResult != null)
            {
                _cardFan.Height = _lblFanResult.Bottom + S(8);
                UpdateFormHeight(_fanCardTopY + _cardFan.Height + S(12));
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

            int pct = _sldFanManual.Value;
            int[] cpu = new int[7];
            int[] gpu = new int[7];
            for (int i = 0; i < 7; i++)
            {
                cpu[i] = pct;
                gpu[i] = pct;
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
                _liveDutyPct = pct;
                UpdateManualFanLabels();
                if (!saved)
                {
                    _lblFanResult.Text = string.Format("Fans set to {0}%, but save failed: {1}", pct, saveErr);
                    _lblFanResult.ForeColor = AccentAmber;
                }
                else
                {
                    if (pct < 60)
                        _lblFanResult.Text = string.Format("Fans set to {0}% & saved (will still speed up if temps get high).", pct);
                    else if (pct <= 100)
                        _lblFanResult.Text = string.Format("Fans set to {0}% & saved (auto-restored on startup/wake).", pct);
                    else
                        _lblFanResult.Text = string.Format("Fans set to {0}% & saved (high-speed range — switch to Extreme if capped).", pct);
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
            if (_lblFanResult == null) return;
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

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { Close(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private Panel CreateCard(int x, int y, int w, int h, string heading)
        {
            var p = new RoundedCardPanel(12) { Location = new Point(x, y), Size = new Size(w, h) };
            p.Controls.Add(new Label { Text = heading, Font = UiFonts.CardHeader, ForeColor = TextMuted, BackColor = BgCard, Location = new Point(S(12), S(9)), AutoSize = true, UseMnemonic = false });
            return p;
        }

        private Button CreateButton(string text, int x, int y, int w, int h)
        {
            return new PillButton
            {
                Text = text, Location = new Point(x, y), Size = new Size(w, h),
                ForeColor = TextPrimary, Font = UiFonts.Semibold83
            };
        }

        private InfoBadge CreateInfoBadge(int x, int y, string tipText)
        {
            int sz = S(18);
            var badge = new InfoBadge
            {
                Location = new Point(x, y),
                Size = new Size(sz, sz),
                BackColor = BgCard,
                Tag = tipText
            };
            Action showInward = delegate
            {
                Size measured = TextRenderer.MeasureText(tipText, UiFonts.Regular82, new Size(300, 0),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                int tipW = Math.Min(320, measured.Width + 20);
                int offsetX = -tipW + badge.Width;
                _toolTip.Show(tipText, badge, offsetX, badge.Height + S(6), 12000);
            };
            badge.MouseEnter += delegate { showInward(); };
            badge.MouseLeave += delegate { _toolTip.Hide(badge); };
            badge.Click += delegate { showInward(); };
            return badge;
        }

        private DarkNumericBox CreateFanInput(int x, int y, int w, int val, bool enabled)
        {
            return new DarkNumericBox
            {
                Minimum = 0, Maximum = MsiAcpi.MaxFanSpeedPct, Increment = 5,
                Value = Math.Max(0, Math.Min(MsiAcpi.MaxFanSpeedPct, val)),
                Enabled = enabled,
                Location = new Point(x, y), Size = new Size(w, S(24)),
                BackColor = UiTheme.BgInset, ForeColor = TextPrimary,
                TextAlign = HorizontalAlignment.Center,
                Font = UiFonts.Semibold83
            };
        }

        private void StyleButton(Button btn, bool active, Color activeColor)
        {
            UiTheme.StylePillButton(btn, active, activeColor);
        }
    }
}

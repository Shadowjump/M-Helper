using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using MHelper.Hardware;

namespace MHelper
{
    public sealed class KeyboardRgbForm : Form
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

        private static readonly Color[] PresetColors =
        {
            Color.FromArgb(225, 29, 72),   // Crimson Red
            Color.FromArgb(249, 115, 22),  // Orange
            Color.FromArgb(245, 158, 11),  // Amber
            Color.FromArgb(16, 185, 129),  // Emerald
            Color.FromArgb(6, 182, 212),   // Cyan
            Color.FromArgb(59, 130, 246),  // Blue
            Color.FromArgb(168, 85, 247),  // Purple
            Color.FromArgb(248, 250, 252)  // White
        };

        private readonly KeyboardRgbController _rgb;
        private readonly AppSettings _settings;
        private readonly Action _onChanged;
        private readonly KeyboardRgbLive _live;
        private Timer _liveReadout;
        private int _messageTick;   // Environment.TickCount of the last status message (the live readout waits a while)
        private readonly float _dpi;

        private Button _btnOff;
        private Button _btnStatic;
        private Button _btnBreath;
        private Button _btnCycle;
        private Button _btnWave;

        private ModernSlider _sliderSpeed;
        private Label _lblSpeedVal;
        private Timer _speedCommit;

        // FOLLOW THE PC card.
        private ComboBox _cmbEffectSrc;
        private ComboBox _cmbBusyMode;
        private ModernSlider _sliderSwitch;
        private Label _lblSwitchVal;
        private ComboBox _cmbSpeedSrc;
        private ModernSlider _sliderSpeedMax;
        private Label _lblSpeedMaxVal;
        private ComboBox _cmbBrightSrc;
        private ModernSlider _sliderBrightMax;
        private Label _lblBrightMaxVal;
        private ComboBox _cmbColorSrc;
        private readonly Button[] _followBtns = new Button[AppSettings.MaxRgbFollowColors];
        private Button _btnAddFollow;
        private Button _btnPresetNoGreen;
        private Button _btnPresetGreen;
        private GradientBar _gradient;
        private ComboBox _cmbTempLow;
        private ComboBox _cmbTempHigh;
        private Timer _followCommit;
        private Panel _followCard;
        private Panel _followSwatches;
        private string _followLayoutKey;      // which rows are shown now; relaid out only when it changes

        // One row of the FOLLOW THE PC card: shown when Show() holds, its controls at fixed offsets from the row's top.
        private sealed class FollowRow
        {
            public Control[] Items;
            public int[] Offsets;
            public Func<bool> Show;
        }
        private readonly List<FollowRow> _followRows = new List<FollowRow>();

        private static readonly KeyboardRgbSensor[] Sources =
        {
            KeyboardRgbSensor.None, KeyboardRgbSensor.CpuLoad, KeyboardRgbSensor.GpuLoad, KeyboardRgbSensor.MaxLoad,
            KeyboardRgbSensor.CpuTemp, KeyboardRgbSensor.GpuTemp, KeyboardRgbSensor.MaxTemp
        };
        private KeyboardRgbMode[] _busyModes;   // the busy effects this keyboard has
        private static readonly int[] GreenFollowColors = { 0x0050FF, 0x00DCFF, 0x00FF3C, 0xFFC800, 0xFF5000, 0xFF0000 };
        private const int TempStepC = 5;

        private readonly Button[] _swatchBtns = new Button[8];
        private Button _btnCustomColor;
        private Button _btnRainbow;
        private readonly Button[] _effectBtns = new Button[AppSettings.MaxRgbEffectColors];
        private Button _btnAddEffect;
        private readonly List<Color> _effectColors = new List<Color>();
        private readonly ToolTip _tips = new ToolTip();
        private Label _lblState;
        private Label _lblBrightVal;
        private ModernSlider _sliderBright;
        private Label _lblStatus;

        private KeyboardRgbMode _mode;
        private Color _color;
        private int _brightness;
        private int _speed;
        private KeyboardRgbSensor _speedSrc;
        private KeyboardRgbSensor _colorSrc;
        private KeyboardRgbSensor _brightSrc;
        private KeyboardRgbSensor _effectSrc;
        private KeyboardRgbMode _busyMode;
        private int _switchPct;
        private int _speedMax;
        private int _brightMax;
        private int _tempLow;
        private int _tempHigh;
        private readonly List<int> _followColors = new List<int>();
        private bool _suppressUi;

        // SteelSeries per-key keyboard: Off / Static only, nothing stored in the keyboard, white balance per channel.
        private readonly bool _steelSeries;
        private readonly bool _rainbowOnly;   // SteelSeries with effects: Wave / Cycle without own colours
        private readonly int[] _white = { 100, 100, 100 };
        private readonly ModernSlider[] _whiteSliders = new ModernSlider[3];
        private readonly Label[] _whiteVals = new Label[3];
        // Per-key colours (HID usage code -> 0xRRGGBB) painted over the Static colour.
        private readonly Dictionary<byte, int> _keyColors = new Dictionary<byte, int>();
        private Color _paintColor = Color.FromArgb(59, 130, 246);
        private Button _btnPaint;
        private KeyMapControl _keyMap;
        private ComboBox _cmbKeyPresets;
        private Button _btnKeyLoad;
        private Button _btnKeySave;
        private Button _btnKeyDelete;
        private Panel _pnlKeyPresetName;
        private TextBox _txtKeyPresetName;
        private readonly List<string> _keyPresetNames = new List<string>();

        // SteelSeries ALC front lightbar (1038:114B; optional, stores nothing).
        private static readonly int[] BarRainbowPreview = { 0xFF0000, 0xFFFF00, 0x00FF00, 0x00FFFF, 0x0000FF, 0xFF00FF };
        private readonly bool _hasLightbar;
        private readonly bool _barIsTouchpad;    // 1038:1169: same card, touchpad wording
        private readonly bool _barMultiColor;    // true on multi-LED front lightbars (1038:114B, 53 LEDs)
        private bool _barOn;
        private bool _barSync;
        private bool _barReapply;
        private LightbarPattern _barPattern = LightbarPattern.Solid;
        private Color _barColor;
        private Color _barColor2 = Color.FromArgb(59, 130, 246);
        private int _barBrightness;
        private Panel _cardBar;
        private Button _btnBarOff;
        private Button _btnBarStatic;
        private Button _btnBarGradient;
        private Button _btnBarRainbow;
        private Button _btnBarSync;
        private readonly Button[] _barSwatches = new Button[8];
        private Button _btnBarCustom;
        private Button _btnBarColor2;
        private GradientBar _barPreview;
        private Label _lblBarState;
        private Label _lblBarBrightVal;
        private ModernSlider _sliderBarBright;

        private int S(int px) { return (int)Math.Round(px * _dpi); }

        internal KeyboardRgbForm(KeyboardRgbController rgb, AppSettings settings, Action onChanged, KeyboardRgbLive live)
        {
            UiFit.Hook(this);
            _rgb = rgb;
            _settings = settings;
            _onChanged = onChanged;
            _live = live;

            KeyboardRgbSettings init = _settings.GetRgbSettings();
            _mode = init.Mode;
            _color = Color.FromArgb((init.ColorRgb >> 16) & 0xFF, (init.ColorRgb >> 8) & 0xFF, init.ColorRgb & 0xFF);
            _brightness = init.BrightnessPct;
            _speed = init.SpeedPct;
            _speedSrc = init.SpeedSource;
            _colorSrc = init.ColorSource;
            _brightSrc = init.BrightnessSource;
            _effectSrc = init.EffectSource;
            _busyMode = KeyboardRgbLive.BusyModeFor(init.BusyMode, _rgb);
            _switchPct = init.EffectSwitchPct;
            _speedMax = init.SpeedMaxPct;
            _brightMax = init.BrightnessMaxPct;
            _tempLow = init.TempLowC;
            _tempHigh = init.TempHighC;
            if (init.FollowColors != null) _followColors.AddRange(init.FollowColors);
            if (init.EffectColors != null)
                foreach (int c in init.EffectColors)
                    _effectColors.Add(Color.FromArgb((c >> 16) & 0xFF, (c >> 8) & 0xFF, c & 0xFF));

            _steelSeries = _rgb != null && _rgb.IsSupported && _rgb.Kind == KeyboardRgbKind.SteelSeriesKlc;
            _rainbowOnly = _steelSeries && _rgb.SupportsEffects;
            if (_steelSeries)
            {
                _white[0] = init.WhiteR; _white[1] = init.WhiteG; _white[2] = init.WhiteB;
                _rgb.SetWhiteBalance(_white[0], _white[1], _white[2]);
                if (init.KeyColors != null)
                    foreach (KeyValuePair<byte, int> kv in init.KeyColors) _keyColors[kv.Key] = kv.Value;
                _rgb.SetKeyColors(_keyColors);
                // Effects saved for another keyboard: most SteelSeries ones can only show a fixed colour.
                if (!_rgb.SupportsEffects && _mode != KeyboardRgbMode.Off && _mode != KeyboardRgbMode.Static) _mode = KeyboardRgbMode.Static;
            }
            // Wave saved for another keyboard (e.g. a settings file moved over): MS-1562/1563/1564 have no Wave.
            if (_rgb != null && _rgb.IsSupported && !_rgb.SupportsWave && _mode == KeyboardRgbMode.Wave) _mode = KeyboardRgbMode.Cycle;

            _hasLightbar = _rgb != null && _rgb.HasLightbar;
            _barIsTouchpad = _hasLightbar && _rgb.LightbarIsTouchpad;
            _barMultiColor = _hasLightbar && _rgb.LightbarSupportsMultiColor;
            if (_hasLightbar)
            {
                _barOn = init.LightbarOn;
                _barSync = init.LightbarSync;
                _barReapply = init.LightbarReapply;
                _barPattern = _barMultiColor ? init.LightbarPattern : LightbarPattern.Solid;
                _barColor = Color.FromArgb((init.LightbarColorRgb >> 16) & 0xFF, (init.LightbarColorRgb >> 8) & 0xFF, init.LightbarColorRgb & 0xFF);
                _barColor2 = Color.FromArgb((init.LightbarColor2Rgb >> 16) & 0xFF, (init.LightbarColor2Rgb >> 8) & 0xFF, init.LightbarColor2Rgb & 0xFF);
                _barBrightness = init.LightbarBrightnessPct;
            }

            AutoScaleMode = AutoScaleMode.None;
            _dpi = UiDpi.GetScale(this);

            Text = L.T("M-Helper — Keyboard RGB");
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
                if (_pnlKeyPresetName != null && _pnlKeyPresetName.Visible) { HideKeyPresetNamePanel(); e.Handled = true; return; }
                var cb = ActiveControl as ComboBox;
                if (cb != null && cb.DroppedDown) return;   // Esc only closes the open list
                Close();
            };
            ClientSize = new Size(S(_steelSeries ? 800 : 444), S(350));

            BuildUi();
            RefreshUi();
            _liveReadout = new Timer { Interval = 1000 };
            _liveReadout.Tick += delegate { ShowLiveReadout(); };
            _liveReadout.Start();
            FormClosed += delegate { _tips.Dispose(); _liveReadout.Dispose(); };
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
            int fullW = ClientSize.Width - pad * 2;
            // SteelSeries: the usual two cards on the left, white balance beside them, the keyboard below at full width.
            int w = _steelSeries ? S(444) - pad * 2 : fullW;
            bool supported = _rgb != null && _rgb.IsSupported;

            // --- CUSTOM DRAGGABLE DARK HEADER ---
            var hdr = new Panel { Location = new Point(1, 1), Size = new Size(ClientSize.Width - 2, S(42)), BackColor = BgWindow };
            var lblHdr = new Label
            {
                Text = L.T("Keyboard RGB"),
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
            int subX = pad + S(118);
            var lblHdrSub = new Label
            {
                Text = supported ? _rgb.DeviceName : L.T("No MSI MysticLight USB keyboard detected"),
                Font = UiFonts.Regular80,
                ForeColor = supported ? TextMuted : AccentAmber,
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
            int topY = y;

            // --- CARD 1: EFFECT MODE & SPEED ---
            var cardMode = CreateCard(pad, y, w, S(108), L.T("EFFECT MODE & SPEED"));
            int gap5 = S(5);
            int bw5 = (w - cpad * 2 - gap5 * 4) / 5;
            _btnOff = CreateButton(L.T("Off"), cpad, S(31), bw5, S(28));
            _btnStatic = CreateButton(L.T("Static"), cpad + (bw5 + gap5), S(31), bw5, S(28));
            _btnBreath = CreateButton(L.T("Breath"), cpad + (bw5 + gap5) * 2, S(31), bw5, S(28));
            _btnCycle = CreateButton(L.T("Cycle"), cpad + (bw5 + gap5) * 3, S(31), bw5, S(28));
            int waveX = cpad + (bw5 + gap5) * 4;
            _btnWave = CreateButton(L.T("Wave"), waveX, S(31), w - cpad - waveX, S(28));

            _btnOff.Click += delegate { ApplyState(KeyboardRgbMode.Off, _color, _brightness, _speed); };
            _btnStatic.Click += delegate { ApplyState(KeyboardRgbMode.Static, _color, _brightness > 0 ? _brightness : 100, _speed); };
            _btnBreath.Click += delegate { ApplyState(KeyboardRgbMode.Breathing, _color, _brightness > 0 ? _brightness : 100, _speed); };
            _btnCycle.Click += delegate { ApplyState(KeyboardRgbMode.Cycle, _color, _brightness > 0 ? _brightness : 100, _speed); };
            _btnWave.Click += delegate { ApplyState(KeyboardRgbMode.Wave, _color, _brightness > 0 ? _brightness : 100, _speed); };

            var lblSpd = new Label
            {
                Text = L.T("Speed:"),
                ForeColor = TextMuted,
                Font = UiFonts.Regular83,
                Location = new Point(cpad, S(74)),
                AutoSize = true,
                UseMnemonic = false
            };
            int spdX = Math.Max(cpad + S(60), cpad + lblSpd.PreferredWidth + S(8));
            int spdValW = S(64);
            _lblSpeedVal = new Label
            {
                Text = _speed + "%",
                ForeColor = AccentBlue,
                Font = UiFonts.Semibold90,
                TextAlign = ContentAlignment.TopRight,
                Location = new Point(w - cpad - spdValW, S(74)),
                Size = new Size(spdValW, S(18)),
                UseMnemonic = false
            };
            _sliderSpeed = new ModernSlider(0, 100, _speed, 5, AccentBlue)
            {
                BackColor = BgCard,
                Location = new Point(spdX - S(4), S(70)),
                Size = new Size(w - cpad - spdValW - S(4) - (spdX - S(4)), S(26))
            };
            _sliderSpeed.ValueChanged += delegate { if (!_suppressUi) _lblSpeedVal.Text = RangeText(_sliderSpeed.Value, _speedMax, SpeedFollows()); };
            // Arrow keys commit every step, and each apply saves to the keyboard's flash: apply once the keys rest.
            _speedCommit = new Timer { Interval = 400 };
            _speedCommit.Tick += delegate { _speedCommit.Stop(); if (!IsDisposed) ApplySpeed(_sliderSpeed.Value); };
            FormClosed += delegate
            {
                bool pending = _speedCommit.Enabled;   // moved right before closing: still applied
                _speedCommit.Stop();
                if (pending) ApplySpeed(_sliderSpeed.Value);
                _speedCommit.Dispose();
            };
            _sliderSpeed.ValueCommitted += delegate
            {
                if (_suppressUi) return;
                _speedCommit.Stop();
                _speedCommit.Start();
            };
            _tips.SetToolTip(_sliderSpeed, L.T("Breathing, Cycle and Wave speed. 0% is the slowest, 100% the fastest."));

            cardMode.Controls.AddRange(new Control[]
            {
                _btnOff, _btnStatic, _btnBreath, _btnCycle, _btnWave,
                lblSpd, _sliderSpeed, _lblSpeedVal
            });
            Controls.Add(cardMode);
            y += cardMode.Height + S(10);

            // --- CARD 2: COLOR & BRIGHTNESS ---
            var cardColor = CreateCard(pad, y, w, S(178), L.T("COLOR & BRIGHTNESS"));
            _lblState = new Label
            {
                Text = string.Format("{0} • {1}%", ModeName(KeyboardRgbMode.Static), 100),
                Font = UiFonts.Semibold88,
                ForeColor = TextPrimary,
                TextAlign = ContentAlignment.TopRight,
                Location = new Point(w - S(190), S(9)),
                Size = new Size(S(178), S(18)),
                UseMnemonic = false
            };

            var colorControls = new List<Control> { _lblState };
            for (int i = 0; i < PresetColors.Length; i++)
            {
                Color sw = PresetColors[i];
                var swBtn = new DarkButton
                {
                    Text = "",
                    Location = new Point(cpad + i * S(32), S(33)),
                    Size = new Size(S(26), S(26)),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = sw,
                    Cursor = Cursors.Hand,
                    TabStop = false,
                    UseMnemonic = false
                };
                swBtn.FlatAppearance.BorderColor = BorderSubtle;
                swBtn.FlatAppearance.BorderSize = 1;
                swBtn.FlatAppearance.MouseOverBackColor = sw;
                swBtn.Click += delegate
                {
                    KeyboardRgbMode nextMode = _mode == KeyboardRgbMode.Breathing ? KeyboardRgbMode.Breathing : KeyboardRgbMode.Static;
                    ApplyState(nextMode, sw, _brightness > 0 ? _brightness : 100, _speed);
                };
                _swatchBtns[i] = swBtn;
                colorControls.Add(swBtn);
            }

            int pickX = cpad + PresetColors.Length * S(32) + S(6);
            _btnCustomColor = CreateButton(L.T("Custom Color..."), pickX, S(33), w - cpad - pickX, S(26));
            _btnCustomColor.Click += delegate { PickCustomColor(); };
            colorControls.Add(_btnCustomColor);

            // Wave / Cycle colours: rainbow, or up to 6 own colours.
            var lblFx = new Label
            {
                Text = _rainbowOnly ? L.T("Wave and Cycle run a rainbow on this keyboard.") : L.T("Wave / Cycle"),
                ForeColor = TextMuted,
                Font = UiFonts.Regular83,
                Location = new Point(cpad, S(75)),
                AutoSize = true,
                UseMnemonic = false
            };
            colorControls.Add(lblFx);
            _btnRainbow = CreateButton(L.T("Rainbow"), cpad + S(88), S(70), S(70), S(26));
            _btnRainbow.Click += delegate { _effectColors.Clear(); ApplyEffectColors(); };
            _tips.SetToolTip(_btnRainbow, L.T("Wave and Cycle use the full rainbow."));
            colorControls.Add(_btnRainbow);
            int fxX = cpad + S(166);
            for (int i = 0; i < _effectBtns.Length; i++)
            {
                int idx = i;
                var b = new DarkButton
                {
                    Text = "",
                    Location = new Point(fxX + i * S(30), S(70)),
                    Size = new Size(S(26), S(26)),
                    FlatStyle = FlatStyle.Flat,
                    Cursor = Cursors.Hand,
                    TabStop = false,
                    UseMnemonic = false,
                    Visible = false
                };
                b.FlatAppearance.BorderColor = BorderSubtle;
                b.FlatAppearance.BorderSize = 1;
                b.MouseUp += (s, e) =>
                {
                    if (idx >= _effectColors.Count) return;
                    if (e.Button == MouseButtons.Right) { _effectColors.RemoveAt(idx); ApplyEffectColors(); }
                    else if (e.Button == MouseButtons.Left)
                    {
                        Color c;
                        if (AskColor(_effectColors[idx], out c)) { _effectColors[idx] = c; ApplyEffectColors(); }
                    }
                };
                _tips.SetToolTip(b, L.T("Click to change this colour, right-click to remove it."));
                _effectBtns[i] = b;
                colorControls.Add(b);
            }
            _btnAddEffect = CreateButton("+", fxX, S(70), S(26), S(26));
            _btnAddEffect.Click += delegate
            {
                Color c;
                if (_effectColors.Count < _effectBtns.Length && AskColor(_effectColors.Count == 0 ? _color : _effectColors[_effectColors.Count - 1], out c))
                {
                    _effectColors.Add(c);
                    ApplyEffectColors();
                }
            };
            _tips.SetToolTip(_btnAddEffect, L.T("Add a colour to the Wave / Cycle effect (up to 6).\nOne colour runs as a single-colour wave."));
            colorControls.Add(_btnAddEffect);

            var lblBright = new Label
            {
                Text = L.T("Brightness"),
                ForeColor = TextMuted,
                Font = UiFonts.Regular85,
                Location = new Point(cpad, S(116)),
                AutoSize = true,
                UseMnemonic = false
            };
            _lblBrightVal = new Label
            {
                Text = "100%",
                ForeColor = AccentRed,
                Font = UiFonts.Semibold90,
                TextAlign = ContentAlignment.TopRight,
                Location = new Point(w - S(76), S(116)),
                Size = new Size(S(64), S(18)),
                UseMnemonic = false
            };

            _sliderBright = new ModernSlider(0, 100, 100, 10, AccentRed)
            {
                BackColor = BgCard,
                Location = new Point(cpad - S(4), S(139)),
                Size = new Size(w - (cpad - S(4)) * 2, S(26))
            };
            _sliderBright.ValueChanged += delegate
            {
                if (_suppressUi) return;
                int v = _sliderBright.Value;
                _lblBrightVal.Text = RangeText(v, _brightMax, _brightSrc != KeyboardRgbSensor.None && v > 0);
                _lblState.Text = v <= 0
                    ? L.T("Off (0%)")
                    : string.Format("{0} • {1}%", ModeName(_mode == KeyboardRgbMode.Off ? KeyboardRgbMode.Static : _mode), v);
            };
            _sliderBright.ValueCommitted += delegate
            {
                if (_suppressUi) return;
                int v = _sliderBright.Value;
                KeyboardRgbMode nextMode = v <= 0
                    ? KeyboardRgbMode.Off
                    : (_mode == KeyboardRgbMode.Off ? KeyboardRgbMode.Static : _mode);
                ApplyState(nextMode, _color, v, _speed);
            };

            colorControls.Add(lblBright);
            colorControls.Add(_lblBrightVal);
            colorControls.Add(_sliderBright);

            cardColor.Controls.AddRange(colorControls.ToArray());
            Controls.Add(cardColor);
            y += cardColor.Height + S(10);

            if (_steelSeries)
            {
                // --- WHITE BALANCE (right of the two cards) ---
                int wx = pad + w + S(10);
                int ww = fullW - w - S(10);
                var cardWhite = CreateCard(wx, topY, ww, y - S(10) - topY, L.T("WHITE BALANCE"));
                string[] names = { L.T("Red"), L.T("Green"), L.T("Blue") };
                Color[] accents = { AccentRed, AccentGreen, AccentBlue };
                int lblW = 0;
                var nameLabels = new Label[3];
                for (int i = 0; i < 3; i++)
                {
                    nameLabels[i] = new Label
                    {
                        Text = names[i],
                        ForeColor = TextMuted,
                        Font = UiFonts.Regular85,
                        Location = new Point(cpad, S(38) + i * S(32)),
                        AutoSize = true,
                        UseMnemonic = false
                    };
                    lblW = Math.Max(lblW, nameLabels[i].PreferredWidth);
                    cardWhite.Controls.Add(nameLabels[i]);
                }
                int sx = cpad + lblW + S(6);
                int valW = S(48);
                for (int i = 0; i < 3; i++)
                {
                    int idx = i;
                    var val = new Label
                    {
                        Text = _white[i] + "%",
                        ForeColor = TextPrimary,
                        Font = UiFonts.Semibold88,
                        TextAlign = ContentAlignment.TopRight,
                        Location = new Point(ww - cpad - valW, S(38) + i * S(32)),
                        Size = new Size(valW, S(18)),
                        UseMnemonic = false
                    };
                    var sld = new ModernSlider(10, 100, _white[i], 5, accents[i])
                    {
                        BackColor = BgCard,
                        Location = new Point(sx, S(34) + i * S(32)),
                        Size = new Size(ww - cpad - valW - S(4) - sx, S(26))
                    };
                    sld.ValueChanged += delegate { val.Text = sld.Value + "%"; };
                    sld.ValueCommitted += delegate { ApplyWhiteBalance(idx, sld.Value); };
                    _whiteSliders[i] = sld;
                    _whiteVals[i] = val;
                    cardWhite.Controls.Add(sld);
                    cardWhite.Controls.Add(val);
                }
                int hintY = S(38) + 3 * S(32) + S(6);
                cardWhite.Controls.Add(new Label
                {
                    Text = L.T("If white looks blue, lower Blue and a little Green. This scales every colour sent to the keyboard."),
                    Font = UiFonts.Regular80,
                    ForeColor = TextMuted,
                    Location = new Point(cpad, hintY),
                    Size = new Size(ww - cpad * 2, Math.Max(S(18), cardWhite.Height - hintY - S(8))),
                    UseMnemonic = false
                });
                Controls.Add(cardWhite);

                // --- PER-KEY COLOURS ---
                int mapW = fullW - cpad * 2;
                int mapH = (int)Math.Round(mapW * KeyMapControl.Rows / KeyMapControl.Cols);
                var cardKeys = CreateCard(pad, y, fullW, S(66) + mapH + S(66), L.T("PER-KEY COLOURS"));
                var lblPaint = new Label
                {
                    Text = L.T("Paint with:"),
                    ForeColor = TextMuted,
                    Font = UiFonts.Regular83,
                    Location = new Point(cpad, S(36)),
                    AutoSize = true,
                    UseMnemonic = false
                };
                cardKeys.Controls.Add(lblPaint);
                int px = cpad + lblPaint.PreferredWidth + S(8);
                _btnPaint = CreateButton("", px, S(31), S(44), S(26));
                _btnPaint.Click += delegate
                {
                    Color c;
                    if (AskColor(_paintColor, out c)) SetPaintColor(c);
                };
                _tips.SetToolTip(_btnPaint, L.T("The colour you paint keys with. Click to choose any colour."));
                cardKeys.Controls.Add(_btnPaint);
                px += S(44) + S(10);
                for (int i = 0; i < PresetColors.Length; i++)
                {
                    Color sw = PresetColors[i];
                    var b = new DarkButton
                    {
                        Text = "",
                        Location = new Point(px + i * S(28), S(33)),
                        Size = new Size(S(22), S(22)),
                        FlatStyle = FlatStyle.Flat,
                        BackColor = sw,
                        Cursor = Cursors.Hand,
                        TabStop = false,
                        UseMnemonic = false
                    };
                    b.FlatAppearance.BorderColor = BorderSubtle;
                    b.FlatAppearance.BorderSize = 1;
                    b.FlatAppearance.MouseOverBackColor = sw;
                    b.Click += delegate { SetPaintColor(sw); };
                    cardKeys.Controls.Add(b);
                }
                var btnClear = CreateButton(L.T("Reset all keys"), 0, S(31), S(130), S(26));
                btnClear.Left = fullW - cpad - btnClear.Width;
                btnClear.Click += delegate
                {
                    if (_keyColors.Count == 0) return;
                    var before = new Dictionary<byte, int>(_keyColors);
                    _keyColors.Clear();
                    CommitKeyColors(before);
                };
                _tips.SetToolTip(btnClear, L.T("Every key goes back to the colour chosen above."));
                cardKeys.Controls.Add(btnClear);

                _keyMap = new KeyMapControl(this)
                {
                    BackColor = BgCard,
                    Location = new Point(cpad, S(64)),
                    Size = new Size(mapW, mapH)
                };
                cardKeys.Controls.Add(_keyMap);
                cardKeys.Controls.Add(new Label
                {
                    Text = L.T("Click or drag to paint keys, right-click to reset a key. The picture is a guide, not this laptop's exact layout."),
                    Font = UiFonts.Regular80,
                    ForeColor = TextMuted,
                    Location = new Point(cpad, S(66) + mapH + S(4)),
                    Size = new Size(mapW, S(18)),
                    AutoEllipsis = true,
                    UseMnemonic = false
                });

                int presetY = S(66) + mapH + S(28);
                var lblPresets = new Label
                {
                    Text = L.T("Saved layouts:"),
                    ForeColor = TextMuted,
                    Font = UiFonts.Regular83,
                    Location = new Point(cpad, presetY + S(5)),
                    AutoSize = true,
                    UseMnemonic = false
                };
                cardKeys.Controls.Add(lblPresets);
                int prX = cpad + lblPresets.PreferredWidth + S(8);
                int btnW = S(78);
                int cmbW = Math.Max(S(140), fullW - cpad - prX - (btnW * 3 + S(18)));
                _cmbKeyPresets = CreateCombo(new[] { L.T("(none saved)") }, prX, presetY + S(1), cmbW);
                _cmbKeyPresets.SelectedIndexChanged += delegate { UpdateKeyPresetButtons(); };
                _btnKeyLoad = CreateButton(L.T("Load"), _cmbKeyPresets.Right + S(6), presetY, btnW, S(26));
                _btnKeySave = CreateButton(L.T("Save..."), _btnKeyLoad.Right + S(6), presetY, btnW, S(26));
                _btnKeyDelete = CreateButton(L.T("Delete"), _btnKeySave.Right + S(6), presetY, btnW, S(26));
                _btnKeyLoad.Click += delegate { LoadSelectedKeyPreset(); };
                _btnKeySave.Click += delegate { ShowKeyPresetNamePanel(); };
                _btnKeyDelete.Click += delegate { DeleteSelectedKeyPreset(); };
                _tips.SetToolTip(_btnKeyLoad, L.T("Apply the selected saved key layout."));
                _tips.SetToolTip(_btnKeySave, L.T("Save the current keyboard colour and painted keys under a name (up to 8)."));
                _tips.SetToolTip(_btnKeyDelete, L.T("Delete the selected saved key layout."));
                cardKeys.Controls.AddRange(new Control[] { _cmbKeyPresets, _btnKeyLoad, _btnKeySave, _btnKeyDelete });

                // Inline dark name box shown over the preset row when Save... is clicked (same pattern as Saved fan curves).
                _pnlKeyPresetName = new Panel
                {
                    Location = new Point(prX, presetY),
                    Size = new Size(fullW - cpad - prX, S(26)),
                    BackColor = BgCard,
                    Visible = false
                };
                int nbW = S(72);
                _txtKeyPresetName = new TextBox
                {
                    Location = new Point(0, S(2)),
                    Size = new Size(Math.Max(S(120), _pnlKeyPresetName.Width - nbW * 2 - S(12)), S(22)),
                    BackColor = BgButton,
                    ForeColor = TextPrimary,
                    BorderStyle = BorderStyle.FixedSingle,
                    Font = UiFonts.Regular85,
                    MaxLength = AppSettings.MaxFanPresetName
                };
                _txtKeyPresetName.KeyDown += (s, e) =>
                {
                    if (e.KeyCode == Keys.Enter) { e.Handled = true; e.SuppressKeyPress = true; SaveKeyPresetFromBox(); }
                };
                var btnNameOk = CreateButton(L.T("Save"), _pnlKeyPresetName.Width - nbW * 2 - S(6), 0, nbW, S(26));
                StyleButton(btnNameOk, true, AccentBlue);
                btnNameOk.Click += delegate { SaveKeyPresetFromBox(); };
                var btnNameCancel = CreateButton(L.T("Cancel"), _pnlKeyPresetName.Width - nbW, 0, nbW, S(26));
                btnNameCancel.Click += delegate { HideKeyPresetNamePanel(); };
                _pnlKeyPresetName.Controls.AddRange(new Control[] { _txtKeyPresetName, btnNameOk, btnNameCancel });
                cardKeys.Controls.Add(_pnlKeyPresetName);
                _pnlKeyPresetName.BringToFront();
                RefreshKeyPresets(null);

                Controls.Add(cardKeys);
                SetPaintColor(_paintColor);
                y += cardKeys.Height + S(10);
            }

            y = BuildFollowCard(pad, y, _steelSeries ? fullW : w, cpad);

            if (_hasLightbar)
            {
                bool wideBar = fullW >= S(600);
                int barH = _barMultiColor
                    ? (wideBar ? S(138) : S(198))
                    : (wideBar ? S(112) : S(146));
                var cardBar = _cardBar = CreateCard(pad, y, fullW, barH, _barIsTouchpad ? L.T("TOUCHPAD LIGHT") : L.T("FRONT LIGHTBAR"));

                _lblBarState = new Label
                {
                    Text = "",
                    Font = UiFonts.Semibold85,
                    ForeColor = TextMuted,
                    TextAlign = ContentAlignment.TopRight,
                    Location = new Point(fullW - cpad - S(220), S(9)),
                    Size = new Size(S(220), S(18)),
                    UseMnemonic = false
                };
                cardBar.Controls.Add(_lblBarState);

                if (_barMultiColor && wideBar)
                {
                    _btnBarOff = CreateButton(L.T("Off"), cpad, S(32), S(54), S(28));
                    _btnBarStatic = CreateButton(L.T("Static"), cpad + S(60), S(32), S(62), S(28));
                    _btnBarGradient = CreateButton(L.T("Gradient"), cpad + S(128), S(32), S(76), S(28));
                    _btnBarRainbow = CreateButton(L.T("Rainbow"), cpad + S(210), S(32), S(76), S(28));
                    _btnBarSync = CreateButton(L.T("Match Keyboard"), cpad + S(292), S(32), S(126), S(28));
                    cardBar.Controls.AddRange(new Control[] { _btnBarOff, _btnBarStatic, _btnBarGradient, _btnBarRainbow, _btnBarSync });
                }
                else
                {
                    _btnBarOff = CreateButton(L.T("Off"), cpad, S(32), S(66), S(28));
                    _btnBarStatic = CreateButton(L.T("Static"), cpad + S(72), S(32), S(74), S(28));
                    _btnBarSync = CreateButton(L.T("Match Keyboard"), cpad + S(152), S(32), S(136), S(28));
                    cardBar.Controls.AddRange(new Control[] { _btnBarOff, _btnBarStatic, _btnBarSync });
                    if (_barMultiColor)
                    {
                        _btnBarGradient = CreateButton(L.T("Gradient"), cpad, S(66), S(88), S(28));
                        _btnBarRainbow = CreateButton(L.T("Rainbow"), cpad + S(94), S(66), S(88), S(28));
                        cardBar.Controls.AddRange(new Control[] { _btnBarGradient, _btnBarRainbow });
                    }
                }
                if (_barMultiColor)
                {
                    _btnBarGradient.Click += delegate { ApplyLightbarState(true, false, LightbarPattern.Gradient, ShownBarColor, _barColor2, ShownBarBrightness > 0 ? ShownBarBrightness : 100); };
                    _btnBarRainbow.Click += delegate { ApplyLightbarState(true, false, LightbarPattern.Rainbow, ShownBarColor, _barColor2, ShownBarBrightness > 0 ? ShownBarBrightness : 100); };
                    _tips.SetToolTip(_btnBarGradient, L.T("Smooth blend from the chosen colour on the left to the end colour on the right."));
                    _tips.SetToolTip(_btnBarRainbow, L.T("Full rainbow spectrum across all segments of the front lightbar."));
                }
                _btnBarOff.Click += delegate { ApplyLightbarState(false, false, _barPattern, ShownBarColor, _barColor2, ShownBarBrightness); };
                _btnBarStatic.Click += delegate { ApplyLightbarState(true, false, LightbarPattern.Solid, ShownBarColor, _barColor2, ShownBarBrightness > 0 ? ShownBarBrightness : 100); };
                _btnBarSync.Click += delegate { ToggleLightbarSync(); };
                _tips.SetToolTip(_btnBarSync, _barIsTouchpad ? L.T("Keep the touchpad light matched to the keyboard colour and brightness.") : L.T("Keep the front lightbar matched to the keyboard colour and brightness."));

                int swY = (_barMultiColor && !wideBar) ? S(103) : S(71);
                for (int i = 0; i < PresetColors.Length; i++)
                {
                    Color sw = PresetColors[i];
                    var b = new DarkButton
                    {
                        Text = "",
                        Location = new Point(cpad + i * S(32), swY),
                        Size = new Size(S(24), S(24)),
                        FlatStyle = FlatStyle.Flat,
                        BackColor = sw,
                        Cursor = Cursors.Hand,
                        TabStop = false,
                        UseMnemonic = false
                    };
                    b.FlatAppearance.BorderColor = BorderSubtle;
                    b.FlatAppearance.BorderSize = 1;
                    b.FlatAppearance.MouseOverBackColor = sw;
                    b.Click += delegate
                    {
                        LightbarPattern nextPat = (_barMultiColor && !_barSync && _barPattern == LightbarPattern.Gradient)
                            ? LightbarPattern.Gradient : LightbarPattern.Solid;
                        ApplyLightbarState(true, false, nextPat, sw, _barColor2, ShownBarBrightness > 0 ? ShownBarBrightness : 100);
                    };
                    _barSwatches[i] = b;
                    cardBar.Controls.Add(b);
                }

                _btnBarCustom = CreateButton(L.T("Custom Color..."), cpad + S(262), swY - S(1), S(118), S(26));
                _btnBarCustom.Click += delegate { PickLightbarColor(); };
                cardBar.Controls.Add(_btnBarCustom);

                int devLabelX = cpad + S(390);
                if (_barMultiColor)
                {
                    int endX = wideBar ? cpad + S(388) : cpad + S(194);
                    int endY = wideBar ? S(71) : S(68);
                    var lblEnd = new Label
                    {
                        Text = L.T("End:"),
                        ForeColor = TextMuted,
                        Font = UiFonts.Regular83,
                        Location = new Point(endX, endY + S(4)),
                        AutoSize = true,
                        UseMnemonic = false
                    };
                    cardBar.Controls.Add(lblEnd);
                    int endBtnX = lblEnd.Left + lblEnd.PreferredWidth + S(6);
                    _btnBarColor2 = new DarkButton
                    {
                        Text = "",
                        Location = new Point(endBtnX, endY),
                        Size = new Size(S(34), S(24)),
                        FlatStyle = FlatStyle.Flat,
                        BackColor = _barColor2,
                        Cursor = Cursors.Hand,
                        TabStop = false,
                        UseMnemonic = false
                    };
                    _btnBarColor2.FlatAppearance.BorderColor = BorderSubtle;
                    _btnBarColor2.FlatAppearance.BorderSize = 1;
                    _btnBarColor2.FlatAppearance.MouseOverBackColor = _barColor2;
                    _btnBarColor2.Click += delegate { PickLightbarColor2(); };
                    _tips.SetToolTip(_btnBarColor2, L.T("Right-end colour for the gradient. Click to choose."));
                    cardBar.Controls.Add(_btnBarColor2);
                    devLabelX = _btnBarColor2.Right + S(10);

                    _barPreview = new GradientBar(BorderSubtle, TextPrimary, BgCard)
                    {
                        Location = new Point(cpad, wideBar ? S(108) : S(172)),
                        Size = new Size(fullW - cpad * 2, S(14))
                    };
                    _tips.SetToolTip(_barPreview, L.T("Preview of the front lightbar from left to right."));
                    cardBar.Controls.Add(_barPreview);
                }

                int brY = wideBar ? S(36) : (_barMultiColor ? S(138) : S(108));
                int brX = wideBar ? (_barMultiColor ? cpad + S(430) : cpad + S(304)) : cpad;
                var lblBarBr = new Label
                {
                    Text = L.T("Brightness"),
                    ForeColor = TextMuted,
                    Font = UiFonts.Regular85,
                    Location = new Point(brX, brY),
                    AutoSize = true,
                    UseMnemonic = false
                };
                cardBar.Controls.Add(lblBarBr);
                int valW = S(46);
                _lblBarBrightVal = new Label
                {
                    Text = _barBrightness + "%",
                    ForeColor = AccentRed,
                    Font = UiFonts.Semibold88,
                    TextAlign = ContentAlignment.TopRight,
                    Location = new Point(fullW - cpad - valW, brY),
                    Size = new Size(valW, S(18)),
                    UseMnemonic = false
                };
                int sldX = brX + lblBarBr.PreferredWidth + S(8);
                _sliderBarBright = new ModernSlider(0, 100, _barBrightness, 10, AccentRed)
                {
                    BackColor = BgCard,
                    Location = new Point(sldX, brY - S(4)),
                    Size = new Size(Math.Max(S(80), fullW - cpad - valW - S(6) - sldX), S(26))
                };
                _sliderBarBright.ValueChanged += delegate
                {
                    if (_suppressUi) return;
                    _lblBarBrightVal.Text = _sliderBarBright.Value + "%";
                };
                _sliderBarBright.ValueCommitted += delegate
                {
                    if (_suppressUi) return;
                    int v = _sliderBarBright.Value;
                    LightbarPattern pat = _barSync ? LightbarPattern.Solid : _barPattern;
                    ApplyLightbarState(v > 0, false, pat, ShownBarColor, _barColor2, v);
                };
                cardBar.Controls.AddRange(new Control[] { _lblBarBrightVal, _sliderBarBright });

                if (wideBar)
                {
                    cardBar.Controls.Add(new Label
                    {
                        Text = _rgb.LightbarDeviceName,
                        Font = UiFonts.Regular80,
                        ForeColor = TextMuted,
                        TextAlign = ContentAlignment.TopRight,
                        Location = new Point(devLabelX, S(75)),
                        Size = new Size(Math.Max(S(60), fullW - cpad - devLabelX), S(18)),
                        AutoEllipsis = true,
                        UseMnemonic = false
                    });
                }

                Controls.Add(cardBar);
                y += cardBar.Height + S(10);
            }

            _lblStatus = new Label
            {
                Text = !supported
                    ? L.T("Connect an MSI Mystic Light USB keyboard to control lighting.")
                    : _steelSeries
                        ? L.T("Close SteelSeries GG first (it overrides this). Re-applied at startup and after sleep.")
                        : !_rgb.SavesToFlash
                            ? L.T("Not stored by the keyboard: M-Helper re-sends it at startup and after sleep.")
                            : L.T("Saves to keyboard flash automatically (0% background CPU; Fn+F8 also works)."),
                Font = UiFonts.Regular80,
                ForeColor = supported ? TextMuted : AccentAmber,
                Location = new Point(pad, y),
                Size = new Size(fullW, S(18)), AutoEllipsis = true,
                UseMnemonic = false
            };
            Controls.Add(_lblStatus);
            y += S(28);

            UiScroll.SetHeight(this, y, null);
        }

        private void ApplySpeed(int nextSpeed)
        {
            if (nextSpeed == _speed && KeyboardRgbLive.IsEffectMode(_mode) && _brightness > 0) return;   // nothing to change
            KeyboardRgbMode nextMode = (_mode == KeyboardRgbMode.Off || _mode == KeyboardRgbMode.Static)
                ? KeyboardRgbMode.Breathing
                : _mode;
            ApplyState(nextMode, _color, _brightness > 0 ? _brightness : 100, nextSpeed);
        }

        // --- CARD: FOLLOW THE PC --- (returns the y below it)
        private int BuildFollowCard(int x, int y, int w, int cpad)
        {
            int rowH = S(34);
            int sub = S(14);   // indent of a setting that belongs to the row above
            string[] srcNames =
            {
                L.T("Fixed"), L.T("CPU load"), L.T("GPU load"), L.T("CPU or GPU load (higher)"),
                L.T("CPU temperature"), L.T("GPU temperature"), L.T("CPU or GPU temperature (hotter)")
            };
            string[] labels =
            {
                L.T("Effect follows:"), L.T("Busy effect:"), L.T("Switch at:"),
                L.T("Speed follows:"), L.T("Fastest:"),
                L.T("Brightness follows:"), L.T("Brightest:"),
                L.T("Colour follows:"), L.T("Colours:"), "", L.T("Presets:"),
                L.T("Temperature range:")
            };
            bool[] indented = { false, true, true, false, true, false, true, false, true, true, true, false };
            var controls = new List<Control>();
            int labelW = 0;
            var rowLabels = new Label[labels.Length];
            for (int i = 0; i < labels.Length; i++)
            {
                rowLabels[i] = new Label
                {
                    Text = labels[i],
                    ForeColor = TextMuted,
                    Font = UiFonts.Regular83,
                    Location = new Point(cpad + (indented[i] ? sub : 0), S(38) + i * rowH),
                    AutoSize = true,
                    UseMnemonic = false
                };
                labelW = Math.Max(labelW, rowLabels[i].Left + rowLabels[i].PreferredWidth);
                controls.Add(rowLabels[i]);
            }
            int cx = Math.Max(cpad + S(120), labelW + S(10));
            int cw = w - cpad - cx;
            int valW = S(64);
            Func<int, int> rowY = i => S(34) + i * rowH;

            // Effect
            _cmbEffectSrc = CreateCombo(srcNames, cx, rowY(0), cw);
            _cmbEffectSrc.SelectedIndexChanged += delegate { if (!_suppressUi) ApplyFollow(); };
            _tips.SetToolTip(_cmbEffectSrc, L.T("Switch to the busy effect when the PC gets busy or hot, and back when it calms down."));
            bool noWave = _rgb != null && _rgb.IsSupported && !_rgb.SupportsWave;
            _busyModes = noWave
                ? new[] { KeyboardRgbMode.Static, KeyboardRgbMode.Breathing, KeyboardRgbMode.Cycle }
                : new[] { KeyboardRgbMode.Static, KeyboardRgbMode.Breathing, KeyboardRgbMode.Cycle, KeyboardRgbMode.Wave };
            _cmbBusyMode = CreateCombo(Array.ConvertAll(_busyModes, m => ModeName(m)), cx, rowY(1), cw);
            _cmbBusyMode.SelectedIndexChanged += delegate { if (!_suppressUi) ApplyFollow(); };
            _sliderSwitch = CreateFollowSlider(AppSettings.MinRgbEffectSwitchPct, AppSettings.MaxRgbEffectSwitchPct, _switchPct, 5,
                cx, rowY(2), cw - valW, AccentAmber);
            _lblSwitchVal = CreateValueLabel(w - cpad - valW, rowY(2) + S(4), valW, AccentAmber);
            _sliderSwitch.ValueChanged += delegate { if (!_suppressUi) _lblSwitchVal.Text = SwitchText(_sliderSwitch.Value); };
            _tips.SetToolTip(_sliderSwitch, L.T("Where the busy effect starts: a share of the load, or of the temperature range below.\nIt goes back a little lower, so it does not flicker at the edge."));

            // Speed
            _cmbSpeedSrc = CreateCombo(srcNames, cx, rowY(3), cw);
            _cmbSpeedSrc.SelectedIndexChanged += delegate { if (!_suppressUi) ApplyFollow(); };
            _tips.SetToolTip(_cmbSpeedSrc, L.T("Breathing, Cycle and Wave go from the Speed slider (idle) to Fastest (full load or the top of the temperature range).\nM-Helper must be running; the keyboard keeps the slider speed after a restart."));
            _sliderSpeedMax = CreateFollowSlider(0, 100, _speedMax, 5, cx, rowY(4), cw - valW, AccentBlue);
            _lblSpeedMaxVal = CreateValueLabel(w - cpad - valW, rowY(4) + S(4), valW, AccentBlue);
            _sliderSpeedMax.ValueChanged += delegate { if (!_suppressUi) _lblSpeedMaxVal.Text = _sliderSpeedMax.Value + "%"; };
            _tips.SetToolTip(_sliderSpeedMax, L.T("Speed at full load. Below the Speed slider, the effect slows down as the PC gets busy."));

            // Brightness
            _cmbBrightSrc = CreateCombo(srcNames, cx, rowY(5), cw);
            _cmbBrightSrc.SelectedIndexChanged += delegate { if (!_suppressUi) ApplyFollow(); };
            _tips.SetToolTip(_cmbBrightSrc, L.T("The lighting goes from the Brightness slider (idle) to Brightest (full load or the top of the temperature range).\nM-Helper must be running; the keyboard keeps the slider brightness after a restart."));
            _sliderBrightMax = CreateFollowSlider(1, 100, _brightMax, 5, cx, rowY(6), cw - valW, AccentRed);
            _lblBrightMaxVal = CreateValueLabel(w - cpad - valW, rowY(6) + S(4), valW, AccentRed);
            _sliderBrightMax.ValueChanged += delegate { if (!_suppressUi) _lblBrightMaxVal.Text = _sliderBrightMax.Value + "%"; };
            _tips.SetToolTip(_sliderBrightMax, L.T("Brightness at full load. Below the Brightness slider, the lighting dims as the PC gets busy."));

            // Colour
            _cmbColorSrc = CreateCombo(srcNames, cx, rowY(7), cw);
            _cmbColorSrc.SelectedIndexChanged += delegate { if (!_suppressUi) ApplyFollow(); };
            _tips.SetToolTip(_cmbColorSrc, L.T("Static, Breathing, Wave and Cycle take a colour along the colours below, left at idle, right at full load or the top of the temperature range.\nWave and Cycle run in that one colour. M-Helper must be running."));
            for (int i = 0; i < _followBtns.Length; i++)
            {
                int idx = i;
                var b = new DarkButton
                {
                    Text = "",
                    Location = new Point(i * S(30), S(1)),
                    Size = new Size(S(26), S(26)),
                    FlatStyle = FlatStyle.Flat,
                    Cursor = Cursors.Hand,
                    TabStop = false,
                    UseMnemonic = false,
                    Visible = false
                };
                b.FlatAppearance.BorderColor = BorderSubtle;
                b.FlatAppearance.BorderSize = 1;
                b.MouseUp += (s, e) =>
                {
                    if (idx >= _followColors.Count) return;
                    if (e.Button == MouseButtons.Right)
                    {
                        if (_followColors.Count <= AppSettings.MinRgbFollowColors)
                        {
                            SetStatus(L.F("Keep at least {0} colours.", AppSettings.MinRgbFollowColors), true);
                            return;
                        }
                        _followColors.RemoveAt(idx);
                        ApplyFollow();
                    }
                    else if (e.Button == MouseButtons.Left)
                    {
                        Color c;
                        if (AskColor(FromRgb(_followColors[idx]), out c)) { _followColors[idx] = c.ToArgb() & 0xFFFFFF; ApplyFollow(); }
                    }
                };
                _tips.SetToolTip(b, L.T("Click to change this colour, right-click to remove it. Left is idle, right is full."));
                _followBtns[i] = b;
            }
            _followSwatches = new Panel { BackColor = BgCard, Location = new Point(cx, rowY(8)), Size = new Size(cw, S(28)) };
            _followSwatches.Controls.AddRange(_followBtns);
            controls.Add(_followSwatches);
            _btnAddFollow = CreateButton("+", 0, S(1), S(26), S(26));
            _btnAddFollow.Click += delegate
            {
                Color c;
                if (_followColors.Count < AppSettings.MaxRgbFollowColors && AskColor(FromRgb(_followColors[_followColors.Count - 1]), out c))
                {
                    _followColors.Add(c.ToArgb() & 0xFFFFFF);
                    ApplyFollow();
                }
            };
            _tips.SetToolTip(_btnAddFollow, L.F("Add a colour at the hot end (up to {0}).", AppSettings.MaxRgbFollowColors));
            _followSwatches.Controls.Add(_btnAddFollow);

            _gradient = new GradientBar(BorderSubtle, TextPrimary, BgCard)
            {
                Location = new Point(cx, rowY(9) + S(6)),
                Size = new Size(cw, S(16))
            };
            _tips.SetToolTip(_gradient, L.T("The colours the keyboard runs through; the mark shows where it is now."));
            controls.Add(_gradient);

            int pw = (cw - S(6)) / 2;
            _btnPresetNoGreen = CreateButton(L.T("Blue, orange, red"), cx, rowY(10), pw, S(26));
            _btnPresetNoGreen.Click += delegate { SetFollowColors(AppSettings.DefaultRgbFollowColors); };
            _btnPresetGreen = CreateButton(L.T("Blue, green, red"), cx + pw + S(6), rowY(10), cw - pw - S(6), S(26));
            _btnPresetGreen.Click += delegate { SetFollowColors(GreenFollowColors); };
            controls.Add(_btnPresetNoGreen);
            controls.Add(_btnPresetGreen);

            // Temperature range
            var lows = new List<string>();
            for (int t = AppSettings.MinRgbTempC; t <= AppSettings.MaxRgbTempC - AppSettings.MinRgbTempSpanC; t += TempStepC) lows.Add(t + " °C");
            var highs = new List<string>();
            for (int t = AppSettings.MinRgbTempC + AppSettings.MinRgbTempSpanC; t <= AppSettings.MaxRgbTempC; t += TempStepC) highs.Add(t + " °C");
            var lblTo = new Label
            {
                Text = L.T("to"),
                ForeColor = TextMuted,
                Font = UiFonts.Regular83,
                AutoSize = true,
                UseMnemonic = false
            };
            int toW = lblTo.PreferredWidth + S(12);
            int tw = (cw - toW) / 2;
            _cmbTempLow = CreateCombo(lows.ToArray(), cx, rowY(11), tw);
            lblTo.Location = new Point(cx + tw + S(6), rowY(11) + S(4));
            _cmbTempHigh = CreateCombo(highs.ToArray(), cx + tw + toW, rowY(11), cw - tw - toW);
            _cmbTempLow.SelectedIndexChanged += delegate { if (!_suppressUi) ApplyTempRange(true); };
            _cmbTempHigh.SelectedIndexChanged += delegate { if (!_suppressUi) ApplyTempRange(false); };
            _tips.SetToolTip(_cmbTempLow, L.T("At this temperature and below, anything following a temperature is at its idle end."));
            _tips.SetToolTip(_cmbTempHigh, L.T("At this temperature and above, anything following a temperature is at its full end."));
            controls.Add(lblTo);

            _followCommit = new Timer { Interval = 400 };
            _followCommit.Tick += delegate { _followCommit.Stop(); if (!IsDisposed) ApplyFollow(); };
            FormClosed += delegate
            {
                bool pending = _followCommit.Enabled;
                _followCommit.Stop();
                if (pending) ApplyFollow();
                _followCommit.Dispose();
            };
            foreach (ModernSlider sl in new[] { _sliderSwitch, _sliderSpeedMax, _sliderBrightMax })
                sl.ValueCommitted += delegate { if (_suppressUi) return; _followCommit.Stop(); _followCommit.Start(); };

            controls.AddRange(new Control[]
            {
                _cmbEffectSrc, _cmbBusyMode, _sliderSwitch, _lblSwitchVal,
                _cmbSpeedSrc, _sliderSpeedMax, _lblSpeedMaxVal,
                _cmbBrightSrc, _sliderBrightMax, _lblBrightMaxVal,
                _cmbColorSrc, _cmbTempLow, _cmbTempHigh
            });
            Func<bool> always = () => true;
            Func<bool> effectsRow = () => !NoEffects();
            Func<bool> anyTemp = () => AppSettings.IsTempSensor(_effectSrc) || AppSettings.IsTempSensor(_speedSrc)
                || AppSettings.IsTempSensor(_brightSrc) || AppSettings.IsTempSensor(_colorSrc);
            Control[][] rowItems =
            {
                new Control[] { _cmbEffectSrc }, new Control[] { _cmbBusyMode }, new Control[] { _sliderSwitch, _lblSwitchVal },
                new Control[] { _cmbSpeedSrc }, new Control[] { _sliderSpeedMax, _lblSpeedMaxVal },
                new Control[] { _cmbBrightSrc }, new Control[] { _sliderBrightMax, _lblBrightMaxVal },
                new Control[] { _cmbColorSrc }, new Control[] { _followSwatches }, new Control[] { _gradient },
                new Control[] { _btnPresetNoGreen, _btnPresetGreen },
                new Control[] { _cmbTempLow, lblTo, _cmbTempHigh }
            };
            Func<bool>[] shows =
            {
                effectsRow, () => !NoEffects() && _effectSrc != KeyboardRgbSensor.None,
                () => !NoEffects() && _effectSrc != KeyboardRgbSensor.None,
                effectsRow, () => !NoEffects() && _speedSrc != KeyboardRgbSensor.None,
                always, () => _brightSrc != KeyboardRgbSensor.None,
                always, () => _colorSrc != KeyboardRgbSensor.None, () => _colorSrc != KeyboardRgbSensor.None,
                () => _colorSrc != KeyboardRgbSensor.None,
                anyTemp
            };
            _followRows.Clear();
            for (int i = 0; i < rowItems.Length; i++)
            {
                var items = new List<Control>(rowItems[i]);
                items.Insert(0, rowLabels[i]);
                var offsets = new int[items.Count];
                for (int k = 0; k < items.Count; k++) offsets[k] = items[k].Top - rowY(i);
                _followRows.Add(new FollowRow { Items = items.ToArray(), Offsets = offsets, Show = shows[i] });
            }

            _followCard = CreateCard(x, y, w, rowY(12) + S(8), L.T("FOLLOW THE PC"));
            _followCard.Controls.AddRange(controls.ToArray());
            Controls.Add(_followCard);
            LayoutFollowRows();
            return y + _followCard.Height + S(10);
        }

        // Shows the rows whose setting is in use, stacks them, and fits the card, the status line and the window to them.
        // Returns false when nothing changed.
        private bool LayoutFollowRows()
        {
            var key = new System.Text.StringBuilder();
            foreach (FollowRow r in _followRows) key.Append(r.Show() ? '1' : '0');
            if (key.ToString() == _followLayoutKey) return false;
            _followLayoutKey = key.ToString();

            int rowH = S(34);
            int y = S(34);
            _followCard.SuspendLayout();
            foreach (FollowRow r in _followRows)
            {
                bool show = r.Show();
                for (int k = 0; k < r.Items.Length; k++)
                {
                    r.Items[k].Visible = show;
                    if (show) r.Items[k].Top = y + r.Offsets[k];
                }
                if (show) y += rowH;
            }
            _followCard.Height = y + S(4);
            _followCard.ResumeLayout(true);
            _followCard.Invalidate();
            return true;
        }

        // After the FOLLOW THE PC card changed height: move the lightbar card and the status line under it and fit the window.
        private void RelayoutBelowFollow()
        {
            if (_lblStatus == null) return;
            int y = _followCard.Bottom + S(10);
            if (_cardBar != null) { _cardBar.Top = y; y = _cardBar.Bottom + S(10); }
            _lblStatus.Top = y;
            UiScroll.SetHeight(this, _lblStatus.Top + S(28), null);
        }

        private ModernSlider CreateFollowSlider(int min, int max, int value, int step, int x, int y, int w, Color accent)
        {
            return new ModernSlider(min, max, value, step, accent)
            {
                BackColor = BgCard,
                Location = new Point(x - S(4), y),
                Size = new Size(w, S(26))
            };
        }

        private Label CreateValueLabel(int x, int y, int w, Color color)
        {
            return new Label
            {
                ForeColor = color,
                Font = UiFonts.Semibold90,
                TextAlign = ContentAlignment.TopRight,
                Location = new Point(x, y),
                Size = new Size(w, S(18)),
                UseMnemonic = false
            };
        }

        private static Color FromRgb(int c)
        {
            return Color.FromArgb((c >> 16) & 0xFF, (c >> 8) & 0xFF, c & 0xFF);
        }

        // "60%", or the temperature the switch point stands for when the effect follows a temperature.
        private string SwitchText(int pct)
        {
            if (!AppSettings.IsTempSensor(_effectSrc)) return pct + "%";
            int t = (int)Math.Round(_tempLow + (_tempHigh - _tempLow) * pct / 100.0);
            return t + " °C";
        }

        private void SetFollowColors(int[] colors)
        {
            _followColors.Clear();
            _followColors.AddRange(colors);
            ApplyFollow();
        }

        // One end of the temperature range changed: keep the range at least MinRgbTempSpanC wide by moving the other end.
        private void ApplyTempRange(bool lowChanged)
        {
            int low = AppSettings.MinRgbTempC + Math.Max(0, _cmbTempLow.SelectedIndex) * TempStepC;
            int high = AppSettings.MinRgbTempC + AppSettings.MinRgbTempSpanC + Math.Max(0, _cmbTempHigh.SelectedIndex) * TempStepC;
            if (high - low < AppSettings.MinRgbTempSpanC)
            {
                if (lowChanged) high = low + AppSettings.MinRgbTempSpanC;
                else low = high - AppSettings.MinRgbTempSpanC;
            }
            AppSettings.ClampTempRange(low, high, out _tempLow, out _tempHigh);
            ApplyFollow();
        }

        // Anything on the FOLLOW THE PC card changed: saved and started by the main window (_onChanged).
        // Nothing is written to the keyboard's flash.
        private void ApplyFollow()
        {
            _effectSrc = Sources[Math.Max(0, _cmbEffectSrc.SelectedIndex)];
            _busyMode = _busyModes[Math.Max(0, _cmbBusyMode.SelectedIndex)];
            _switchPct = _sliderSwitch.Value;
            _speedSrc = Sources[Math.Max(0, _cmbSpeedSrc.SelectedIndex)];
            _speedMax = _sliderSpeedMax.Value;
            _brightSrc = Sources[Math.Max(0, _cmbBrightSrc.SelectedIndex)];
            _brightMax = _sliderBrightMax.Value;
            _colorSrc = Sources[Math.Max(0, _cmbColorSrc.SelectedIndex)];
            _settings.UpdateRgbSources(_speedSrc, _colorSrc, _brightSrc);
            _settings.UpdateRgbEffectFollow(_effectSrc, _busyMode, _switchPct);
            _settings.UpdateRgbFollow(_speedMax, _brightMax, _tempLow, _tempHigh, _followColors.ToArray());
            RefreshUi();
            string saveErr;
            if (!_settings.Save(out saveErr))
            {
                SetStatus(L.F("Settings save failed: {0}", saveErr), true);
                return;
            }
            if (_onChanged != null) _onChanged();

            bool off = _mode == KeyboardRgbMode.Off || _brightness <= 0;
            bool any = _effectSrc != KeyboardRgbSensor.None || _speedSrc != KeyboardRgbSensor.None
                || _colorSrc != KeyboardRgbSensor.None || _brightSrc != KeyboardRgbSensor.None;
            if (!any)
                SetStatus(L.T("Lighting is fixed."), false);
            else if (off)
                SetStatus(L.T("Lighting follows the PC once it is on."), false);
            else if (FollowHint() != null)
                SetStatus(FollowHint(), true);
            else if (_speedSrc != KeyboardRgbSensor.None && !KeyboardRgbLive.IsEffectMode(_mode)
                && (_effectSrc == KeyboardRgbSensor.None || !KeyboardRgbLive.IsEffectMode(_busyMode)))
                SetStatus(L.T("Speed follows the PC in Breathing, Cycle and Wave."), false);
            else
                SetStatus(L.T("Lighting follows the PC while M-Helper runs (not saved to the keyboard)."), false);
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

        // SteelSeries only: one white-balance channel changed. Saved, and shown at once when a colour is on.
        private void ApplyWhiteBalance(int channel, int pct)
        {
            if (!_steelSeries) return;
            int old = _white[channel];
            _white[channel] = KeyboardRgbController.ClampWhiteBalance(pct);
            _rgb.SetWhiteBalance(_white[0], _white[1], _white[2]);
            _settings.UpdateRgbWhiteBalance(_white[0], _white[1], _white[2]);

            if (_mode == KeyboardRgbMode.Static && _brightness > 0)
            {
                if (!ApplyState(_mode, _color, _brightness, _speed))
                {
                    // The keyboard did not take it: put the previous value back.
                    _white[channel] = old;
                    _rgb.SetWhiteBalance(_white[0], _white[1], _white[2]);
                    _settings.UpdateRgbWhiteBalance(_white[0], _white[1], _white[2]);
                    _whiteSliders[channel].SetValueSilently(old);
                    _whiteVals[channel].Text = old + "%";
                }
                return;
            }

            string saveErr;
            if (_settings.Save(out saveErr)) SetStatus(L.T("White balance saved."), false);
            else SetStatus(L.F("Settings save failed: {0}", saveErr), true);
        }

        private void SetPaintColor(Color c)
        {
            _paintColor = Color.FromArgb(c.R, c.G, c.B);
            if (_btnPaint == null) return;
            _btnPaint.BackColor = _paintColor;
            _btnPaint.FlatAppearance.MouseOverBackColor = _paintColor;
            _btnPaint.FlatAppearance.BorderColor = TextPrimary;
        }

        // Per-key colours changed (the map is already edited): send them, save them; on failure put `before` back.
        private void CommitKeyColors(Dictionary<byte, int> before)
        {
            _rgb.SetKeyColors(_keyColors);
            _settings.UpdateRgbKeyColors(_keyColors);
            // SteelSeries: painted keys sit on top of a running effect, so keep it; otherwise painting means Static.
            KeyboardRgbMode keep = _steelSeries && (_mode == KeyboardRgbMode.Breathing || _mode == KeyboardRgbMode.Cycle || _mode == KeyboardRgbMode.Wave)
                ? _mode : KeyboardRgbMode.Static;
            if (!ApplyState(keep, _color, _brightness > 0 ? _brightness : 100, _speed))
            {
                _keyColors.Clear();
                foreach (KeyValuePair<byte, int> kv in before) _keyColors[kv.Key] = kv.Value;
                _rgb.SetKeyColors(_keyColors);
                _settings.UpdateRgbKeyColors(_keyColors);
            }
            if (_keyMap != null) _keyMap.Invalidate();
        }

        private void RefreshKeyPresets(string selectName)
        {
            if (_cmbKeyPresets == null) return;
            List<AppSettings.KeyLayoutPreset> list = _settings.GetKeyPresets();
            _keyPresetNames.Clear();
            _cmbKeyPresets.Items.Clear();
            int sel = -1;
            for (int i = 0; i < list.Count; i++)
            {
                _keyPresetNames.Add(list[i].Name);
                _cmbKeyPresets.Items.Add(list[i].Name);
                if (selectName != null && string.Equals(list[i].Name, selectName, StringComparison.CurrentCultureIgnoreCase))
                    sel = i;
            }
            if (_keyPresetNames.Count == 0)
            {
                _cmbKeyPresets.Items.Add(L.T("(none saved)"));
                _cmbKeyPresets.SelectedIndex = 0;
            }
            else
            {
                _cmbKeyPresets.SelectedIndex = sel >= 0 ? sel : 0;
            }
            UpdateKeyPresetButtons();
        }

        private string SelectedKeyPresetName()
        {
            if (_cmbKeyPresets == null) return null;
            int idx = _cmbKeyPresets.SelectedIndex;
            return idx >= 0 && idx < _keyPresetNames.Count ? _keyPresetNames[idx] : null;
        }

        private void UpdateKeyPresetButtons()
        {
            bool has = SelectedKeyPresetName() != null;
            if (_btnKeyLoad != null) _btnKeyLoad.Enabled = has;
            if (_btnKeyDelete != null) _btnKeyDelete.Enabled = has;
        }

        private void ShowKeyPresetNamePanel()
        {
            if (_pnlKeyPresetName == null || _txtKeyPresetName == null) return;
            _txtKeyPresetName.Text = SelectedKeyPresetName() ?? "";
            _pnlKeyPresetName.Visible = true;
            _txtKeyPresetName.Focus();
            _txtKeyPresetName.SelectAll();
        }

        private void HideKeyPresetNamePanel()
        {
            if (_pnlKeyPresetName != null) _pnlKeyPresetName.Visible = false;
        }

        private void SaveKeyPresetFromBox()
        {
            if (_txtKeyPresetName == null) return;
            string name = AppSettings.CleanFanPresetName(_txtKeyPresetName.Text);
            if (name.Length == 0)
            {
                SetStatus(L.T("Enter a name for the key layout."), true);
                _txtKeyPresetName.Focus();
                return;
            }
            if (!_settings.SaveKeyPreset(name, _color.ToArgb() & 0xFFFFFF, _keyColors))
            {
                SetStatus(L.F("Maximum of {0} saved key layouts reached. Delete one first.", AppSettings.MaxKeyPresets), true);
                return;
            }
            string saveErr;
            if (!_settings.Save(out saveErr))
            {
                SetStatus(L.F("Settings save failed: {0}", saveErr), true);
                return;
            }
            HideKeyPresetNamePanel();
            RefreshKeyPresets(name);
            SetStatus(L.F("Key layout \"{0}\" saved.", name), false);
        }

        private void LoadSelectedKeyPreset()
        {
            string name = SelectedKeyPresetName();
            if (name == null) return;
            AppSettings.KeyLayoutPreset p = _settings.FindKeyPreset(name);
            if (p == null) { RefreshKeyPresets(null); return; }

            var before = new Dictionary<byte, int>(_keyColors);
            _keyColors.Clear();
            if (p.KeyColors != null)
                foreach (KeyValuePair<byte, int> kv in p.KeyColors) _keyColors[kv.Key] = kv.Value;

            _rgb.SetKeyColors(_keyColors);
            _settings.UpdateRgbKeyColors(_keyColors);
            Color baseCol = FromRgb(p.BaseColorRgb);
            if (!ApplyState(KeyboardRgbMode.Static, baseCol, _brightness > 0 ? _brightness : 100, _speed))
            {
                _keyColors.Clear();
                foreach (KeyValuePair<byte, int> kv in before) _keyColors[kv.Key] = kv.Value;
                _rgb.SetKeyColors(_keyColors);
                _settings.UpdateRgbKeyColors(_keyColors);
            }
            else
            {
                SetStatus(L.F("Key layout \"{0}\" loaded.", p.Name), false);
            }
            if (_keyMap != null) _keyMap.Invalidate();
        }

        private void DeleteSelectedKeyPreset()
        {
            string name = SelectedKeyPresetName();
            if (name == null) return;
            if (!_settings.DeleteKeyPreset(name)) return;
            string saveErr;
            _settings.Save(out saveErr);
            RefreshKeyPresets(null);
            SetStatus(L.F("Key layout \"{0}\" deleted.", name), false);
        }

        private void PickCustomColor()
        {
            if (_rgb == null || !_rgb.IsSupported) return;
            using (var dlg = new ColorDialog { Color = _color, FullOpen = true, AnyColor = true })
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    KeyboardRgbMode nextMode = _mode == KeyboardRgbMode.Breathing ? KeyboardRgbMode.Breathing : KeyboardRgbMode.Static;
                    ApplyState(nextMode, dlg.Color, _brightness > 0 ? _brightness : 100, _speed);
                }
            }
        }

        private bool AskColor(Color start, out Color picked)
        {
            picked = start;
            if (_rgb == null || !_rgb.IsSupported) return false;
            using (var dlg = new ColorDialog { Color = start, FullOpen = true, AnyColor = true })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return false;
                picked = dlg.Color;
                return true;
            }
        }

        // Effect colours changed: show them on the keyboard (switches to Wave unless Cycle is on).
        private void ApplyEffectColors()
        {
            var arr = new int[_effectColors.Count];
            for (int i = 0; i < arr.Length; i++) arr[i] = _effectColors[i].ToArgb() & 0xFFFFFF;
            int[] oldArr = _settings.GetRgbSettings().EffectColors;
            _settings.UpdateRgbEffectColors(arr);
            KeyboardRgbMode next = _mode == KeyboardRgbMode.Cycle || !_rgb.SupportsWave ? KeyboardRgbMode.Cycle : KeyboardRgbMode.Wave;
            if (!ApplyState(next, _color, _brightness > 0 ? _brightness : 100, _speed))
            {
                // The keyboard did not take them: put the previous effect colours back.
                _settings.UpdateRgbEffectColors(oldArr);
                _effectColors.Clear();
                if (oldArr != null)
                    foreach (int c in oldArr)
                        _effectColors.Add(Color.FromArgb((c >> 16) & 0xFF, (c >> 8) & 0xFF, c & 0xFF));
                RefreshUi();
            }
        }

        // True when the keyboard accepted the new state (even if saving the settings then failed).
        private bool ApplyState(KeyboardRgbMode mode, Color color, int brightness, int speed)
        {
            int newBrightness = Math.Max(0, Math.Min(100, brightness));
            KeyboardRgbMode newMode = newBrightness <= 0 ? KeyboardRgbMode.Off : mode;

            if (_rgb == null || !_rgb.IsSupported)
            {
                RefreshUi();
                SetStatus(L.T("No MysticLight USB keyboard detected."), true);
                return false;
            }

            // Keep and save the new state only once the keyboard took it; on failure RefreshUi puts the old one back.
            string hwErr;
            bool ok = _rgb.Apply(newMode, color, newBrightness, speed, true, _effectColors.ToArray(), out hwErr);
            if (!ok)
            {
                RefreshUi();
                SetStatus(L.F("RGB error: {0}", hwErr), true);
                return false;
            }

            _brightness = newBrightness;
            _mode = newMode;
            _color = color;
            _speed = speed;
            if (_hasLightbar && _barReapply && _barSync)
            {
                string barErr;
                _rgb.ApplyLightbar(_mode != KeyboardRgbMode.Off && _brightness > 0, _color, _brightness, out barErr);
            }
            RefreshUi();
            _settings.UpdateRgbPreferences(_mode, _color.ToArgb() & 0xFFFFFF, _brightness, _speed);
            // The keyboard keeps nothing: from the first apply on, M-Helper sends the lighting again at startup / resume.
            if (!_rgb.SavesToFlash) _settings.SetRgbSteelSeriesReapply(true);
            string saveErr;
            bool saved = _settings.Save(out saveErr);

            if (!saved)
            {
                SetStatus(L.F("Applied to keyboard, but settings save failed: {0}", saveErr), true);
                return true;
            }

            string done;
            if (!_rgb.SavesToFlash)
                done = _mode == KeyboardRgbMode.Off
                    ? L.T("Keyboard lighting turned OFF.")
                    : L.F("Applied {0} at {1}% brightness.", ModeName(_mode), _brightness);
            else if (_mode == KeyboardRgbMode.Off)
                done = L.T("Keyboard lighting turned OFF (saved to flash).");
            else if (_mode != KeyboardRgbMode.Cycle && _mode != KeyboardRgbMode.Wave)
                done = L.F("Applied {0} at {1}% brightness (saved to flash).", ModeName(_mode), _brightness);
            else if (_effectColors.Count == 0)
                done = L.F("Applied {0} (rainbow) at {1}% brightness (saved to flash).", ModeName(_mode), _brightness);
            else if (_effectColors.Count == 1)
                done = L.F("Applied {0} ({1} colour) at {2}% brightness (saved to flash).", ModeName(_mode), _effectColors.Count, _brightness);
            else
                done = L.F("Applied {0} ({1} colours) at {2}% brightness (saved to flash).", ModeName(_mode), _effectColors.Count, _brightness);
            string hint = FollowHint();
            SetStatus(hint ?? done, hint != null);

            if (_onChanged != null) _onChanged();
            return true;
        }

        // What the light shows now: the keyboard's colour / brightness while it is matched, else its own. A button that ends
        // the match starts from here, so the light does not jump back to an older colour of its own.
        private Color ShownBarColor { get { return _barSync ? _color : _barColor; } }
        private int ShownBarBrightness { get { return _barSync ? _brightness : _barBrightness; } }

        /// <summary>The lighting was changed outside this window (hotkey, tray): show it, nothing is sent.</summary>
        internal void ReloadLighting()
        {
            _speedCommit.Stop();
            KeyboardRgbSettings s = _settings.GetRgbSettings();
            _mode = s.Mode;
            _color = FromRgb(s.ColorRgb);
            _brightness = s.BrightnessPct;
            _speed = s.SpeedPct;
            if (_hasLightbar)
            {
                _barOn = s.LightbarOn;
                _barSync = s.LightbarSync;
                _barPattern = _barMultiColor ? s.LightbarPattern : LightbarPattern.Solid;
                _barColor = FromRgb(s.LightbarColorRgb);
                _barColor2 = FromRgb(s.LightbarColor2Rgb);
                _barBrightness = s.LightbarBrightnessPct;
                _barReapply = s.LightbarReapply;
            }
            RefreshUi();
        }

        private void PickLightbarColor()
        {
            if (!_hasLightbar) return;
            Color start = ShownBarColor;
            using (var dlg = new ColorDialog { Color = start, FullOpen = true, AnyColor = true })
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    LightbarPattern nextPat = (_barMultiColor && !_barSync && _barPattern == LightbarPattern.Gradient)
                        ? LightbarPattern.Gradient : LightbarPattern.Solid;
                    ApplyLightbarState(true, false, nextPat, dlg.Color, _barColor2, ShownBarBrightness > 0 ? ShownBarBrightness : 100);
                }
            }
        }

        private void PickLightbarColor2()
        {
            if (!_barMultiColor) return;
            using (var dlg = new ColorDialog { Color = _barColor2, FullOpen = true, AnyColor = true })
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                    ApplyLightbarState(true, false, LightbarPattern.Gradient, ShownBarColor, dlg.Color, ShownBarBrightness > 0 ? ShownBarBrightness : 100);
            }
        }

        private void ToggleLightbarSync()
        {
            if (!_hasLightbar) return;
            if (_barReapply && _barSync)
            {
                // Detach from keyboard while keeping the current displayed colour/brightness on the lightbar.
                _barSync = false;
                _barPattern = LightbarPattern.Solid;
                _barOn = _mode != KeyboardRgbMode.Off && _brightness > 0;
                _barColor = _color;
                _barBrightness = _brightness;
                string ignored;
                if (_live != null) _rgb.ApplyLightbar(_barOn, _barColor, _barBrightness, out ignored);   // it may show a live colour
                _settings.UpdateLightbarPreferences(_barOn, false, _barPattern, _barColor.ToArgb() & 0xFFFFFF, _barColor2.ToArgb() & 0xFFFFFF, _barBrightness);
                string saveErr;
                _settings.Save(out saveErr);
                RefreshUi();
                SetStatus(_barIsTouchpad ? L.T("Touchpad light set to independent colour.") : L.T("Lightbar set to independent colour."), false);
                return;
            }

            bool wantOn = _mode != KeyboardRgbMode.Off && _brightness > 0;
            ApplyLightbarState(wantOn, true, LightbarPattern.Solid, _color, _barColor2, _brightness);
        }

        private void ApplyLightbarState(bool on, bool sync, LightbarPattern pattern, Color color, Color color2, int brightness)
        {
            if (!_hasLightbar) return;
            int newBrightness = Math.Max(0, Math.Min(100, brightness));
            bool newOn = on && newBrightness > 0;
            LightbarPattern newPattern = (_barMultiColor && !sync) ? pattern : LightbarPattern.Solid;

            string hwErr;
            if (!_rgb.ApplyLightbar(newOn, newPattern, color, color2, newBrightness, out hwErr))
            {
                RefreshUi();
                SetStatus(_barIsTouchpad ? L.F("Touchpad light error: {0}", hwErr) : L.F("Lightbar error: {0}", hwErr), true);
                return;
            }

            _barOn = newOn;
            _barSync = sync;
            _barReapply = true;
            if (!sync)
            {
                _barPattern = newPattern;
                _barColor = color;
                _barColor2 = color2;
                _barBrightness = newBrightness;
            }
            RefreshUi();
            _settings.UpdateLightbarPreferences(_barOn, _barSync, _barPattern, _barColor.ToArgb() & 0xFFFFFF, _barColor2.ToArgb() & 0xFFFFFF, _barBrightness);
            _settings.SetLightbarReapply(true);
            string saveErr;
            if (!_settings.Save(out saveErr))
            {
                SetStatus(_barIsTouchpad ? L.F("Applied to touchpad light, but settings save failed: {0}", saveErr) : L.F("Applied to lightbar, but settings save failed: {0}", saveErr), true);
                return;
            }

            // Matched while the keyboard follows the PC: the next live sample sends the lightbar what the keyboard shows.
            if (_barSync && _onChanged != null) _onChanged();

            if (_barSync)
                SetStatus(_barIsTouchpad ? L.T("Touchpad light matched to keyboard.") : L.T("Lightbar matched to keyboard."), false);
            else if (!_barOn)
                SetStatus(_barIsTouchpad ? L.T("Touchpad light turned OFF.") : L.T("Lightbar turned OFF."), false);
            else if (_barPattern == LightbarPattern.Gradient)
                SetStatus(L.F("Lightbar set to gradient ({0}% brightness).", _barBrightness), false);
            else if (_barPattern == LightbarPattern.Rainbow)
                SetStatus(L.F("Lightbar set to rainbow ({0}% brightness).", _barBrightness), false);
            else
                SetStatus(_barIsTouchpad ? L.F("Touchpad light set to {0}% brightness.", _barBrightness) : L.F("Lightbar set to {0}% brightness.", _barBrightness), false);
        }

        private void RefreshUi()
        {
            bool supported = _rgb != null && _rgb.IsSupported;

            if (_keyMap != null) _keyMap.Invalidate();
            _suppressUi = true;
            try
            {
                bool effects = supported && _rgb.SupportsEffects;
                _btnOff.Enabled = _btnStatic.Enabled = supported;
                _btnBreath.Enabled = _btnCycle.Enabled = effects;
                _btnWave.Enabled = effects && _rgb.SupportsWave;
                _sliderSpeed.Enabled = effects;
                RefreshFollow(supported, effects && _rgb.SupportsLiveEffects);
                _btnCustomColor.Enabled = supported;
                bool effectColours = effects && !_rainbowOnly;
                _btnRainbow.Enabled = _btnAddEffect.Enabled = effectColours;
                for (int i = 0; i < _effectBtns.Length; i++)
                {
                    Button b = _effectBtns[i];
                    bool has = i < _effectColors.Count;
                    b.Visible = has && !_rainbowOnly;
                    b.Enabled = effectColours;
                    if (has) { b.BackColor = _effectColors[i]; b.FlatAppearance.MouseOverBackColor = _effectColors[i]; }
                }
                int fxX = _btnRainbow.Right + S(8);
                _btnAddEffect.Left = fxX + _effectColors.Count * S(30);
                _btnAddEffect.Visible = !_rainbowOnly && _effectColors.Count < _effectBtns.Length;
                _btnRainbow.Visible = !_rainbowOnly;
                _sliderBright.Enabled = supported;
                for (int i = 0; i < _swatchBtns.Length; i++)
                {
                    if (_swatchBtns[i] != null) _swatchBtns[i].Enabled = supported;
                }

                if (!supported)
                {
                    _lblState.Text = L.T("Not detected");
                    _lblState.ForeColor = AccentAmber;
                    RefreshLightbarUi();
                    return;
                }

                bool isOff = _mode == KeyboardRgbMode.Off || _brightness <= 0;
                Color modeAccent = (_color.R < 35 && _color.G < 35 && _color.B < 35) ? AccentBlue : _color;

                StyleButton(_btnOff, isOff, AccentRed);
                StyleButton(_btnStatic, !isOff && _mode == KeyboardRgbMode.Static, modeAccent);
                StyleButton(_btnBreath, !isOff && _mode == KeyboardRgbMode.Breathing, modeAccent);
                StyleButton(_btnCycle, !isOff && _mode == KeyboardRgbMode.Cycle, AccentBlue);
                StyleButton(_btnWave, !isOff && _mode == KeyboardRgbMode.Wave, AccentGreen);
                StyleButton(_btnRainbow, effects && _effectColors.Count == 0, AccentBlue);

                if (!_sliderSpeed.IsDragging && !_speedCommit.Enabled) _sliderSpeed.SetValueSilently(_speed);
                _lblSpeedVal.Text = RangeText(_speed, _speedMax, SpeedFollows());
                _lblSpeedVal.ForeColor = effects ? AccentBlue : TextMuted;

                for (int i = 0; i < _swatchBtns.Length; i++)
                {
                    Button b = _swatchBtns[i];
                    if (b == null) continue;
                    bool same = (b.BackColor.ToArgb() & 0xFFFFFF) == (_color.ToArgb() & 0xFFFFFF);
                    b.FlatAppearance.BorderSize = same ? 2 : 1;
                    b.FlatAppearance.BorderColor = same ? TextPrimary : BorderSubtle;
                }

                Color sliderAccent = (_mode == KeyboardRgbMode.Cycle || _mode == KeyboardRgbMode.Wave) ? AccentBlue : modeAccent;
                if (!_sliderBright.IsDragging)
                {
                    _sliderBright.SetValueSilently(isOff ? 0 : _brightness);
                }
                _sliderBright.SetAccentColor(sliderAccent);
                _lblBrightVal.ForeColor = isOff ? TextMuted : sliderAccent;
                _lblBrightVal.Text = RangeText(isOff ? 0 : _brightness, _brightMax, _brightSrc != KeyboardRgbSensor.None && !isOff);

                _lblState.ForeColor = isOff ? TextMuted : TextPrimary;
                _lblState.Text = isOff ? L.T("Off") : string.Format("{0} • {1}%", ModeName(_mode), _brightness);
                RefreshLightbarUi();
            }
            finally
            {
                _suppressUi = false;
            }
        }

        private void RefreshLightbarUi()
        {
            if (!_hasLightbar || _btnBarOff == null) return;
            bool effOn = _barSync ? (_mode != KeyboardRgbMode.Off && _brightness > 0) : (_barOn && _barBrightness > 0);
            Color effColor = _barSync ? _color : _barColor;
            int effBright = _barSync ? (_mode == KeyboardRgbMode.Off ? 0 : _brightness) : (effOn ? _barBrightness : 0);
            LightbarPattern effPat = (_barMultiColor && !_barSync) ? _barPattern : LightbarPattern.Solid;
            Color accent = effPat == LightbarPattern.Rainbow
                ? AccentBlue
                : ((effColor.R < 35 && effColor.G < 35 && effColor.B < 35) ? AccentBlue : effColor);

            StyleButton(_btnBarOff, _barReapply && !effOn && !_barSync, AccentRed);
            StyleButton(_btnBarStatic, _barReapply && effOn && !_barSync && effPat == LightbarPattern.Solid, accent);
            if (_btnBarGradient != null)
                StyleButton(_btnBarGradient, _barReapply && effOn && !_barSync && effPat == LightbarPattern.Gradient, accent);
            if (_btnBarRainbow != null)
                StyleButton(_btnBarRainbow, _barReapply && effOn && !_barSync && effPat == LightbarPattern.Rainbow, AccentGreen);
            StyleButton(_btnBarSync, _barReapply && _barSync, AccentBlue);

            for (int i = 0; i < _barSwatches.Length; i++)
            {
                Button b = _barSwatches[i];
                if (b == null) continue;
                bool same = _barReapply && !_barSync && effPat != LightbarPattern.Rainbow
                    && (b.BackColor.ToArgb() & 0xFFFFFF) == (_barColor.ToArgb() & 0xFFFFFF);
                b.FlatAppearance.BorderSize = same ? 2 : 1;
                b.FlatAppearance.BorderColor = same ? TextPrimary : BorderSubtle;
            }

            if (_btnBarColor2 != null)
            {
                _btnBarColor2.BackColor = _barColor2;
                _btnBarColor2.FlatAppearance.MouseOverBackColor = _barColor2;
                bool hi = _barReapply && effOn && !_barSync && effPat == LightbarPattern.Gradient;
                _btnBarColor2.FlatAppearance.BorderSize = hi ? 2 : 1;
                _btnBarColor2.FlatAppearance.BorderColor = hi ? TextPrimary : BorderSubtle;
            }

            if (_barPreview != null)
            {
                if (!effOn)
                {
                    _barPreview.Colors = new[] { BgButton.ToArgb() & 0xFFFFFF, BgButton.ToArgb() & 0xFFFFFF };
                }
                else if (effPat == LightbarPattern.Rainbow)
                {
                    _barPreview.Colors = BarRainbowPreview;
                }
                else if (effPat == LightbarPattern.Gradient)
                {
                    _barPreview.Colors = new[] { _barColor.ToArgb() & 0xFFFFFF, _barColor2.ToArgb() & 0xFFFFFF };
                }
                else
                {
                    int rgb = effColor.ToArgb() & 0xFFFFFF;
                    _barPreview.Colors = new[] { rgb, rgb };
                }
                _barPreview.Invalidate();
            }

            if (!_sliderBarBright.IsDragging)
                _sliderBarBright.SetValueSilently(effBright);
            _sliderBarBright.SetAccentColor(accent);
            _lblBarBrightVal.ForeColor = effOn ? accent : TextMuted;
            _lblBarBrightVal.Text = effBright + "%";

            if (!_barReapply)
            {
                _lblBarState.Text = L.T("Not set yet");
                _lblBarState.ForeColor = TextMuted;
            }
            else if (_barSync)
            {
                _lblBarState.Text = effOn ? string.Format("{0} • {1}%", L.T("Synced"), effBright) : L.T("Synced • Off");
                _lblBarState.ForeColor = AccentBlue;
            }
            else if (!effOn)
            {
                _lblBarState.Text = L.T("Off");
                _lblBarState.ForeColor = TextMuted;
            }
            else if (effPat == LightbarPattern.Gradient)
            {
                _lblBarState.Text = string.Format("{0} • {1}%", L.T("Gradient"), effBright);
                _lblBarState.ForeColor = TextPrimary;
            }
            else if (effPat == LightbarPattern.Rainbow)
            {
                _lblBarState.Text = string.Format("{0} • {1}%", L.T("Rainbow"), effBright);
                _lblBarState.ForeColor = TextPrimary;
            }
            else
            {
                _lblBarState.Text = string.Format("{0} • {1}%", L.T("Static"), effBright);
                _lblBarState.ForeColor = TextPrimary;
            }
        }

        /// <summary>Display name of a lighting mode (the English names are the enum names).</summary>
        private static string ModeName(KeyboardRgbMode mode)
        {
            switch (mode)
            {
                case KeyboardRgbMode.Off: return L.T("Off");
                case KeyboardRgbMode.Static: return L.T("Static");
                case KeyboardRgbMode.Breathing: return L.T("Breathing");
                case KeyboardRgbMode.Cycle: return L.T("Cycle");
                case KeyboardRgbMode.Wave: return L.T("Wave");
                default: return mode.ToString();
            }
        }

        // "50%", or "50–80%" while the value follows the PC (the slider is then the idle end, top the full end).
        private static string RangeText(int pct, int top, bool follows)
        {
            return follows && pct != top ? pct + "–" + top + "%" : pct + "%";
        }

        private bool SpeedFollows()
        {
            return _speedSrc != KeyboardRgbSensor.None && KeyboardRgbLive.IsEffectMode(_mode) && _brightness > 0;
        }

        // The FOLLOW THE PC card from the current state (inside RefreshUi, with _suppressUi set).
        private void RefreshFollow(bool supported, bool effects)
        {
            _cmbEffectSrc.SelectedIndex = Math.Max(0, Array.IndexOf(Sources, _effectSrc));
            _cmbBusyMode.SelectedIndex = Math.Max(0, Array.IndexOf(_busyModes, _busyMode));
            _cmbSpeedSrc.SelectedIndex = Math.Max(0, Array.IndexOf(Sources, _speedSrc));
            _cmbBrightSrc.SelectedIndex = Math.Max(0, Array.IndexOf(Sources, _brightSrc));
            _cmbColorSrc.SelectedIndex = Math.Max(0, Array.IndexOf(Sources, _colorSrc));
            _cmbTempLow.SelectedIndex = Math.Max(0, (_tempLow - AppSettings.MinRgbTempC) / TempStepC);
            _cmbTempHigh.SelectedIndex = Math.Max(0, (_tempHigh - AppSettings.MinRgbTempC - AppSettings.MinRgbTempSpanC) / TempStepC);
            // A slider change waiting for its commit (400 ms) stays as moved; the commit reads it.
            bool pending = _followCommit.Enabled;
            if (!_sliderSwitch.IsDragging && !pending) _sliderSwitch.SetValueSilently(_switchPct);
            if (!_sliderSpeedMax.IsDragging && !pending) _sliderSpeedMax.SetValueSilently(_speedMax);
            if (!_sliderBrightMax.IsDragging && !pending) _sliderBrightMax.SetValueSilently(_brightMax);
            _lblSwitchVal.Text = SwitchText(_sliderSwitch.Value);
            _lblSpeedMaxVal.Text = _sliderSpeedMax.Value + "%";
            _lblBrightMaxVal.Text = _sliderBrightMax.Value + "%";

            // The effect and its speed need Mystic Light effects (SteelSeries keyboards show a fixed colour).
            _cmbEffectSrc.Enabled = _cmbBusyMode.Enabled = _sliderSwitch.Enabled = effects;
            _cmbSpeedSrc.Enabled = _sliderSpeedMax.Enabled = effects;
            _cmbBrightSrc.Enabled = _sliderBrightMax.Enabled = supported;
            _cmbColorSrc.Enabled = _gradient.Enabled = _cmbTempLow.Enabled = _cmbTempHigh.Enabled = supported;
            _btnAddFollow.Enabled = _btnPresetNoGreen.Enabled = _btnPresetGreen.Enabled = supported;

            for (int i = 0; i < _followBtns.Length; i++)
            {
                Button b = _followBtns[i];
                bool has = i < _followColors.Count;
                b.Visible = has;
                b.Enabled = supported;
                if (has) { Color c = FromRgb(_followColors[i]); b.BackColor = c; b.FlatAppearance.MouseOverBackColor = c; }
            }
            _btnAddFollow.Left = _followColors.Count * S(30);
            _btnAddFollow.Visible = _followColors.Count < AppSettings.MaxRgbFollowColors;
            StyleButton(_btnPresetNoGreen, SameColors(AppSettings.DefaultRgbFollowColors), AccentBlue);
            StyleButton(_btnPresetGreen, SameColors(GreenFollowColors), AccentBlue);
            _gradient.Colors = _followColors.ToArray();
            _gradient.Invalidate();

            if (LayoutFollowRows()) RelayoutBelowFollow();
        }

        // SteelSeries: effects are not changed on their own, so the effect and its speed cannot follow anything.
        private bool NoEffects()
        {
            return _rgb != null && _rgb.IsSupported && !_rgb.SupportsLiveEffects;
        }

        // The status for a follow setting that does nothing in the current state, or null.
        private string FollowHint()
        {
            if (_rainbowOnly && KeyboardRgbLive.IsEffectMode(_mode) && _brightness > 0
                && (_brightSrc != KeyboardRgbSensor.None || _colorSrc != KeyboardRgbSensor.None))
                return L.T("On this keyboard, brightness and colour follow the PC only with Static.");
            if (_effectSrc != KeyboardRgbSensor.None && !NoEffects() && _busyMode == _mode && _brightness > 0)
                return L.T("The busy effect is the effect already on: pick another one to switch to.");
            return null;
        }

        private bool SameColors(int[] preset)
        {
            if (preset.Length != _followColors.Count) return false;
            for (int i = 0; i < preset.Length; i++)
                if ((preset[i] & 0xFFFFFF) != (_followColors[i] & 0xFFFFFF)) return false;
            return true;
        }

        // While something follows the PC: what the keyboard shows now, in the status line (after a message has been read),
        // and the colour mark on the gradient.
        private void ShowLiveReadout()
        {
            int mode = -1, speed = -1, bright = -1, color = -1;
            string readings = "";
            bool on = _live != null && _live.TryGetShown(out mode, out speed, out bright, out color, out readings);
            double? mark = on && color >= 0 ? _live.ShownColorLevel : null;
            if (_gradient != null && _gradient.Marker != mark) { _gradient.Marker = mark; _gradient.Invalidate(); }
            if (!on) return;
            if (unchecked((uint)(Environment.TickCount - _messageTick)) < 5000u) return;
            var parts = new List<string>();
            if (mode >= 0) parts.Add(ModeName((KeyboardRgbMode)mode));
            if (speed >= 0) parts.Add(L.F("speed {0}%", speed));
            if (bright >= 0) parts.Add(L.F("brightness {0}%", bright));
            string shown = string.Join(", ", parts.ToArray());
            if (readings.Length > 0)
                _lblStatus.Text = shown.Length > 0 ? L.F("Now {0}: {1}", readings, shown) : L.F("Now {0}", readings);
            else
                _lblStatus.Text = L.T("Following the PC: waiting for the first reading...");
            _lblStatus.ForeColor = TextMuted;
        }

        private void SetStatus(string msg, bool warn)
        {
            _messageTick = Environment.TickCount;
            _lblStatus.Text = msg;
            _lblStatus.ForeColor = warn ? AccentAmber : AccentGreen;
        }

        /// <summary>
        /// Clickable picture of the keyboard for per-key colours. Default: a schematic full-size layout that holds every key
        /// code the SteelSeries report carries (KeyboardRgbController.KlcKeyCodes); keys a laptop lacks do nothing.
        /// 16" MSI SteelSeries deck (Stealth A16 AI+ MS-15FL, Raider GE68HX 13V MS-15M2): compact 3-column numpad layout
        /// drawn from SteelSeries GG (issue #4, confirmed on GE68HX hardware #9).
        /// </summary>
        private sealed class KeyMapControl : Control
        {
            private static readonly bool Compact16 = IsCompact16Layout();
            public static readonly float Cols = Compact16 ? 18.25f : 22.5f;
            public const float Rows = 6f;

            private struct Key
            {
                public byte Code; public float X, Y, W, H; public string Label;
                public Key(byte code, float x, float y, float w, float h, string label) { Code = code; X = x; Y = y; W = w; H = h; Label = label; }
            }

            private static readonly Key[] Keys = Compact16 ? BuildCompact16Layout() : BuildLayout();
            private readonly KeyboardRgbForm _owner;
            private Dictionary<byte, int> _before;   // map at mouse-down; non-null while painting
            private bool _erase;

            public KeyMapControl(KeyboardRgbForm owner)
            {
                _owner = owner;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                Cursor = Cursors.Hand;
                TabStop = false;
            }

            /// <summary>Key codes in the picture (each once, all in KlcKeyCodes; the default layout holds every one).</summary>
            public static byte[] LayoutCodes()
            {
                var a = new byte[Keys.Length];
                for (int i = 0; i < a.Length; i++) a[i] = Keys[i].Code;
                return a;
            }

            private static Key[] BuildLayout()
            {
                var k = new List<Key>();
                // Row 0: Esc, F1-F12, PrtSc, ScrLk
                k.Add(new Key(0x29, 0, 0, 1, 1, "Esc"));
                for (int i = 0; i < 12; i++) k.Add(new Key((byte)(0x3A + i), 1 + i, 0, 1, 1, "F" + (i + 1)));
                k.Add(new Key(0x46, 13, 0, 1, 1, "Prt"));
                k.Add(new Key(0x47, 14, 0, 1, 1, "Scr"));
                // Row 1: ` 1..0 - = Backspace
                k.Add(new Key(0x35, 0, 1, 1, 1, "`"));
                string digits = "1234567890";
                for (int i = 0; i < 10; i++) k.Add(new Key((byte)(0x1E + i), 1 + i, 1, 1, 1, digits[i].ToString()));
                k.Add(new Key(0x2D, 11, 1, 1, 1, "-"));
                k.Add(new Key(0x2E, 12, 1, 1, 1, "="));
                k.Add(new Key(0x2A, 13, 1, 2, 1, "Bksp"));
                // Row 2: Tab QWERTYUIOP [ ] \
                k.Add(new Key(0x2B, 0, 2, 1.5f, 1, "Tab"));
                AddLetters(k, "QWERTYUIOP", 1.5f, 2);
                k.Add(new Key(0x2F, 11.5f, 2, 1, 1, "["));
                k.Add(new Key(0x30, 12.5f, 2, 1, 1, "]"));
                k.Add(new Key(0x31, 13.5f, 2, 1.5f, 1, "\\"));
                // Row 3: Caps ASDFGHJKL ; ' Enter
                k.Add(new Key(0x39, 0, 3, 1.75f, 1, "Caps"));
                AddLetters(k, "ASDFGHJKL", 1.75f, 3);
                k.Add(new Key(0x33, 10.75f, 3, 1, 1, ";"));
                k.Add(new Key(0x34, 11.75f, 3, 1, 1, "'"));
                k.Add(new Key(0x28, 12.75f, 3, 2.25f, 1, "Enter"));
                // Row 4: Shift, ISO key, ZXCVBNM , . / Shift
                k.Add(new Key(0xE1, 0, 4, 1.25f, 1, "Shift"));
                k.Add(new Key(0x64, 1.25f, 4, 1, 1, "<>"));
                AddLetters(k, "ZXCVBNM", 2.25f, 4);
                k.Add(new Key(0x36, 9.25f, 4, 1, 1, ","));
                k.Add(new Key(0x37, 10.25f, 4, 1, 1, "."));
                k.Add(new Key(0x38, 11.25f, 4, 1, 1, "/"));
                k.Add(new Key(0xE5, 12.25f, 4, 2.75f, 1, "Shift"));
                // Row 5: Ctrl Fn Win Alt Space Alt Ctrl
                k.Add(new Key(0xE0, 0, 5, 1.25f, 1, "Ctrl"));
                k.Add(new Key(0xF0, 1.25f, 5, 1.25f, 1, "Fn"));
                k.Add(new Key(0xE3, 2.5f, 5, 1.25f, 1, "Win"));
                k.Add(new Key(0xE2, 3.75f, 5, 1.25f, 1, "Alt"));
                k.Add(new Key(0x2C, 5, 5, 7.5f, 1, ""));
                k.Add(new Key(0xE6, 12.5f, 5, 1.25f, 1, "Alt"));
                k.Add(new Key(0xE4, 13.75f, 5, 1.25f, 1, "Ctrl"));
                // Navigation block
                const float nx = 15.25f;
                k.Add(new Key(0x49, nx, 0, 1, 1, "Ins"));
                k.Add(new Key(0x4C, nx + 1, 0, 1, 1, "Del"));
                k.Add(new Key(0x66, nx + 2, 0, 1, 1, "Pwr"));
                k.Add(new Key(0x4B, nx, 1, 1, 1, "PgU"));
                k.Add(new Key(0x4E, nx + 1, 1, 1, 1, "PgD"));
                k.Add(new Key(0x52, nx + 1, 4, 1, 1, "\u2191"));
                k.Add(new Key(0x50, nx, 5, 1, 1, "\u2190"));
                k.Add(new Key(0x51, nx + 1, 5, 1, 1, "\u2193"));
                k.Add(new Key(0x4F, nx + 2, 5, 1, 1, "\u2192"));
                // Number pad
                const float px = 18.5f;
                k.Add(new Key(0x53, px, 0, 1, 1, "Num"));
                k.Add(new Key(0x54, px + 1, 0, 1, 1, "/"));
                k.Add(new Key(0x55, px + 2, 0, 1, 1, "*"));
                k.Add(new Key(0x56, px + 3, 0, 1, 1, "-"));
                k.Add(new Key(0x5F, px, 1, 1, 1, "7"));
                k.Add(new Key(0x60, px + 1, 1, 1, 1, "8"));
                k.Add(new Key(0x61, px + 2, 1, 1, 1, "9"));
                k.Add(new Key(0x57, px + 3, 1, 1, 2, "+"));
                k.Add(new Key(0x5C, px, 2, 1, 1, "4"));
                k.Add(new Key(0x5D, px + 1, 2, 1, 1, "5"));
                k.Add(new Key(0x5E, px + 2, 2, 1, 1, "6"));
                k.Add(new Key(0x59, px, 3, 1, 1, "1"));
                k.Add(new Key(0x5A, px + 1, 3, 1, 1, "2"));
                k.Add(new Key(0x5B, px + 2, 3, 1, 1, "3"));
                k.Add(new Key(0x58, px + 3, 3, 1, 2, "Ent"));
                k.Add(new Key(0x62, px, 4, 2, 1, "0"));
                k.Add(new Key(0x63, px + 2, 4, 1, 1, "."));
                return k.ToArray();
            }

            /// <summary>
            /// Models using MSI's 16" 99-key SteelSeries deck (compact 3-column numpad, Pwr top-right, \| right of AltGr):
            /// Stealth A16 AI+ (BIOS E15FL / MS-15FL) and Raider GE68HX 13V (BIOS E15M2 / MS-15M2).
            /// Read once; any failure falls back to the generic schematic.
            /// </summary>
            private static bool IsCompact16Layout()
            {
                try
                {
                    string bios = MsiUpdates.LocalBiosVersion() ?? "";
                    string model = MsiUpdates.LocalModel() ?? "";
                    return bios.StartsWith("E15FL", StringComparison.OrdinalIgnoreCase)
                        || bios.StartsWith("E15M2", StringComparison.OrdinalIgnoreCase)
                        || model.IndexOf("Stealth A16", StringComparison.OrdinalIgnoreCase) >= 0
                        || model.IndexOf("Raider GE68", StringComparison.OrdinalIgnoreCase) >= 0;
                }
                catch { return false; }
            }

            /// <summary>
            /// MSI 16" 99-key SteelSeries deck (Stealth A16 AI+, Raider GE68HX 13V) as SteelSeries GG draws it:
            /// no ScrLk / PgUp / PgDn; Prt, Ins, Del in the F-row; the ISO key (0x64) sits right of AltGr and Fn right
            /// of the right Ctrl; up arrow at the end of the Shift row; a 3-column number pad (* / Pwr, then + - Num on
            /// top, 0 and Enter two keys wide, right arrow under it).
            /// </summary>
            private static Key[] BuildCompact16Layout()
            {
                var k = new List<Key>();
                // Row 0: 16 narrower keys across the main block
                const float fw = 15f / 16f;
                string[] top = { "Esc", "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12", "Prt", "Ins", "Del" };
                byte[] topCodes = { 0x29, 0x3A, 0x3B, 0x3C, 0x3D, 0x3E, 0x3F, 0x40, 0x41, 0x42, 0x43, 0x44, 0x45, 0x46, 0x49, 0x4C };
                for (int i = 0; i < top.Length; i++) k.Add(new Key(topCodes[i], i * fw, 0, fw, 1, top[i]));
                // Row 1: ` 1..0 - = Backspace
                k.Add(new Key(0x35, 0, 1, 1, 1, "`"));
                string digits = "1234567890";
                for (int i = 0; i < 10; i++) k.Add(new Key((byte)(0x1E + i), 1 + i, 1, 1, 1, digits[i].ToString()));
                k.Add(new Key(0x2D, 11, 1, 1, 1, "-"));
                k.Add(new Key(0x2E, 12, 1, 1, 1, "="));
                k.Add(new Key(0x2A, 13, 1, 2, 1, "Bksp"));
                // Row 2: Tab QWERTYUIOP [ ] \
                k.Add(new Key(0x2B, 0, 2, 1.5f, 1, "Tab"));
                AddLetters(k, "QWERTYUIOP", 1.5f, 2);
                k.Add(new Key(0x2F, 11.5f, 2, 1, 1, "["));
                k.Add(new Key(0x30, 12.5f, 2, 1, 1, "]"));
                k.Add(new Key(0x31, 13.5f, 2, 1.5f, 1, "\\"));
                // Row 3: Caps ASDFGHJKL ; ' Enter
                k.Add(new Key(0x39, 0, 3, 1.75f, 1, "Caps"));
                AddLetters(k, "ASDFGHJKL", 1.75f, 3);
                k.Add(new Key(0x33, 10.75f, 3, 1, 1, ";"));
                k.Add(new Key(0x34, 11.75f, 3, 1, 1, "'"));
                k.Add(new Key(0x28, 12.75f, 3, 2.25f, 1, "Enter"));
                // Row 4: Shift ZXCVBNM , . / Shift Up
                k.Add(new Key(0xE1, 0, 4, 2.25f, 1, "Shift"));
                AddLetters(k, "ZXCVBNM", 2.25f, 4);
                k.Add(new Key(0x36, 9.25f, 4, 1, 1, ","));
                k.Add(new Key(0x37, 10.25f, 4, 1, 1, "."));
                k.Add(new Key(0x38, 11.25f, 4, 1, 1, "/"));
                k.Add(new Key(0xE5, 12.25f, 4, 1.75f, 1, "Shift"));
                k.Add(new Key(0x52, 14, 4, 1, 1, "\u2191"));
                // Row 5: Ctrl Win Alt Space AltGr \| Ctrl Fn, arrows
                k.Add(new Key(0xE0, 0, 5, 1.5f, 1, "Ctrl"));
                k.Add(new Key(0xE3, 1.5f, 5, 1, 1, "Win"));
                k.Add(new Key(0xE2, 2.5f, 5, 1, 1, "Alt"));
                k.Add(new Key(0x2C, 3.5f, 5, 5.5f, 1, ""));
                k.Add(new Key(0xE6, 9, 5, 1, 1, "AltGr"));
                k.Add(new Key(0x64, 10, 5, 1, 1, "\\|"));
                k.Add(new Key(0xE4, 11, 5, 1, 1, "Ctrl"));
                k.Add(new Key(0xF0, 12, 5, 1, 1, "Fn"));
                k.Add(new Key(0x50, 13, 5, 1, 1, "\u2190"));
                k.Add(new Key(0x51, 14, 5, 1, 1, "\u2193"));
                // Number pad: 3 columns; 7 / 4 / 1 / 0 rows share the height of three main rows
                const float px = 15.25f;
                const float nh = 0.75f;
                k.Add(new Key(0x55, px, 0, 1, 1, "*"));
                k.Add(new Key(0x54, px + 1, 0, 1, 1, "/"));
                k.Add(new Key(0x66, px + 2, 0, 1, 1, "Pwr"));
                k.Add(new Key(0x57, px, 1, 1, 1, "+"));
                k.Add(new Key(0x56, px + 1, 1, 1, 1, "-"));
                k.Add(new Key(0x53, px + 2, 1, 1, 1, "Num"));
                k.Add(new Key(0x5F, px, 2, 1, nh, "7"));
                k.Add(new Key(0x60, px + 1, 2, 1, nh, "8"));
                k.Add(new Key(0x61, px + 2, 2, 1, nh, "9"));
                k.Add(new Key(0x5C, px, 2 + nh, 1, nh, "4"));
                k.Add(new Key(0x5D, px + 1, 2 + nh, 1, nh, "5"));
                k.Add(new Key(0x5E, px + 2, 2 + nh, 1, nh, "6"));
                k.Add(new Key(0x59, px, 2 + 2 * nh, 1, nh, "1"));
                k.Add(new Key(0x5A, px + 1, 2 + 2 * nh, 1, nh, "2"));
                k.Add(new Key(0x5B, px + 2, 2 + 2 * nh, 1, nh, "3"));
                k.Add(new Key(0x62, px, 2 + 3 * nh, 2, nh, "0"));
                k.Add(new Key(0x63, px + 2, 2 + 3 * nh, 1, nh, "."));
                k.Add(new Key(0x4F, px, 5, 1, 1, "\u2192"));
                k.Add(new Key(0x58, px + 1, 5, 2, 1, "Ent"));
                return k.ToArray();
            }

            private static void AddLetters(List<Key> k, string letters, float x, float y)
            {
                // HID usage: A = 0x04 ... Z = 0x1D
                for (int i = 0; i < letters.Length; i++)
                    k.Add(new Key((byte)(0x04 + (letters[i] - 'A')), x + i, y, 1, 1, letters[i].ToString()));
            }

            private RectangleF KeyRect(Key key)
            {
                float u = Width / Cols, v = Height / Rows;
                return new RectangleF(key.X * u + 1.5f, key.Y * v + 1.5f, key.W * u - 3f, key.H * v - 3f);
            }

            private int HitTest(Point p)
            {
                for (int i = 0; i < Keys.Length; i++)
                    if (KeyRect(Keys[i]).Contains(p)) return i;
                return -1;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                bool on = Enabled;
                using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
                using (var penPlain = new Pen(BorderSubtle, 1))
                using (var penOwn = new Pen(TextPrimary, 1.6f))
                {
                    foreach (Key key in Keys)
                    {
                        int over;
                        bool own = _owner._keyColors.TryGetValue(key.Code, out over);
                        Color c = own ? Color.FromArgb((over >> 16) & 0xFF, (over >> 8) & 0xFF, over & 0xFF) : _owner._color;
                        if (!on) c = BgButton;
                        RectangleF r = KeyRect(key);
                        using (var b = new SolidBrush(c)) g.FillRectangle(b, r);
                        g.DrawRectangle(own && on ? penOwn : penPlain, r.X, r.Y, r.Width, r.Height);
                        if (key.Label.Length == 0) continue;
                        bool light = (c.R * 299 + c.G * 587 + c.B * 114) > 140000;
                        using (var tb = new SolidBrush(!on ? TextMuted : (light ? BgWindow : TextPrimary)))
                            g.DrawString(key.Label, UiFonts.Regular80, tb, r, fmt);
                    }
                }
            }

            private void PaintAt(Point p)
            {
                int i = HitTest(p);
                if (i < 0) return;
                byte code = Keys[i].Code;
                Color paint = _owner._paintColor;
                int want = paint.ToArgb() & 0xFFFFFF;
                int have;
                bool has = _owner._keyColors.TryGetValue(code, out have);
                if (_erase) { if (!has) return; _owner._keyColors.Remove(code); }
                else { if (has && have == want) return; _owner._keyColors[code] = want; }
                Invalidate();
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left && e.Button != MouseButtons.Right) return;
                if (_before != null) return;
                _before = new Dictionary<byte, int>(_owner._keyColors);
                _erase = e.Button == MouseButtons.Right;
                PaintAt(e.Location);
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (_before == null) return;
                // The stroke's button is no longer held (released where we didn't see it): end the stroke, don't paint.
                if ((e.Button & (_erase ? MouseButtons.Right : MouseButtons.Left)) == 0) { EndStroke(); return; }
                PaintAt(e.Location);
            }

            // Capture lost mid-stroke (Alt+Tab, Win key, a pop-up): OnMouseUp never comes, so finish the stroke here.
            protected override void OnMouseCaptureChanged(EventArgs e)
            {
                base.OnMouseCaptureChanged(e);
                if (!Capture) EndStroke();
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                EndStroke();
            }

            private void EndStroke()
            {
                if (_before == null) return;
                Dictionary<byte, int> before = _before;
                _before = null;
                // One write to the keyboard per stroke, and only when something changed.
                bool changed = before.Count != _owner._keyColors.Count;
                if (!changed)
                    foreach (KeyValuePair<byte, int> kv in _owner._keyColors)
                    {
                        int old;
                        if (!before.TryGetValue(kv.Key, out old) || old != kv.Value) { changed = true; break; }
                    }
                if (changed) _owner.CommitKeyColors(before);
            }
        }

        /// <summary>The follow colours as a bar, idle on the left, with a mark where the keyboard is now.</summary>
        private sealed class GradientBar : Control
        {
            private readonly Color _border, _mark, _bg;
            public int[] Colors = new int[0];
            public double? Marker;

            public GradientBar(Color border, Color mark, Color bg)
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                _border = border;
                _mark = mark;
                _bg = bg;
                BackColor = bg;
            }

            protected override void OnEnabledChanged(EventArgs e)
            {
                base.OnEnabledChanged(e);
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.Clear(_bg);
                int w = Width, h = Height;
                if (w < 4 || h < 4) return;
                int barTop = 0, barH = h - 4;   // the mark's tick hangs below the bar
                for (int px = 1; px < w - 1; px++)
                {
                    Color c = KeyboardRgbLive.ColorAt((px - 1) / (double)Math.Max(1, w - 3), Colors);
                    if (!Enabled) c = Color.FromArgb((c.R + _bg.R * 2) / 3, (c.G + _bg.G * 2) / 3, (c.B + _bg.B * 2) / 3);
                    using (var pen = new Pen(c)) g.DrawLine(pen, px, barTop + 1, px, barTop + barH - 1);
                }
                using (var pen = new Pen(_border)) g.DrawRectangle(pen, 0, barTop, w - 1, barH);
                if (Marker.HasValue && Enabled)
                {
                    int mx = 1 + (int)Math.Round(Math.Max(0.0, Math.Min(1.0, Marker.Value)) * (w - 3));
                    using (var pen = new Pen(_mark, 2)) g.DrawLine(pen, mx, barTop, mx, h);
                }
            }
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

        private void StyleButton(Button btn, bool active, Color activeColor)
        {
            btn.BackColor = active ? activeColor : BgButton;
            btn.FlatAppearance.MouseOverBackColor = active ? activeColor : BgButtonHover;
            btn.FlatAppearance.BorderColor = active ? activeColor : BorderSubtle;
            if (!btn.Enabled)
            {
                btn.ForeColor = TextMuted;
            }
            else if (active && (activeColor.R * 299 + activeColor.G * 587 + activeColor.B * 114) > 155000)
            {
                btn.ForeColor = BgWindow;
            }
            else
            {
                btn.ForeColor = TextPrimary;
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using MHelper.Hardware;

namespace MHelper
{
    public sealed class KeyboardRgbForm : Form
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
        private readonly float _dpi;

        private Button _btnOff;
        private Button _btnStatic;
        private Button _btnBreath;
        private Button _btnCycle;
        private Button _btnWave;

        private Button _btnSpdSlow;
        private Button _btnSpdMed;
        private Button _btnSpdFast;

        private readonly ColorSwatchButton[] _swatchBtns = new ColorSwatchButton[8];
        private Button _btnCustomColor;
        private Label _lblState;
        private Label _lblBrightVal;
        private ModernSlider _sliderBright;
        private Label _lblStatus;

        private KeyboardRgbMode _mode;
        private Color _color;
        private int _brightness;
        private KeyboardRgbSpeed _speed;
        private bool _suppressUi;

        private int S(int px) { return (int)Math.Round(px * _dpi); }

        public KeyboardRgbForm(KeyboardRgbController rgb, AppSettings settings, Action onChanged)
        {
            _rgb = rgb;
            _settings = settings;
            _onChanged = onChanged;

            KeyboardRgbSettings init = _settings.GetRgbSettings();
            _mode = init.Mode;
            _color = Color.FromArgb((init.ColorRgb >> 16) & 0xFF, (init.ColorRgb >> 8) & 0xFF, init.ColorRgb & 0xFF);
            _brightness = init.BrightnessPct;
            _speed = init.Speed;

            AutoScaleMode = AutoScaleMode.None;
            _dpi = UiDpi.GetScale(this);

            Text = "M-Helper — Keyboard RGB";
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
            ClientSize = new Size(S(444), S(350));

            BuildUi();
            RefreshUi();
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

        private void BuildUi()
        {
            int pad = S(14);
            int cpad = S(12);
            int w = ClientSize.Width - pad * 2;
            bool supported = _rgb != null && _rgb.IsSupported;

            // --- CUSTOM DRAGGABLE DARK HEADER ---
            var hdr = new Panel { Location = new Point(1, 1), Size = new Size(ClientSize.Width - 2, S(42)), BackColor = BgWindow };
            var lblHdr = new Label
            {
                Text = "Keyboard RGB",
                Font = UiFonts.SubWindowTitle,
                ForeColor = TextPrimary,
                Location = new Point(pad - 1, S(10)),
                AutoSize = true,
                UseMnemonic = false
            };
            var btnClose = new PillButton
            {
                Text = "✕",
                CornerRadius = 8,
                InactiveFill = BgWindow,
                HoverFill = BgButtonHover,
                ForeColor = TextMuted,
                Size = new Size(S(28), S(26)),
                Location = new Point(hdr.Width - pad - S(28), S(8)),
                Font = UiFonts.Semibold85
            };
            int subX = lblHdr.Left + lblHdr.PreferredWidth + S(12);
            var lblHdrSub = new Label
            {
                Text = supported ? _rgb.DeviceName : "No MSI MysticLight USB keyboard detected",
                Font = UiFonts.Regular80,
                ForeColor = supported ? TextMuted : AccentAmber,
                Location = new Point(subX, S(14)),
                Size = new Size(Math.Max(S(60), btnClose.Left - S(8) - subX), S(17)),
                AutoEllipsis = true,
                UseMnemonic = false
            };
            btnClose.Click += delegate { Close(); };

            hdr.MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            lblHdr.MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            lblHdrSub.MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            hdr.Controls.AddRange(new Control[] { lblHdr, lblHdrSub, btnClose });
            Controls.Add(hdr);

            int y = hdr.Bottom + S(4);

            // --- CARD 1: EFFECT MODE & SPEED ---
            var cardMode = CreateCard(pad, y, w, S(114), "EFFECT MODE & SPEED");
            int gap5 = S(5);
            int bw5 = (w - cpad * 2 - gap5 * 4) / 5;
            _btnOff = CreateButton("Off", cpad, S(31), bw5, S(28));
            _btnStatic = CreateButton("Static", cpad + (bw5 + gap5), S(31), bw5, S(28));
            _btnBreath = CreateButton("Breath", cpad + (bw5 + gap5) * 2, S(31), bw5, S(28));
            _btnCycle = CreateButton("Cycle", cpad + (bw5 + gap5) * 3, S(31), bw5, S(28));
            int waveX = cpad + (bw5 + gap5) * 4;
            _btnWave = CreateButton("Wave", waveX, S(31), w - cpad - waveX, S(28));

            _btnOff.Click += delegate { ApplyState(KeyboardRgbMode.Off, _color, _brightness, _speed); };
            _btnStatic.Click += delegate { ApplyState(KeyboardRgbMode.Static, _color, _brightness > 0 ? _brightness : 100, _speed); };
            _btnBreath.Click += delegate { ApplyState(KeyboardRgbMode.Breathing, _color, _brightness > 0 ? _brightness : 100, _speed); };
            _btnCycle.Click += delegate { ApplyState(KeyboardRgbMode.Cycle, _color, _brightness > 0 ? _brightness : 100, _speed); };
            _btnWave.Click += delegate { ApplyState(KeyboardRgbMode.Wave, _color, _brightness > 0 ? _brightness : 100, _speed); };

            var lblSpd = new Label
            {
                Text = "Speed:",
                ForeColor = TextMuted,
                Font = UiFonts.Regular83,
                Location = new Point(cpad, S(74)),
                AutoSize = true,
                UseMnemonic = false
            };
            int spdX = cpad + S(60);
            int gap3 = S(6);
            int bw3 = (w - cpad - spdX - gap3 * 2) / 3;
            _btnSpdSlow = CreateButton("Slow", spdX, S(70), bw3, S(26));
            _btnSpdMed = CreateButton("Medium", spdX + bw3 + gap3, S(70), bw3, S(26));
            int fastX = spdX + (bw3 + gap3) * 2;
            _btnSpdFast = CreateButton("Fast", fastX, S(70), w - cpad - fastX, S(26));

            _btnSpdSlow.Click += delegate { ApplySpeed(KeyboardRgbSpeed.Slow); };
            _btnSpdMed.Click += delegate { ApplySpeed(KeyboardRgbSpeed.Medium); };
            _btnSpdFast.Click += delegate { ApplySpeed(KeyboardRgbSpeed.Fast); };

            cardMode.Controls.AddRange(new Control[]
            {
                _btnOff, _btnStatic, _btnBreath, _btnCycle, _btnWave,
                lblSpd, _btnSpdSlow, _btnSpdMed, _btnSpdFast
            });
            Controls.Add(cardMode);
            y += cardMode.Height + S(10);

            // --- CARD 2: COLOR & BRIGHTNESS ---
            var cardColor = CreateCard(pad, y, w, S(138), "COLOR & BRIGHTNESS");
            _lblState = new Label
            {
                Text = "Static • 100%",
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
                var swBtn = new ColorSwatchButton
                {
                    SwatchColor = sw,
                    BackColor = BgCard,
                    Location = new Point(cpad + i * S(32), S(33)),
                    Size = new Size(S(26), S(26))
                };
                swBtn.Click += delegate
                {
                    KeyboardRgbMode nextMode = _mode == KeyboardRgbMode.Breathing ? KeyboardRgbMode.Breathing : KeyboardRgbMode.Static;
                    ApplyState(nextMode, sw, _brightness > 0 ? _brightness : 100, _speed);
                };
                _swatchBtns[i] = swBtn;
                colorControls.Add(swBtn);
            }

            int pickX = cpad + PresetColors.Length * S(32) + S(6);
            _btnCustomColor = CreateButton("Custom Color...", pickX, S(33), w - cpad - pickX, S(26));
            _btnCustomColor.Click += delegate { PickCustomColor(); };
            colorControls.Add(_btnCustomColor);

            var lblBright = new Label
            {
                Text = "Brightness",
                ForeColor = TextMuted,
                Font = UiFonts.Regular85,
                Location = new Point(cpad, S(74)),
                AutoSize = true,
                UseMnemonic = false
            };
            _lblBrightVal = new Label
            {
                Text = "100%",
                ForeColor = AccentRed,
                Font = UiFonts.Semibold90,
                TextAlign = ContentAlignment.TopRight,
                Location = new Point(w - S(76), S(74)),
                Size = new Size(S(64), S(18)),
                UseMnemonic = false
            };

            _sliderBright = new ModernSlider(0, 100, 100, 10, AccentRed)
            {
                BackColor = BgCard,
                Location = new Point(cpad - S(4), S(97)),
                Size = new Size(w - (cpad - S(4)) * 2, S(26))
            };
            _sliderBright.ValueChanged += delegate
            {
                if (_suppressUi) return;
                int v = _sliderBright.Value;
                _lblBrightVal.Text = v + "%";
                _lblState.Text = v <= 0
                    ? "Off (0%)"
                    : string.Format("{0} • {1}%", _mode == KeyboardRgbMode.Off ? KeyboardRgbMode.Static : _mode, v);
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

            _lblStatus = new Label
            {
                Text = supported
                    ? "Saves to keyboard flash automatically (0% background CPU; Fn+F8 also works)."
                    : "Connect an MSI Mystic Light USB keyboard to control lighting.",
                Font = UiFonts.Regular80,
                ForeColor = supported ? TextMuted : AccentAmber,
                Location = new Point(pad, y),
                Size = new Size(w, S(28)),
                UseMnemonic = false
            };
            Controls.Add(_lblStatus);
            y += S(34);

            ClientSize = new Size(ClientSize.Width, y);
        }

        private void ApplySpeed(KeyboardRgbSpeed nextSpeed)
        {
            KeyboardRgbMode nextMode = (_mode == KeyboardRgbMode.Off || _mode == KeyboardRgbMode.Static)
                ? KeyboardRgbMode.Breathing
                : _mode;
            ApplyState(nextMode, _color, _brightness > 0 ? _brightness : 100, nextSpeed);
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

        private void ApplyState(KeyboardRgbMode mode, Color color, int brightness, KeyboardRgbSpeed speed)
        {
            _brightness = Math.Max(0, Math.Min(100, brightness));
            _mode = _brightness <= 0 ? KeyboardRgbMode.Off : mode;
            _color = color;
            _speed = speed;
            RefreshUi();

            if (_rgb == null || !_rgb.IsSupported)
            {
                SetStatus("No MysticLight USB keyboard detected.", true);
                return;
            }

            string hwErr;
            bool ok = _rgb.Apply(_mode, _color, _brightness, _speed, true, out hwErr);
            _settings.UpdateRgbPreferences(_mode, _color.ToArgb() & 0xFFFFFF, _brightness, _speed);
            string saveErr;
            bool saved = _settings.Save(out saveErr);

            if (!ok)
            {
                SetStatus("RGB error: " + hwErr, true);
                return;
            }

            if (!saved)
            {
                SetStatus("Applied to keyboard, but settings save failed: " + saveErr, true);
                return;
            }

            SetStatus(
                _mode == KeyboardRgbMode.Off
                    ? "Keyboard lighting turned OFF (saved to flash)."
                    : string.Format("Applied {0} at {1}% brightness (saved to flash).", _mode, _brightness),
                false);

            if (_onChanged != null) _onChanged();
        }

        private void RefreshUi()
        {
            bool supported = _rgb != null && _rgb.IsSupported;

            _suppressUi = true;
            try
            {
                _btnOff.Enabled = _btnStatic.Enabled = _btnBreath.Enabled = _btnCycle.Enabled = _btnWave.Enabled = supported;
                _btnSpdSlow.Enabled = _btnSpdMed.Enabled = _btnSpdFast.Enabled = supported;
                _btnCustomColor.Enabled = supported;
                _sliderBright.Enabled = supported;
                for (int i = 0; i < _swatchBtns.Length; i++)
                {
                    if (_swatchBtns[i] != null) _swatchBtns[i].Enabled = supported;
                }

                if (!supported)
                {
                    _lblState.Text = "Not detected";
                    _lblState.ForeColor = AccentAmber;
                    return;
                }

                bool isOff = _mode == KeyboardRgbMode.Off || _brightness <= 0;
                Color modeAccent = (_color.R < 35 && _color.G < 35 && _color.B < 35) ? AccentBlue : _color;

                StyleButton(_btnOff, isOff, AccentRed);
                StyleButton(_btnStatic, !isOff && _mode == KeyboardRgbMode.Static, modeAccent);
                StyleButton(_btnBreath, !isOff && _mode == KeyboardRgbMode.Breathing, modeAccent);
                StyleButton(_btnCycle, !isOff && _mode == KeyboardRgbMode.Cycle, AccentBlue);
                StyleButton(_btnWave, !isOff && _mode == KeyboardRgbMode.Wave, AccentGreen);

                StyleButton(_btnSpdSlow, _speed == KeyboardRgbSpeed.Slow, AccentBlue);
                StyleButton(_btnSpdMed, _speed == KeyboardRgbSpeed.Medium, AccentBlue);
                StyleButton(_btnSpdFast, _speed == KeyboardRgbSpeed.Fast, AccentBlue);

                for (int i = 0; i < _swatchBtns.Length; i++)
                {
                    ColorSwatchButton b = _swatchBtns[i];
                    if (b == null) continue;
                    bool same = (b.SwatchColor.ToArgb() & 0xFFFFFF) == (_color.ToArgb() & 0xFFFFFF);
                    b.IsSelected = same;
                }

                Color sliderAccent = (_mode == KeyboardRgbMode.Cycle || _mode == KeyboardRgbMode.Wave) ? AccentBlue : modeAccent;
                if (!_sliderBright.IsDragging)
                {
                    _sliderBright.SetValueSilently(isOff ? 0 : _brightness);
                }
                _sliderBright.SetAccentColor(sliderAccent);
                _lblBrightVal.ForeColor = isOff ? TextMuted : sliderAccent;
                _lblBrightVal.Text = (isOff ? 0 : _brightness) + "%";

                _lblState.ForeColor = isOff ? TextMuted : TextPrimary;
                _lblState.Text = isOff ? "Off" : string.Format("{0} • {1}%", _mode, _brightness);
            }
            finally
            {
                _suppressUi = false;
            }
        }

        private void SetStatus(string msg, bool warn)
        {
            _lblStatus.Text = msg;
            _lblStatus.ForeColor = warn ? AccentAmber : AccentGreen;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { Close(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private Panel CreateCard(int x, int y, int w, int h, string heading)
        {
            var p = new RoundedCardPanel(12) { Location = new Point(x, y), Size = new Size(w, h) };
            p.Controls.Add(new Label
            {
                Text = heading,
                Font = UiFonts.CardHeader,
                ForeColor = TextMuted,
                BackColor = BgCard,
                Location = new Point(S(12), S(9)),
                AutoSize = true,
                UseMnemonic = false
            });
            return p;
        }

        private Button CreateButton(string text, int x, int y, int w, int h)
        {
            return new PillButton
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(w, h),
                ForeColor = TextPrimary,
                Font = UiFonts.Semibold84
            };
        }

        private void StyleButton(Button btn, bool active, Color activeColor)
        {
            UiTheme.StylePillButton(btn, active, activeColor);
        }
    }
}

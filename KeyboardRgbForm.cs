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
        private readonly float _dpi;

        private Button _btnOff;
        private Button _btnStatic;
        private Button _btnBreath;
        private Button _btnCycle;
        private Button _btnWave;

        private Button _btnSpdSlow;
        private Button _btnSpdMed;
        private Button _btnSpdFast;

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
        private KeyboardRgbSpeed _speed;
        private bool _suppressUi;

        private int S(int px) { return (int)Math.Round(px * _dpi); }

        public KeyboardRgbForm(KeyboardRgbController rgb, AppSettings settings, Action onChanged)
        {
            UiFit.Hook(this);
            _rgb = rgb;
            _settings = settings;
            _onChanged = onChanged;

            KeyboardRgbSettings init = _settings.GetRgbSettings();
            _mode = init.Mode;
            _color = Color.FromArgb((init.ColorRgb >> 16) & 0xFF, (init.ColorRgb >> 8) & 0xFF, init.ColorRgb & 0xFF);
            _brightness = init.BrightnessPct;
            _speed = init.Speed;
            if (init.EffectColors != null)
                foreach (int c in init.EffectColors)
                    _effectColors.Add(Color.FromArgb((c >> 16) & 0xFF, (c >> 8) & 0xFF, c & 0xFF));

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
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
            ClientSize = new Size(S(444), S(350));

            BuildUi();
            RefreshUi();
            FormClosed += delegate { _tips.Dispose(); };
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

            // --- CARD 1: EFFECT MODE & SPEED ---
            var cardMode = CreateCard(pad, y, w, S(114), L.T("EFFECT MODE & SPEED"));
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
            int gap3 = S(6);
            int bw3 = (w - cpad - spdX - gap3 * 2) / 3;
            _btnSpdSlow = CreateButton(L.T("Slow"), spdX, S(70), bw3, S(26));
            _btnSpdMed = CreateButton(L.T("Medium"), spdX + bw3 + gap3, S(70), bw3, S(26));
            int fastX = spdX + (bw3 + gap3) * 2;
            _btnSpdFast = CreateButton(L.T("Fast"), fastX, S(70), w - cpad - fastX, S(26));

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
            var cardColor = CreateCard(pad, y, w, S(180), L.T("COLOR & BRIGHTNESS"));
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
                var swBtn = new Button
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
                Text = L.T("Wave / Cycle"),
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
                var b = new Button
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
                _lblBrightVal.Text = v + "%";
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

            _lblStatus = new Label
            {
                Text = supported
                    ? L.T("Saves to keyboard flash automatically (0% background CPU; Fn+F8 also works).")
                    : L.T("Connect an MSI Mystic Light USB keyboard to control lighting."),
                Font = UiFonts.Regular80,
                ForeColor = supported ? TextMuted : AccentAmber,
                Location = new Point(pad, y),
                Size = new Size(w, S(18)), AutoEllipsis = true,
                UseMnemonic = false
            };
            Controls.Add(_lblStatus);
            y += S(28);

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
            KeyboardRgbMode next = _mode == KeyboardRgbMode.Cycle ? KeyboardRgbMode.Cycle : KeyboardRgbMode.Wave;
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
        private bool ApplyState(KeyboardRgbMode mode, Color color, int brightness, KeyboardRgbSpeed speed)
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
            RefreshUi();
            _settings.UpdateRgbPreferences(_mode, _color.ToArgb() & 0xFFFFFF, _brightness, _speed);
            string saveErr;
            bool saved = _settings.Save(out saveErr);

            if (!saved)
            {
                SetStatus(L.F("Applied to keyboard, but settings save failed: {0}", saveErr), true);
                return true;
            }

            string done;
            if (_mode == KeyboardRgbMode.Off)
                done = L.T("Keyboard lighting turned OFF (saved to flash).");
            else if (_mode != KeyboardRgbMode.Cycle && _mode != KeyboardRgbMode.Wave)
                done = L.F("Applied {0} at {1}% brightness (saved to flash).", ModeName(_mode), _brightness);
            else if (_effectColors.Count == 0)
                done = L.F("Applied {0} (rainbow) at {1}% brightness (saved to flash).", ModeName(_mode), _brightness);
            else if (_effectColors.Count == 1)
                done = L.F("Applied {0} ({1} colour) at {2}% brightness (saved to flash).", ModeName(_mode), _effectColors.Count, _brightness);
            else
                done = L.F("Applied {0} ({1} colours) at {2}% brightness (saved to flash).", ModeName(_mode), _effectColors.Count, _brightness);
            SetStatus(done, false);

            if (_onChanged != null) _onChanged();
            return true;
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
                _btnRainbow.Enabled = _btnAddEffect.Enabled = supported;
                for (int i = 0; i < _effectBtns.Length; i++)
                {
                    Button b = _effectBtns[i];
                    bool has = i < _effectColors.Count;
                    b.Visible = has;
                    b.Enabled = supported;
                    if (has) { b.BackColor = _effectColors[i]; b.FlatAppearance.MouseOverBackColor = _effectColors[i]; }
                }
                int fxX = _btnRainbow.Right + S(8);
                _btnAddEffect.Left = fxX + _effectColors.Count * S(30);
                _btnAddEffect.Visible = _effectColors.Count < _effectBtns.Length;
                _sliderBright.Enabled = supported;
                for (int i = 0; i < _swatchBtns.Length; i++)
                {
                    if (_swatchBtns[i] != null) _swatchBtns[i].Enabled = supported;
                }

                if (!supported)
                {
                    _lblState.Text = L.T("Not detected");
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
                StyleButton(_btnRainbow, _effectColors.Count == 0, AccentBlue);

                StyleButton(_btnSpdSlow, _speed == KeyboardRgbSpeed.Slow, AccentBlue);
                StyleButton(_btnSpdMed, _speed == KeyboardRgbSpeed.Medium, AccentBlue);
                StyleButton(_btnSpdFast, _speed == KeyboardRgbSpeed.Fast, AccentBlue);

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
                _lblBrightVal.Text = (isOff ? 0 : _brightness) + "%";

                _lblState.ForeColor = isOff ? TextMuted : TextPrimary;
                _lblState.Text = isOff ? L.T("Off") : string.Format("{0} • {1}%", ModeName(_mode), _brightness);
            }
            finally
            {
                _suppressUi = false;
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

        private void SetStatus(string msg, bool warn)
        {
            _lblStatus.Text = msg;
            _lblStatus.ForeColor = warn ? AccentAmber : AccentGreen;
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

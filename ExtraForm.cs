using System;
using System.Drawing;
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
        private Label _lblMsiSvc;
        private Button _btnStopSvc;
        private Button _btnStartSvc;
        private Label _lblStatus;
        private bool _loading;
        private bool _busyServices;
        private int _refreshInFlight;

        private int S(int px) { return (int)Math.Round(px * _dpi); }

        public ExtraForm(MsiAcpi acpi, AppSettings settings)
        {
            _acpi = acpi;
            _settings = settings;
            _cats = settings.GetCategories();

            AutoScaleMode = AutoScaleMode.None;
            _dpi = UiDpi.GetScale(this);

            Text = "M-Helper — Extra Settings";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            BackColor = BgWindow;
            ForeColor = TextPrimary;
            Font = UiFonts.DialogBody;
            DoubleBuffered = true;
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape && !_busyServices) Close(); };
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
                Text = "Extra Settings",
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
                var cardHw = CreateCard(pad, y, w, S(116), "HARDWARE SWITCHES");
                _chkWebcam = new CheckBox
                {
                    Text = "Webcam Hardware Power",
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
                    SetStatus(ok ? ("Webcam hardware switch " + (_chkWebcam.Checked ? "ON." : "OFF.")) : "Failed to toggle webcam switch.", !ok);
                    RefreshStateAsync();
                };

                _chkFnWinSwap = new CheckBox
                {
                    Text = "Swap Fn ↔ Windows Key",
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
                    SetStatus(ok ? ("Fn ↔ Windows key swap " + (_chkFnWinSwap.Checked ? "ON." : "OFF.")) : "Failed to toggle Fn/Win swap.", !ok);
                    RefreshStateAsync();
                };

                var lblKbdNote = new Label
                {
                    Text = "Keyboard RGB is on the main popup (Fn+F8 also works).",
                    Font = UiFonts.Regular80,
                    ForeColor = TextMuted,
                    Location = new Point(cpad, S(89)),
                    Size = new Size(w - cpad * 2, S(18)),
                    UseMnemonic = false
                };

                cardHw.Controls.AddRange(new Control[] { _chkWebcam, _chkFnWinSwap, lblKbdNote });
                Controls.Add(cardHw);
                y += cardHw.Height + S(10);
            }

            // --- CARD 2: MSI BACKGROUND SERVICES ---
            if (_cats.ShowMsiServices)
            {
                var cardSvc = CreateCard(pad, y, w, S(102), "MSI CENTER BACKGROUND SERVICES");
                _lblMsiSvc = new Label
                {
                    Text = "Checking MSI services...",
                    ForeColor = TextMuted,
                    Font = UiFonts.Regular85,
                    Location = new Point(cpad, S(30)),
                    Size = new Size(w - cpad * 2, S(18)),
                    UseMnemonic = false
                };
                int bw2 = (w - cpad * 2 - S(8)) / 2;
                _btnStopSvc = CreateButton("Stop & Disable MSI", cpad, S(56), bw2, S(30));
                _btnStopSvc.BackColor = AccentRed;
                _btnStopSvc.FlatAppearance.BorderColor = AccentRed;
                _btnStopSvc.Click += delegate { RunServiceAction(true); };

                _btnStartSvc = CreateButton("Restore MSI Services", cpad + bw2 + S(8), S(56), bw2, S(30));
                _btnStartSvc.Click += delegate { RunServiceAction(false); };

                cardSvc.Controls.AddRange(new Control[] { _lblMsiSvc, _btnStopSvc, _btnStartSvc });
                Controls.Add(cardSvc);
                y += cardSvc.Height + S(10);
            }

            _lblStatus = new Label
            {
                Text = "",
                ForeColor = TextMuted,
                Font = UiFonts.Regular82,
                Location = new Point(pad, y),
                Size = new Size(w, S(20)),
                UseMnemonic = false
            };
            Controls.Add(_lblStatus);
            y += S(28);

            ClientSize = new Size(ClientSize.Width, y);
        }

        private void RunServiceAction(bool stopAndDisable)
        {
            if (_busyServices || _btnStopSvc == null) return;
            _busyServices = true;
            _btnStopSvc.Enabled = _btnStartSvc.Enabled = false;
            SetStatus(stopAndDisable ? "Stopping & disabling MSI services..." : "Restoring MSI services...", false);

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
                            SetStatus((stopAndDisable ? "Stopped & disabled " : "Restored ") + count + " MSI service(s).", false);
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
            if (Interlocked.CompareExchange(ref _refreshInFlight, 1, 0) != 0) return;

            ThreadPool.QueueUserWorkItem(delegate
            {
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
                                if (IsDisposed) return;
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
                                        _chkWebcam.Enabled = canEdit;
                                        _chkFnWinSwap.Enabled = canEdit;
                                    }

                                    if (_cats.ShowMsiServices && _lblMsiSvc != null)
                                    {
                                        if (installed == 0)
                                        {
                                            _lblMsiSvc.Text = "No MSI Center services installed (clean!).";
                                            _lblMsiSvc.ForeColor = AccentGreen;
                                        }
                                        else
                                        {
                                            _lblMsiSvc.Text = string.Format("MSI Services running: {0} / {1} installed", running, installed);
                                            _lblMsiSvc.ForeColor = running > 0 ? AccentAmber : AccentGreen;
                                        }
                                    }
                                }
                                finally
                                {
                                    _loading = false;
                                }
                            }));
                        }
                        catch { }
                    }
                }
                finally
                {
                    Interlocked.Exchange(ref _refreshInFlight, 0);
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

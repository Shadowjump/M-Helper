using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace MHelper
{
    // Sub-window: newest BIOS and drivers MSI lists for this laptop. Only reads MSI's website;
    // downloads open in the default browser, nothing is downloaded or installed here.
    public sealed class UpdatesForm : Form
    {
        private static readonly Color BgWindow = Color.FromArgb(24, 26, 31);
        private static readonly Color BgCard = Color.FromArgb(34, 38, 46);
        private static readonly Color BgButton = Color.FromArgb(46, 51, 62);
        private static readonly Color BgButtonHover = Color.FromArgb(58, 64, 78);
        private static readonly Color BgRowHover = Color.FromArgb(44, 49, 60);
        private static readonly Color BorderSubtle = Color.FromArgb(56, 62, 74);
        private static readonly Color TextPrimary = Color.FromArgb(242, 244, 248);
        private static readonly Color TextMuted = Color.FromArgb(156, 163, 175);
        private static readonly Color AccentBlue = Color.FromArgb(59, 130, 246);
        private static readonly Color AccentGreen = Color.FromArgb(16, 185, 129);
        private static readonly Color AccentAmber = Color.FromArgb(245, 158, 11);

        private const int MaxVisibleRows = 8;

        private readonly float _dpi;
        private Panel _hdr;
        private Panel _cardBios;
        private Panel _cardDrivers;
        private Panel _scroll;
        private Label _lblModel;
        private Label _lblInstalled;
        private Label _lblLatest;
        private Label _lblVerdict;
        private Label _lblDriverNote;
        private Button _btnDownload;
        private Button _btnSupport;
        private Button _btnRecheck;
        private Label _lblStatus;
        private string _supportUrl = "";
        private string _biosUrl = "";
        private bool _busy;

        private int S(int px) { return (int)Math.Round(px * _dpi); }

        public UpdatesForm()
        {
            UiFit.Hook(this);
            AutoScaleMode = AutoScaleMode.None;
            _dpi = UiDpi.GetScale(this);

            Text = L.T("M-Helper — BIOS & driver updates");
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
            ClientSize = new Size(S(520), S(400));

            BuildUi();
            Shown += delegate { StartCheck(); };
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

            _hdr = new Panel { Location = new Point(1, 1), Size = new Size(ClientSize.Width - 2, S(40)), BackColor = BgWindow };
            var lblHdr = new Label
            {
                Text = L.T("BIOS & driver updates"),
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
                Location = new Point(_hdr.Width - pad - S(26), S(7)),
                Cursor = Cursors.Hand,
                TabStop = false,
                UseMnemonic = false
            };
            btnClose.FlatAppearance.BorderSize = 0;
            btnClose.FlatAppearance.MouseOverBackColor = BgCard;
            btnClose.Click += delegate { Close(); };
            _hdr.MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            lblHdr.MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            _hdr.Controls.AddRange(new Control[] { lblHdr, btnClose });
            Controls.Add(_hdr);

            int y = _hdr.Bottom + S(4);
            int lw = w - cpad * 2;

            // --- CARD 1: BIOS ---
            _cardBios = CreateCard(pad, y, w, S(166), "BIOS");
            _lblModel = MakeLabel(L.T("Laptop: ..."), UiFonts.Semibold85, TextPrimary, cpad, S(30), lw);
            _lblInstalled = MakeLabel(L.T("Installed BIOS: ..."), UiFonts.Regular85, TextPrimary, cpad, S(52), lw);
            _lblLatest = MakeLabel(L.T("Latest BIOS: checking..."), UiFonts.Regular85, TextPrimary, cpad, S(74), lw);
            _lblVerdict = MakeLabel(L.T("Checking..."), UiFonts.Semibold85, TextMuted, cpad, S(98), lw);
            _btnDownload = CreateButton(L.T("Download BIOS"), cpad, S(124), S(130), S(30));
            _btnDownload.Enabled = false;
            _btnDownload.Click += delegate { OpenUrl(_biosUrl); };
            _btnSupport = CreateButton(L.T("Open MSI support page"), cpad + S(138), S(124), S(180), S(30));
            _btnSupport.Enabled = false;
            _btnSupport.Click += delegate { OpenUrl(_supportUrl); };
            _cardBios.Controls.AddRange(new Control[] { _lblModel, _lblInstalled, _lblLatest, _lblVerdict, _btnDownload, _btnSupport });
            Controls.Add(_cardBios);
            y += _cardBios.Height + S(10);

            // --- CARD 2: DRIVERS ---
            _cardDrivers = CreateCard(pad, y, w, S(80), L.T("DRIVERS"));
            _scroll = new Panel { Location = new Point(cpad, S(30)), Size = new Size(lw, S(36)), BackColor = BgCard, AutoScroll = true };
            _lblDriverNote = MakeLabel(L.T("Checking..."), UiFonts.Regular83, TextMuted, cpad, S(30), lw);
            _scroll.Visible = false;
            _cardDrivers.Controls.AddRange(new Control[] { _scroll, _lblDriverNote });
            Controls.Add(_cardDrivers);

            _btnRecheck = CreateButton(L.T("Check again"), pad, 0, S(110), S(30));
            _btnRecheck.Enabled = false;
            _btnRecheck.Click += delegate { StartCheck(); };
            _lblStatus = new Label
            {
                Text = "",
                Font = UiFonts.Regular82,
                ForeColor = TextMuted,
                AutoSize = false,
                Size = new Size(w - S(110) - S(10), S(30)), AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };
            Controls.AddRange(new Control[] { _btnRecheck, _lblStatus });
            Relayout();
        }

        // Stacks the drivers card, the footer row and sets the window height.
        private void Relayout()
        {
            int pad = S(14);
            int fy = _cardDrivers.Bottom + S(10);
            _btnRecheck.Location = new Point(pad, fy);
            _lblStatus.Location = new Point(_btnRecheck.Right + S(10), fy);
            UiScroll.SetHeight(this, fy + S(30) + S(14), null);
            Invalidate();
        }

        private void StartCheck()
        {
            if (_busy) return;
            _busy = true;
            _btnRecheck.Enabled = false;
            _btnDownload.Enabled = false;
            _btnDownload.BackColor = BgButton;   // not blue while there's nothing to download
            _lblVerdict.Text = L.T("Checking...");
            _lblVerdict.ForeColor = TextMuted;
            SetStatus(L.T("Checking MSI's website..."), false);
            ThreadPool.QueueUserWorkItem(delegate
            {
                string err;
                UpdateCheckResult r;
                try { r = MsiUpdates.Check(out err); }
                catch (Exception) { r = new UpdateCheckResult(); err = L.T("The check failed unexpectedly."); }
                if (IsDisposed || !IsHandleCreated) return;
                try { BeginInvoke((Action)delegate { if (!IsDisposed) ShowResult(r, err); }); }
                catch (Exception) { }
            });
        }

        private void ShowResult(UpdateCheckResult r, string err)
        {
            _busy = false;
            _btnRecheck.Enabled = true;
            _supportUrl = r.SupportUrl ?? "";
            _btnSupport.Enabled = _supportUrl.Length > 0;
            _lblModel.Text = L.F("Laptop: {0}", r.Model.Length > 0 ? r.Model : L.T("unknown"));
            _lblInstalled.Text = L.F("Installed BIOS: {0}", r.LocalBios.Length > 0 ? r.LocalBios : L.T("unknown"));

            // BIOS card
            _biosUrl = "";
            if (err != null || r.Bios == null)
            {
                _lblLatest.Text = L.T("Latest BIOS: not available");
                _lblVerdict.Text = L.T("Could not check. Use the MSI support page to look for updates yourself.");
                _lblVerdict.ForeColor = AccentAmber;
                SetStatus(err ?? L.T("No answer from MSI."), true);
            }
            else
            {
                _lblLatest.Text = r.Bios.Release.Length > 0
                    ? L.F("Latest BIOS: {0}  (released {1})", r.Bios.Version, r.Bios.Release)
                    : L.F("Latest BIOS: {0}", r.Bios.Version);
                _biosUrl = r.Bios.Url;
                switch (r.BiosState)
                {
                    case BiosState.UpToDate:
                        _lblVerdict.Text = L.T("Up to date.");
                        _lblVerdict.ForeColor = AccentGreen;
                        break;
                    case BiosState.UpdateAvailable:
                        _lblVerdict.Text = L.T("Update available.");
                        _lblVerdict.ForeColor = AccentAmber;
                        break;
                    case BiosState.LocalNewer:
                        _lblVerdict.Text = L.T("Your BIOS is newer than the one MSI lists.");
                        _lblVerdict.ForeColor = AccentGreen;
                        break;
                    case BiosState.OtherModel:
                        _lblVerdict.Text = L.T("MSI's BIOS is for a different board code, so no comparison was made.");
                        _lblVerdict.ForeColor = AccentAmber;
                        break;
                    default:
                        _lblVerdict.Text = L.T("Could not compare the versions. Check the MSI support page.");
                        _lblVerdict.ForeColor = AccentAmber;
                        break;
                }
                bool update = r.BiosState == BiosState.UpdateAvailable;
                _btnDownload.Enabled = _biosUrl.Length > 0;
                _btnDownload.BackColor = update ? AccentBlue : BgButton;
                SetStatus(L.F("Checked at {0}.", DateTime.Now.ToString("HH:mm")), false);
            }

            BuildDrivers(r, err);
            Relayout();
        }

        private void BuildDrivers(UpdateCheckResult r, string err)
        {
            int cpad = S(12);
            int lw = _cardDrivers.Width - cpad * 2;
            for (int i = _scroll.Controls.Count - 1; i >= 0; i--)
            {
                Control c = _scroll.Controls[i];
                _scroll.Controls.RemoveAt(i);
                c.Dispose();
            }

            for (int i = _cardDrivers.Controls.Count - 1; i >= 0; i--)   // the last check's note goes in every case
                if (_cardDrivers.Controls[i].Tag as string == "hint") { Control o = _cardDrivers.Controls[i]; _cardDrivers.Controls.RemoveAt(i); o.Dispose(); }

            if (err != null || r.Drivers.Count == 0)
            {
                _scroll.Visible = false;
                _lblDriverNote.Visible = true;
                _lblDriverNote.Text = err != null ? L.T("Driver list not available.")
                    : (r.DriversError ?? L.T("MSI lists no drivers for this model."));
                _cardDrivers.Height = S(30) + S(30);
                return;
            }

            int rowH = S(38);
            int shown = Math.Min(r.Drivers.Count, MaxVisibleRows);
            bool scrolls = r.Drivers.Count > MaxVisibleRows;
            int rowW = lw - (scrolls ? SystemInformation.VerticalScrollBarWidth : 0);
            _scroll.SuspendLayout();
            _scroll.Size = new Size(lw, rowH * shown);
            int y = 0;
            foreach (MsiDownload d in r.Drivers)
            {
                _scroll.Controls.Add(MakeDriverRow(d, y, rowW, rowH));
                y += rowH;
            }
            _scroll.ResumeLayout(true);
            _scroll.AutoScrollPosition = new Point(0, 0);
            _scroll.Visible = true;
            _lblDriverNote.Visible = false;
            _lblDriverNote.Text = "";

            string hint = L.T("Click a driver to open its download in your browser. Dates are MSI's release dates.");
            var note = new Label
            {
                Text = hint,
                Font = UiFonts.Regular80,
                ForeColor = TextMuted,
                Location = new Point(cpad, _scroll.Bottom + S(6)),
                // one line in English; a longer translation gets the lines it needs
                Size = new Size(lw, Math.Max(S(18), TextRenderer.MeasureText(hint, UiFonts.Regular80, new Size(lw, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + S(2))),
                UseMnemonic = false
            };
            // keep only one hint label
            for (int i = _cardDrivers.Controls.Count - 1; i >= 0; i--)
                if (_cardDrivers.Controls[i].Tag as string == "hint") { Control o = _cardDrivers.Controls[i]; _cardDrivers.Controls.RemoveAt(i); o.Dispose(); }
            note.Tag = "hint";
            _cardDrivers.Controls.Add(note);
            _cardDrivers.Height = note.Bottom + S(10);
        }

        private Control MakeDriverRow(MsiDownload d, int y, int w, int h)
        {
            string url = d.Url;
            var row = new Panel { Location = new Point(0, y), Size = new Size(w, h), BackColor = BgCard, Cursor = Cursors.Hand };
            var title = new Label
            {
                Text = d.Title,
                Font = UiFonts.Regular85,
                ForeColor = TextPrimary,
                Location = new Point(S(4), S(3)),
                Size = new Size(w - S(8), S(18)),
                AutoEllipsis = true,
                UseMnemonic = false,
                Cursor = Cursors.Hand
            };
            string sub = d.Category;
            if (d.Version.Length > 0) sub += "  ·  " + d.Version;
            if (d.Release.Length > 0) sub += "  ·  " + d.Release;
            var detail = new Label
            {
                Text = sub,
                Font = UiFonts.Regular80,
                ForeColor = TextMuted,
                Location = new Point(S(4), S(20)),
                Size = new Size(w - S(8), S(16)),
                AutoEllipsis = true,
                UseMnemonic = false,
                Cursor = Cursors.Hand
            };
            row.Controls.AddRange(new Control[] { title, detail });
            foreach (Control c in new Control[] { row, title, detail })
            {
                c.Click += delegate { OpenUrl(url); };
                c.MouseEnter += delegate { row.BackColor = BgRowHover; title.BackColor = BgRowHover; detail.BackColor = BgRowHover; _scroll.Focus(); };
                c.MouseLeave += delegate
                {
                    if (row.ClientRectangle.Contains(row.PointToClient(Cursor.Position))) return;
                    row.BackColor = BgCard; title.BackColor = BgCard; detail.BackColor = BgCard;
                };
            }
            return row;
        }

        private void OpenUrl(string url)
        {
            if (string.IsNullOrEmpty(url) || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                SetStatus(L.T("No link available."), true);
                return;
            }
            try { Process.Start(url); }
            catch (Exception) { SetStatus(L.T("Could not open the browser."), true); }
        }

        private void SetStatus(string msg, bool warn)
        {
            _lblStatus.Text = msg;
            _lblStatus.ForeColor = warn ? AccentAmber : TextMuted;
        }

        private Label MakeLabel(string text, Font font, Color color, int x, int y, int w)
        {
            return new Label { Text = text, Font = font, ForeColor = color, Location = new Point(x, y), Size = new Size(w, S(20)), AutoEllipsis = true, UseMnemonic = false };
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

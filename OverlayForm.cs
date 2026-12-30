using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using MHelper.Hardware;

namespace MHelper
{
    // Settings window for the two stats overlays (in game / floating desktop), one tab each; the look (font, size,
    // colours) is shared. Every change is saved and applied to the running overlay at once.
    public sealed class OverlayForm : Form
    {
        private static readonly Color BgWindow = Color.FromArgb(24, 26, 31);
        private static readonly Color BgCard = Color.FromArgb(34, 38, 46);
        private static readonly Color BgButton = Color.FromArgb(46, 51, 62);
        private static readonly Color BgButtonHover = Color.FromArgb(58, 64, 78);
        private static readonly Color BorderSubtle = Color.FromArgb(56, 62, 74);
        private static readonly Color TextPrimary = Color.FromArgb(242, 244, 248);
        private static readonly Color TextMuted = Color.FromArgb(156, 163, 175);
        private static readonly Color AccentBlue = Color.FromArgb(59, 130, 246);
        private static readonly Color AccentGreen = Color.FromArgb(16, 185, 129);
        private static readonly Color AccentAmber = Color.FromArgb(245, 158, 11);

        private readonly AppSettings _settings;
        private readonly Action _onChanged;
        private readonly OverlayService _service;
        private readonly float _dpi;
        private bool _loading;
        private bool _recording;
        private Button _btnHotkey;
        private bool _dirty;
        private bool _desk;   // which overlay the window edits

        private CheckBox _chkEnabled, _chkHotkey, _chkPerItem, _chkApi, _chkPin;
        private DragCheckBox[] _chkItem = new DragCheckBox[OvlConfig.ItemCount];
        private Button[] _swItem = new Button[OvlConfig.ItemCount];
        private Button[] _swRow = new Button[OvlConfig.RowCount];
        private Control[] _grip = new Control[OvlConfig.ItemCount];
        private Panel _itemCard;
        private Button _btnResetOrder;
        private int _cellW;
        private Label _lblFpsRow, _lblPosition;
        private Button _btnLeft, _btnRight, _btnHalf, _btnOne, _btnResetPos, _tabGame, _tabDesk;
        private ModernSlider _sliderFont, _sliderOpacity;
        private readonly Button[] _btnFont = new Button[3];
        private PictureBox _preview;
        private OvlPainter _prevPainter;
        private readonly ToolTip _tip = new ToolTip { AutoPopDelay = 15000 };
        private Label _lblFont, _lblOpacity, _lblStatus;

        private int S(int px) { return (int)Math.Round(px * _dpi); }

        /// <summary>onChanged runs after every change (MainForm calls OverlayService.ApplySettings there).</summary>
        public OverlayForm(AppSettings settings, Action onChanged) : this(settings, onChanged, null, false) { }

        /// <summary>Same, but applies the changes to the service directly and can show its status (FPS/hotkey problems).
        /// desk: open on the desktop overlay tab.</summary>
        internal OverlayForm(AppSettings settings, OverlayService service, bool desk) : this(settings, null, service, desk) { }

        private OverlayForm(AppSettings settings, Action onChanged, OverlayService service, bool desk)
        {
            UiFit.Hook(this);
            _settings = settings;
            _onChanged = onChanged;
            _service = service;
            _desk = desk;

            AutoScaleMode = AutoScaleMode.None;
            _dpi = UiDpi.GetScale(this);

            Text = L.T("M-Helper — Overlay");
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            BackColor = BgWindow;
            ForeColor = TextPrimary;
            Font = UiFonts.DialogBody;
            DoubleBuffered = true;
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape && !_recording) Close(); };
            ClientSize = new Size(S(560), S(400));

            BuildUi();
            Shown += delegate { ShowStatus("", false); };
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

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            EndDrag(true);
            if (_recording) { _recording = false; if (_service != null) _service.ApplySettings(); }
            if (_dirty) { string err; _settings.Save(out err); _dirty = false; }
            if (_prevPainter != null) _prevPainter.Dispose();
            base.OnFormClosed(e);
        }

        private void BuildUi()
        {
            OvlConfig cfg = OvlConfig.Read(_settings);
            int pad = S(14);
            int cpad = S(12);
            int w = ClientSize.Width - pad * 2;
            int inner = w - cpad * 2;
            _loading = true;

            var hdr = new Panel { Location = new Point(1, 1), Size = new Size(ClientSize.Width - 2, S(40)), BackColor = BgWindow };
            var lblHdr = new Label
            {
                Text = L.T("Stats overlay"),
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
            btnClose.Click += delegate { Close(); };
            hdr.MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            lblHdr.MouseDown += (s, e) => UiChrome.BeginDragWindow(this, e);
            hdr.Controls.AddRange(new Control[] { lblHdr, btnClose });
            Controls.Add(hdr);

            int y = hdr.Bottom + S(4);

            // --- TABS: which overlay ---
            int tabW = (w - S(8)) / 2;
            _tabGame = CreateButton(L.T("In game"), pad, y, tabW, S(30));
            _tabDesk = CreateButton(L.T("Desktop (floating)"), pad + tabW + S(8), y, w - tabW - S(8), S(30));
            _tabGame.Click += delegate { SetMode(false); };
            _tabDesk.Click += delegate { SetMode(true); };
            Controls.Add(_tabGame);
            Controls.Add(_tabDesk);
            y += S(30) + S(10);

            // --- CARD 1: ON / POSITION (one set of controls, filled per tab by LoadMode) ---
            var c1 = CreateCard(pad, y, w, S(160), L.T("OVERLAY"));
            _chkEnabled = CreateCheck(L.T("Show the stats overlay"), cpad, S(30));
            _chkEnabled.CheckedChanged += delegate { if (!_loading) Change(K("Enabled"), _chkEnabled.Checked, _chkEnabled.Checked ? L.T("Overlay on.") : L.T("Overlay off.")); };
            _chkHotkey = CreateCheck(L.T("Show / hide with a hotkey"), cpad, S(56));
            _chkHotkey.CheckedChanged += delegate { if (!_loading) Change(K("Hotkey"), _chkHotkey.Checked, _chkHotkey.Checked ? L.T("Hotkey on.") : L.T("Hotkey off.")); };
            _btnHotkey = CreateButton("", S(250), S(52), inner - S(250) + cpad, S(28));
            _btnHotkey.Click += delegate { StartRecording(); };
            c1.Controls.AddRange(new Control[] { _chkEnabled, _chkHotkey, _btnHotkey });

            _lblPosition = MutedLabel(L.T("Position"), cpad, S(92));
            c1.Controls.Add(_lblPosition);
            _btnLeft = CreateButton(L.T("Top left"), S(110), S(86), S(100), S(28));
            _btnRight = CreateButton(L.T("Top right"), S(216), S(86), S(100), S(28));
            _btnLeft.Click += delegate { SetPosition(false); };
            _btnRight.Click += delegate { SetPosition(true); };
            // Desktop tab: same row holds the pin and the position reset.
            _chkPin = CreateCheck(L.T("Keep on top of other windows"), cpad, S(92));
            _chkPin.CheckedChanged += delegate { if (!_loading) Change("Desk.Pinned", _chkPin.Checked, _chkPin.Checked ? L.T("Kept on top.") : L.T("Not kept on top.")); };
            int rpW = Math.Max(S(120), TextRenderer.MeasureText(L.T("Reset position"), UiFonts.Semibold84).Width + S(20));
            _btnResetPos = CreateButton(L.T("Reset position"), inner + cpad - rpW, S(86), rpW, S(28));
            _btnResetPos.Click += delegate
            {
                if (_service != null) _service.ResetDeskPosition();
                else { _settings.SetExtra("Desk.X", null); _settings.SetExtra("Desk.Y", null); string se; _settings.Save(out se); }
                ShowStatus(L.T("Moved back to the top-right corner."), false);
            };
            c1.Controls.AddRange(new Control[] { _chkPin, _btnResetPos });
            c1.Controls.Add(MutedLabel(L.T("Update every"), cpad, S(126)));
            _btnHalf = CreateButton("0.5 s", S(110), S(120), S(100), S(28));
            _btnOne = CreateButton("1 s", S(216), S(120), S(100), S(28));
            _btnHalf.Click += delegate { SetInterval(500); };
            _btnOne.Click += delegate { SetInterval(1000); };
            c1.Controls.AddRange(new Control[] { _btnLeft, _btnRight, _btnHalf, _btnOne });
            Controls.Add(c1);
            y += c1.Height + S(10);

            // --- CARD 2: LOOK ---
            var c2 = CreateCard(pad, y, w, S(262), L.T("LOOK"));
            c2.Controls.Add(MutedLabel(L.T("Font"), cpad, S(38)));
            for (int i = 0; i < _btnFont.Length; i++)
            {
                int fi = i;
                _btnFont[i] = CreateButton(OvlFonts.Titles[i], S(110) + i * S(106), S(32), S(100), S(28));
                _btnFont[i].Click += delegate { SetFont(OvlFonts.Keys[fi]); };
                c2.Controls.Add(_btnFont[i]);
            }
            c2.Controls.Add(MutedLabel(L.T("Text size"), cpad, S(72)));
            _sliderFont = new ModernSlider(9, 24, cfg.FontPt, 1, AccentBlue) { Location = new Point(S(110), S(66)), Size = new Size(S(250), S(26)) };
            _lblFont = new Label { Font = UiFonts.Semibold85, ForeColor = TextPrimary, Location = new Point(S(370), S(72)), AutoSize = true, UseMnemonic = false, Text = cfg.FontPt + " pt" };
            _sliderFont.ValueChanged += delegate
            {
                _lblFont.Text = _sliderFont.Value + " pt";
                if (!_loading) Change("Ovl.FontSize", _sliderFont.Value, null);
            };
            _sliderFont.ValueCommitted += delegate { CommitSave(L.F("Text size {0} pt.", _sliderFont.Value)); };
            c2.Controls.Add(MutedLabel(L.T("Background"), cpad, S(104)));
            _sliderOpacity = new ModernSlider(0, 80, cfg.Opacity, 5, AccentBlue) { Location = new Point(S(110), S(98)), Size = new Size(S(250), S(26)) };
            _lblOpacity = new Label { Font = UiFonts.Semibold85, ForeColor = TextPrimary, Location = new Point(S(370), S(104)), AutoSize = true, UseMnemonic = false, Text = cfg.Opacity + " %" };
            _sliderOpacity.ValueChanged += delegate
            {
                _lblOpacity.Text = _sliderOpacity.Value + " %";
                if (!_loading) Change(K("Opacity"), _sliderOpacity.Value, null);
            };
            _sliderOpacity.ValueCommitted += delegate { CommitSave(L.F("Background {0} %.", _sliderOpacity.Value)); };
            c2.Controls.AddRange(new Control[] { _sliderFont, _lblFont, _sliderOpacity, _lblOpacity });
            // Live preview, drawn by the same painter as the in-game overlay.
            _prevPainter = new OvlPainter { Scale = OvlWindow.SystemScale() };   // same size as the real overlay (no large-text factor)
            _preview = new PictureBox { Location = new Point(cpad, S(136)), Size = new Size(inner, S(116)), BackColor = Color.FromArgb(70, 84, 104) };   // 4 rows at 12 pt with a background
            _preview.Paint += PaintPreview;
            c2.Controls.Add(_preview);
            Controls.Add(c2);
            y += c2.Height + S(10);

            // --- CARD 3: ITEMS + COLOURS (item places: LayoutItems) ---
            int lines = 0;
            for (int r = 0; r < OvlConfig.RowCount; r++) lines += RowLines(r);
            var c3 = _itemCard = CreateCard(pad, y, w, S(30) + lines * S(32) + S(62), L.T("ROWS, ITEMS AND COLOURS"));
            _cellW = (inner - S(42)) / PerLine;
            string[] rowNames = { "CPU", "GPU", "FPS", "RAM" };
            for (int r = 0; r < OvlConfig.RowCount; r++)
            {
                int ry = RowTop(r);
                var lbl = new Label { Text = rowNames[r], Font = UiFonts.Semibold85, ForeColor = TextMuted, Location = new Point(cpad, ry + S(5)), AutoSize = true, UseMnemonic = false };
                if (r == OvlConfig.RowFps) _lblFpsRow = lbl;
                c3.Controls.Add(lbl);
                int row = r;
                _swRow[r] = CreateSwatch(inner + cpad - S(26), ry + S(2));
                _swRow[r].Click += delegate { PickRowColor(row); };
                c3.Controls.Add(_swRow[r]);
            }
            for (int i = 0; i < OvlConfig.ItemCount; i++)
            {
                int item = i;
                _chkItem[i] = new DragCheckBox { Text = OvlConfig.ItemTitles[i], Font = Font, ForeColor = TextPrimary, AutoSize = true, UseMnemonic = false };
                Size pref = _chkItem[i].PreferredSize;
                int room = _cellW - S(42);   // grip on the left, colour button on the right
                if (pref.Width > room)
                {
                    _chkItem[i].AutoSize = false;
                    _chkItem[i].Size = new Size(room, pref.Height);
                    _chkItem[i].AutoEllipsis = true;
                }
                _chkItem[i].CheckedChanged += delegate { if (!_loading) Change(K(OvlConfig.ItemNames[item]), _chkItem[item].Checked, null); };
                _swItem[i] = CreateSwatch(0, 0);
                _swItem[i].Click += delegate { PickItemColor(item); };
                _grip[i] = CreateGrip();
                HookDrag(_chkItem[i], item);
                HookDrag(_grip[i], item);
                c3.Controls.Add(_grip[i]);
                c3.Controls.Add(_chkItem[i]);
                c3.Controls.Add(_swItem[i]);
            }
            _chkApi = CreateCheck(L.T("Graphics API name"), 0, 0);
            _chkApi.Checked = cfg.ShowApi;
            _chkApi.CheckedChanged += delegate { if (!_loading) Change("Ovl.ShowApi", _chkApi.Checked, null); };
            c3.Controls.Add(_chkApi);
            _swRow[OvlConfig.RowFps].BringToFront();   // the API box sits right next to it
            _tip.SetToolTip(_chkItem[OvlConfig.ItemCpuClock], L.T("The fastest core right now."));
            _tip.SetToolTip(_chkItem[OvlConfig.ItemFpsAvg], L.T("Since the game started. Only counts while the game is in front.") + "\n" + L.T("To start again, turn the overlay off and on."));
            int footY = S(30) + lines * S(32);
            c3.Controls.Add(new Label
            {
                Text = L.T("Drag an item to move it within its row."), Font = UiFonts.Regular82, ForeColor = TextMuted,
                Location = new Point(cpad, footY + S(36)), Size = new Size(inner, S(20)), AutoEllipsis = true, UseMnemonic = false
            });
            int roW = TextRenderer.MeasureText(L.T("Reset order"), UiFonts.Semibold84).Width + S(20);
            _btnResetOrder = CreateButton(L.T("Reset order"), inner + cpad - roW, footY + S(2), roW, S(26));
            _btnResetOrder.Click += delegate
            {
                for (int r = 0; r < OvlConfig.RowCount; r++) _settings.SetExtra(OvlConfig.OrderKey(_desk, r), null);
                LayoutItems(OvlConfig.Read(_settings, _desk));
                CommitSave(L.T("Order reset."));
            };
            c3.Controls.Add(_btnResetOrder);
            _chkPerItem = CreateCheck(L.T("A different colour for each item"), cpad, footY + S(4));
            _chkPerItem.Checked = cfg.PerItem;
            _chkPerItem.CheckedChanged += delegate
            {
                if (_loading) return;
                Change("Ovl.PerItemColor", _chkPerItem.Checked, null);
                RefreshColors();
            };
            c3.Controls.Add(_chkPerItem);
            Controls.Add(c3);
            y += c3.Height + S(10);

            _lblStatus = new Label
            {
                Text = "",
                Font = UiFonts.Regular82,
                ForeColor = TextMuted,
                AutoSize = false,
                Location = new Point(pad, y),
                Size = new Size(w, S(20)), AutoEllipsis = true,
                UseMnemonic = false
            };
            Controls.Add(_lblStatus);
            y += S(28);

            _loading = false;
            LoadMode();
            UiScroll.SetHeight(this, y, null);
        }

        // Row position on screen: CPU, GPU, RAM, FPS.
        private static int ShownRow(int row)
        {
            switch (row)
            {
                case OvlConfig.RowCpu: return 0;
                case OvlConfig.RowGpu: return 1;
                case OvlConfig.RowRam: return 2;
                default: return 3;
            }
        }

        // Settings key of the overlay this tab edits.
        private string K(string name) { return OvlConfig.Prefix(_desk) + name; }

        private void SetMode(bool desk)
        {
            if (_recording) return;
            EndDrag(true);
            _desk = desk;
            LoadMode();
            ShowStatus("", false);
        }

        // Fills the per-overlay controls from the settings of the selected tab.
        private void LoadMode()
        {
            OvlConfig c = OvlConfig.Read(_settings, _desk);
            _loading = true;
            Mark(_tabGame, !_desk); Mark(_tabDesk, _desk);
            _chkEnabled.Text = _desk ? L.T("Show the desktop overlay") : L.T("Show the stats overlay");
            _chkEnabled.Checked = c.Enabled;
            _chkHotkey.Checked = c.Hotkey;
            _btnHotkey.Text = OvlConfig.HotkeyText(c.HotkeyMods, c.HotkeyVk);
            _lblPosition.Visible = _btnLeft.Visible = _btnRight.Visible = !_desk;
            _chkPin.Visible = _btnResetPos.Visible = _desk;
            _chkPin.Checked = c.Pinned;
            _sliderOpacity.Value = c.Opacity;
            _lblOpacity.Text = c.Opacity + " %";
            for (int i = 0; i < OvlConfig.ItemCount; i++) _chkItem[i].Checked = c.On[i];
            bool fps = !_desk;
            _lblFpsRow.Visible = _chkItem[OvlConfig.ItemFps].Visible = _chkItem[OvlConfig.ItemFpsAvg].Visible = _chkApi.Visible = fps;
            LayoutItems(c);
            _loading = false;
            RefreshColors();
            RefreshSegments();
        }

        // ---- item places + drag to reorder (inside a row; each overlay has its own order) ----

        private const int PerLine = 3;   // items side by side; a longer row goes on in the next line

        // The FPS row also holds the graphics API box, after its items.
        private static int RowLines(int row) { return (OvlConfig.RowLength(row) + (row == OvlConfig.RowFps ? 1 : 0) + PerLine - 1) / PerLine; }

        private int RowTop(int row)
        {
            int line = 0;
            for (int r = 0; r < OvlConfig.RowCount; r++) if (ShownRow(r) < ShownRow(row)) line += RowLines(r);
            return S(30) + line * S(32);
        }

        private Point CellAt(int row, int index)
        {
            return new Point(S(54) + index % PerLine * _cellW, RowTop(row) + index / PerLine * S(32));
        }

        private void LayoutItems(OvlConfig c)
        {
            bool custom = false;
            _itemCard.SuspendLayout();
            for (int r = 0; r < OvlConfig.RowCount; r++)
            {
                int[] order = c.Order[r];
                for (int n = 0; n < order.Length; n++)
                {
                    int i = order[n];
                    Point p = CellAt(r, n);
                    _grip[i].Location = new Point(p.X, p.Y + S(4));
                    _grip[i].Visible = order.Length > 1 && (r != OvlConfig.RowFps || !_desk);
                    _chkItem[i].Location = new Point(p.X + S(10), p.Y + S(4));
                    _swItem[i].Location = new Point(p.X + _cellW - S(30), p.Y + S(2));
                }
                custom |= !OvlConfig.IsDefaultOrder(order, r);
            }
            Point api = CellAt(OvlConfig.RowFps, c.Order[OvlConfig.RowFps].Length);   // not an item: always after them
            _chkApi.Location = new Point(api.X + S(10), api.Y + S(4));
            _btnResetOrder.Visible = custom;
            _itemCard.ResumeLayout();
        }

        // A checkbox that can be dragged: the click that ends a drag must not tick it.
        private sealed class DragCheckBox : DarkCheckBox
        {
            public bool Dragged;
            protected override void OnClick(EventArgs e) { if (!Dragged) base.OnClick(e); }
        }

        private int _dragItem = -1;   // item under the pressed mouse button
        private bool _dragging;       // moved far enough: a drag, not a click
        private Point _dragFrom;
        private string _orderBefore;  // saved text of the row's order when the drag began (null = default)

        private Control CreateGrip()
        {
            var p = new Panel { Size = new Size(S(10), S(20)), BackColor = BgCard, Cursor = Cursors.SizeAll };
            p.Paint += (s, e) =>
            {
                int d = Math.Max(2, S(2));
                using (var b = new SolidBrush(TextMuted))
                    for (int k = 0; k < 6; k++) e.Graphics.FillRectangle(b, S(1) + k % 2 * S(4), S(4) + k / 2 * S(4), d, d);
            };
            return p;
        }

        private void HookDrag(Control c, int item)
        {
            c.MouseDown += (s, e) =>
            {
                _chkItem[item].Dragged = false;
                if (e.Button != MouseButtons.Left || OvlConfig.RowLength(OvlConfig.RowOf(item)) < 2) return;
                _dragItem = item;
                _dragFrom = c.PointToScreen(e.Location);
            };
            c.MouseMove += (s, e) => { if (_dragItem == item) DragTo(c.PointToScreen(e.Location)); };
            c.MouseUp += (s, e) => EndDrag(true);
            c.MouseCaptureChanged += (s, e) => { if (!c.Capture) EndDrag(true); };
            c.KeyDown += (s, e) => _chkItem[item].Dragged = false;   // the space bar still ticks it
        }

        private void DragTo(Point screen)
        {
            int item = _dragItem, row = OvlConfig.RowOf(item);
            if (!_dragging)
            {
                Size min = SystemInformation.DragSize;
                if (Math.Abs(screen.X - _dragFrom.X) <= min.Width && Math.Abs(screen.Y - _dragFrom.Y) <= min.Height) return;
                _dragging = true;
                _orderBefore = _settings.GetExtra(OvlConfig.OrderKey(_desk, row));
                _chkItem[item].Dragged = true;
                _chkItem[item].ForeColor = AccentAmber;
                _chkItem[item].Cursor = Cursors.SizeAll;
            }
            // The item takes the place under the mouse; the others close up. Outside the row = nearest place in it.
            Point p = _itemCard.PointToClient(screen);
            int col = Math.Max(0, Math.Min(PerLine - 1, (p.X - S(54)) / _cellW));
            int line = Math.Max(0, Math.Min(RowLines(row) - 1, (p.Y - RowTop(row)) / S(32)));
            OvlConfig c = OvlConfig.Read(_settings, _desk);
            var order = new List<int>(c.Order[row]);
            int to = Math.Min(order.Count - 1, line * PerLine + col);
            if (order.IndexOf(item) == to) return;
            order.Remove(item);
            order.Insert(to, item);
            c.Order[row] = order.ToArray();
            _settings.SetExtra(OvlConfig.OrderKey(_desk, row), OvlConfig.IsDefaultOrder(c.Order[row], row) ? null : OvlConfig.OrderText(c.Order[row]));
            LayoutItems(c);
            Apply();   // preview + running overlay; the file is written on release
        }

        private void EndDrag(bool keep)
        {
            int item = _dragItem;
            bool was = _dragging;
            _dragItem = -1;
            _dragging = false;
            if (!was) return;
            _chkItem[item].ForeColor = TextPrimary;
            _chkItem[item].Cursor = Cursors.Default;
            string key = OvlConfig.OrderKey(_desk, OvlConfig.RowOf(item));
            if (!keep)
            {
                _settings.SetExtra(key, _orderBefore);
                LayoutItems(OvlConfig.Read(_settings, _desk));
                Apply();
            }
            else if (_settings.GetExtra(key) != _orderBefore) CommitSave(L.T("Order saved."));
        }

        // ---- hotkey recorder: click the button, press the combo (Esc cancels) ----

        private void StartRecording()
        {
            if (_recording) return;
            _recording = true;
            if (_service != null) _service.SuspendHotkey();   // so pressing the current combo reaches this window
            _btnHotkey.Text = L.T("Press keys...  (Esc = cancel)");
            _btnHotkey.ForeColor = AccentAmber;
            ShowStatus(L.T("Press the key combination you want, e.g. Ctrl+Alt+O or F10."), false);
        }

        private void StopRecording(string msg)
        {
            _recording = false;
            OvlConfig c = OvlConfig.Read(_settings, _desk);
            _btnHotkey.Text = OvlConfig.HotkeyText(c.HotkeyMods, c.HotkeyVk);
            _btnHotkey.ForeColor = TextPrimary;
            if (msg == null) { Apply(); ShowStatus("", false); }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (_dragging && keyData == Keys.Escape) { EndDrag(false); return true; }
            if (_recording)
            {
                Keys key = keyData & Keys.KeyCode;
                Keys mods = keyData & Keys.Modifiers;
                if (key == Keys.ShiftKey || key == Keys.ControlKey || key == Keys.Menu || key == Keys.LWin || key == Keys.RWin || key == Keys.None)
                    return true;   // wait for the real key
                if (key == Keys.Escape && mods == Keys.None) { StopRecording(null); return true; }
                bool fKey = key >= Keys.F1 && key <= Keys.F24;
                // Shift+letter would swallow that capital letter in every app: non-F-keys need Ctrl or Alt.
                if (!fKey && (mods & (Keys.Control | Keys.Alt)) == Keys.None)
                {
                    ShowStatus(L.T("Add Ctrl or Alt (only F-keys work alone or with Shift)."), true);
                    return true;
                }
                int m = ((mods & Keys.Alt) != 0 ? 1 : 0) | ((mods & Keys.Control) != 0 ? 2 : 0) | ((mods & Keys.Shift) != 0 ? 4 : 0);
                OvlConfig other = OvlConfig.Read(_settings, !_desk);
                if (other.HotkeyMods == m && other.HotkeyVk == (int)key)
                {
                    ShowStatus(_desk ? L.T("The in-game overlay already uses that key. Pick another one.") : L.T("The desktop overlay already uses that key. Pick another one."), true);
                    return true;
                }
                _settings.SetExtra(K("HotkeyMods"), m);
                _settings.SetExtra(K("HotkeyVk"), (int)key);
                if (!_chkHotkey.Checked) { _loading = true; _chkHotkey.Checked = true; _loading = false; _settings.SetExtra(K("Hotkey"), true); }
                string text = OvlConfig.HotkeyText(m, (int)key);
                StopRecording(text);
                CommitSave(L.F("Hotkey set to {0}.", text));
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // ---- changes ----

        private void Change(string key, bool value, string msg)
        {
            _settings.SetExtra(key, value);
            CommitSave(msg);
        }

        private void Change(string key, int value, string msg)
        {
            _settings.SetExtra(key, value);
            if (msg != null) CommitSave(msg); else Apply();
        }

        // Applies to the running overlay; for sliders the file is written on release (and when the window closes).
        private void Apply()
        {
            // Any other change while the hotkey recorder waits ends the recording (ApplySettings below registers the
            // hotkeys again, so the button must not keep saying "Press keys...").
            if (_recording) StopRecording("");
            _dirty = true;
            if (_preview != null) _preview.Invalidate();
            if (_service != null) _service.ApplySettings();
            else if (_onChanged != null) _onChanged();
        }

        private void CommitSave(string okMsg)
        {
            Apply();
            string err;
            bool ok = _settings.Save(out err);
            if (ok) _dirty = false;
            ShowStatus(ok ? okMsg : L.F("Could not save: {0}", err), !ok);
        }

        private void ShowStatus(string msg, bool warn)
        {
            string svc = _service != null && !_recording ? _service.StatusOf(_desk) : "";
            if (svc.Length > 0 && !warn) { _lblStatus.Text = svc; _lblStatus.ForeColor = AccentAmber; return; }
            _lblStatus.Text = msg;
            _lblStatus.ForeColor = warn ? AccentAmber : AccentGreen;
        }

        private void SetFont(string key)
        {
            _settings.SetExtra("Ovl.Font", key);
            RefreshSegments();
            CommitSave(L.F("Font: {0}.", OvlFonts.Titles[Array.IndexOf(OvlFonts.Keys, key)]));
        }

        // A game-like backdrop (sky, ground) so the outline can be judged on light and dark areas.
        private void PaintPreview(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Rectangle r = _preview.ClientRectangle;
            using (var sky = new System.Drawing.Drawing2D.LinearGradientBrush(r, Color.FromArgb(150, 190, 225), Color.FromArgb(60, 70, 60), 90f))
                g.FillRectangle(sky, r);
            using (var sun = new SolidBrush(Color.FromArgb(235, 240, 245))) g.FillEllipse(sun, r.Width * 2 / 3, -r.Height / 3, r.Height, r.Height);
            OvlConfig c = OvlConfig.Read(_settings, _desk);
            var snap = new OvlSnapshot { CpuPercent = 37, GpuTempC = 68, GpuPowerW = 112, VramGB = 6.4, GpuVoltMv = 885, CpuPowerW = 54, Fps = 144, FpsAvg = 138, Api = "DX12", RamUsedGB = 11.8, RamPercent = 37, CpuMhz = 4950, GpuMhz = 2310, GpuUsage = 96 };
            List<List<OvlSeg>> rows = OverlayService.Compose(c, snap, 78, 54, 2450, 2100);
            if (rows.Count == 0) return;
            using (Bitmap b = _prevPainter.Draw(rows, c, 0))
            {
                // Large fonts: shrink the picture to fit the box rather than cut rows off.
                float k = Math.Min(1f, Math.Min((r.Height - S(12)) / (float)b.Height, (r.Width - S(16)) / (float)b.Width));
                int bw = (int)(b.Width * k), bh = (int)(b.Height * k);
                int x = c.Right || _desk ? r.Width - bw - S(8) : S(8);
                if (k >= 1f) g.DrawImageUnscaled(b, x, S(6));
                else
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.DrawImage(b, x, S(6), bw, bh);
                }
            }
        }

        private void SetPosition(bool right)
        {
            _settings.SetExtra("Ovl.Position", right ? "TopRight" : "TopLeft");
            RefreshSegments();
            CommitSave(right ? L.T("Top right.") : L.T("Top left."));
        }

        private void SetInterval(int ms)
        {
            _settings.SetExtra(K("Interval"), ms);
            RefreshSegments();
            CommitSave(ms == 500 ? L.T("Updating every 0.5 s.") : L.T("Updating every 1 s."));
        }

        private void RefreshSegments()
        {
            OvlConfig c = OvlConfig.Read(_settings, _desk);
            Mark(_btnLeft, !c.Right); Mark(_btnRight, c.Right);
            Mark(_btnHalf, c.IntervalMs == 500); Mark(_btnOne, c.IntervalMs != 500);
            for (int i = 0; i < _btnFont.Length; i++) Mark(_btnFont[i], OvlFonts.Keys[i] == c.FontKey);
            if (_preview != null) _preview.Invalidate();
        }

        private static void Mark(Button b, bool on)
        {
            b.BackColor = on ? AccentBlue : BgButton;
            b.ForeColor = on ? Color.White : TextPrimary;
        }

        // ---- colours ----

        private void RefreshColors()
        {
            OvlConfig c = OvlConfig.Read(_settings, _desk);
            for (int r = 0; r < OvlConfig.RowCount; r++)
            {
                _swRow[r].BackColor = c.RowColor[r];
                _swRow[r].Visible = !c.PerItem && (r != OvlConfig.RowFps || !_desk);
            }
            for (int i = 0; i < OvlConfig.ItemCount; i++)
            {
                _swItem[i].BackColor = c.ColorOf(i);
                _swItem[i].Visible = c.PerItem && !(_desk && OvlConfig.GameOnly(i));
            }
        }

        private Color? Pick(Color current)
        {
            using (ColorDialog dlg = new ColorDialog())
            {
                dlg.AnyColor = true;
                dlg.FullOpen = true;
                dlg.Color = current;
                if (dlg.ShowDialog(this) != DialogResult.OK) return null;
                return dlg.Color;
            }
        }

        private void PickRowColor(int row)
        {
            OvlConfig c = OvlConfig.Read(_settings);
            Color? picked = Pick(c.RowColor[row]);
            if (!picked.HasValue) return;
            _settings.SetExtra("Ovl.ColRow" + (row + 1), OvlConfig.ToHex(picked.Value));
            RefreshColors();
            CommitSave(L.T("Colour set."));
        }

        private void PickItemColor(int item)
        {
            OvlConfig c = OvlConfig.Read(_settings);
            Color? picked = Pick(c.ColorOf(item));
            if (!picked.HasValue) return;
            _settings.SetExtra("Ovl.Col" + OvlConfig.ItemNames[item], OvlConfig.ToHex(picked.Value));
            RefreshColors();
            CommitSave(L.T("Colour set."));
        }

        // ---- widgets (same look as the other sub-windows) ----

        private Label MutedLabel(string text, int x, int y)
        {
            return new Label { Text = text, Font = UiFonts.Regular85, ForeColor = TextMuted, Location = new Point(x, y), AutoSize = true, UseMnemonic = false };
        }

        private CheckBox CreateCheck(string text, int x, int y)
        {
            // Font set now (not inherited later): PreferredSize is measured before the check is added to its card.
            return new DarkCheckBox { Text = text, Font = Font, ForeColor = TextPrimary, Location = new Point(x, y), AutoSize = true, UseMnemonic = false };
        }

        private Button CreateSwatch(int x, int y)
        {
            var b = new DarkButton
            {
                Location = new Point(x, y), Size = new Size(S(26), S(22)),
                FlatStyle = FlatStyle.Flat, BackColor = Color.Gray, Cursor = Cursors.Hand, TabStop = false, UseMnemonic = false
            };
            b.FlatAppearance.BorderColor = BorderSubtle;
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.MouseOverBackColor = Color.Gray;
            b.BackColorChanged += delegate { b.FlatAppearance.MouseOverBackColor = b.BackColor; };
            return b;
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

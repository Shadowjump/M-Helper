using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;

namespace MHelper
{
    /// <summary>
    /// UI translations. Every user-visible English string goes through L.T("...") or L.F("... {0} ...", x);
    /// the English text itself is the key. Translations live in lang\xx.json (flat {"English": "Translation"}),
    /// embedded as resources MHelper.Lang.xx.json. Missing keys fall back to English.
    /// Only the lookup changes: the thread culture (number parsing / formatting) is never touched.
    /// Hardware reports and CLI output stay English (L.English() / L.Init is not called for the CLI).
    /// The language is picked once at startup (Settings → Language); a change needs a restart.
    /// </summary>
    internal static class L
    {
        public const string SettingKey = "Ui.Language";
        public const string Auto = "auto";

        /// <summary>Code + native name, in the order shown in Settings.</summary>
        public static readonly string[][] Languages =
        {
            new[] { "en", "English" },
            new[] { "es", "Español" },
            new[] { "fr", "Français" },
            new[] { "de", "Deutsch" },
            new[] { "it", "Italiano" },
            new[] { "pt-BR", "Português (Brasil)" },
            new[] { "pl", "Polski" },
            new[] { "tr", "Türkçe" },
            new[] { "ru", "Русский" },
            new[] { "el", "Ελληνικά" },
            new[] { "ja", "日本語" },
            new[] { "ko", "한국어" },
            new[] { "zh-CN", "简体中文" },
            new[] { "zh-TW", "繁體中文" },
        };

        private static Dictionary<string, string> _map;
        private static string _current = "en";

        [ThreadStatic] private static int _forceEnglish;

        public static string Current { get { return _current; } }

        /// <summary>
        /// UI font for the current language. Chinese, Japanese and Korean get the matching Windows UI font:
        /// Segoe UI has no CJK glyphs and Windows fills them in from linked fonts in an order set by the
        /// Windows language, so on a non-matching Windows one line can mix Japanese and Chinese glyph shapes
        /// and weights. Every other language gets exactly the Segoe family it asks for.
        /// </summary>
        internal static System.Drawing.Font UiFont(string segoeFamily, float size, System.Drawing.FontStyle style)
        {
            return UiFont(segoeFamily, size, style, System.Drawing.GraphicsUnit.Point);
        }

        internal static System.Drawing.Font UiFont(string segoeFamily, float size, System.Drawing.FontStyle style, System.Drawing.GraphicsUnit unit)
        {
            bool semi = segoeFamily.IndexOf("Semibold", StringComparison.OrdinalIgnoreCase) >= 0;
            string fam = null;
            switch (_current)
            {
                case "ja": fam = semi ? "Yu Gothic UI Semibold" : "Yu Gothic UI"; break;
                case "zh-CN": fam = "Microsoft YaHei UI"; break;   // no semibold weight: regular (bold stays bold)
                case "zh-TW": fam = "Microsoft JhengHei UI"; break;
                case "ko": fam = "Malgun Gothic"; break;
            }
            if (fam != null)
            {
                try
                {
                    var f = new System.Drawing.Font(fam, size, style, unit);
                    // English family name: Font.Name is localized on e.g. Korean Windows ("Malgun Gothic" -> Korean)
                    if (string.Equals(f.FontFamily.GetName(1033), fam, StringComparison.OrdinalIgnoreCase)) return f;
                    f.Dispose();   // font missing: GDI+ substituted another family
                }
                catch { }
            }
            return new System.Drawing.Font(segoeFamily, size, style, unit);
        }

        /// <summary>setting = "auto", "" / null (= auto) or a code from Languages.</summary>
        public static void Init(string setting)
        {
            string code = Resolve(setting);
            _current = "en";
            _map = null;
            if (code == "en") return;
            Dictionary<string, string> map = LoadEmbedded(code);
            if (map == null) return;
            _map = map;
            _current = code;
        }

        /// <summary>Maps the setting (or the Windows display language for "auto") to a supported code.</summary>
        public static string Resolve(string setting)
        {
            if (!string.IsNullOrEmpty(setting) && !string.Equals(setting, Auto, StringComparison.OrdinalIgnoreCase))
            {
                foreach (string[] l in Languages)
                    if (string.Equals(l[0], setting, StringComparison.OrdinalIgnoreCase)) return l[0];
                return "en";
            }

            string ui;
            try { ui = CultureInfo.CurrentUICulture.Name; } catch { ui = "en-US"; }
            if (string.IsNullOrEmpty(ui)) return "en";
            string lower = ui.ToLowerInvariant();
            if (lower.StartsWith("zh"))
                return (lower.Contains("tw") || lower.Contains("hk") || lower.Contains("mo") || lower.Contains("hant")) ? "zh-TW" : "zh-CN";
            if (lower.StartsWith("pt")) return "pt-BR";
            string two = lower.Split('-')[0];
            foreach (string[] l in Languages)
                if (l[0] == two) return l[0];
            return "en";
        }

        /// <summary>Translate a fixed English UI string.</summary>
        public static string T(string english)
        {
            if (english == null || _map == null || _forceEnglish > 0) return english;
            string t;
            return _map.TryGetValue(english, out t) && !string.IsNullOrEmpty(t) ? t : english;
        }

        /// <summary>
        /// Translate a short word that needs its own translation in one place (e.g. "Medium" as a brightness level,
        /// where the shared "Medium" is a speed in some languages). Looks up <paramref name="contextKey"/> first,
        /// then falls back to T(english); English shows <paramref name="english"/>.
        /// </summary>
        public static string TC(string contextKey, string english)
        {
            if (_map != null && _forceEnglish == 0 && contextKey != null)
            {
                string t;
                if (_map.TryGetValue(contextKey, out t) && !string.IsNullOrEmpty(t)) return t;
            }
            return T(english);
        }

        /// <summary>Translate an English format string ({0}, {1} ...) and fill it in.</summary>
        public static string F(string englishFormat, params object[] args)
        {
            string fmt = T(englishFormat);
            try { return string.Format(fmt, args); }
            catch (FormatException) { return string.Format(englishFormat, args); }
        }

        /// <summary>Same as F, but numbers are formatted with the invariant culture (where the English code used it).</summary>
        public static string FI(string englishFormat, params object[] args)
        {
            string fmt = T(englishFormat);
            try { return string.Format(CultureInfo.InvariantCulture, fmt, args); }
            catch (FormatException) { return string.Format(CultureInfo.InvariantCulture, englishFormat, args); }
        }

        /// <summary>
        /// Marks a literal as translatable without translating it here (arrays / fields that are translated
        /// later with L.T(variable), or values that are also used as logic keys). Returns it unchanged.
        /// </summary>
        public static string N(string english) { return english; }

        /// <summary>using (L.English()) { ... } : everything inside stays English (hardware report).</summary>
        public static IDisposable English()
        {
            _forceEnglish++;
            return new EnglishScope();
        }

        private sealed class EnglishScope : IDisposable
        {
            private bool _done;
            public void Dispose()
            {
                if (_done) return;
                _done = true;
                _forceEnglish--;
            }
        }

        private static Dictionary<string, string> LoadEmbedded(string code)
        {
            try
            {
                Assembly asm = typeof(L).Assembly;
                using (Stream s = asm.GetManifestResourceStream("MHelper.Lang." + code + ".json"))
                {
                    if (s == null) return null;
                    using (var r = new StreamReader(s, Encoding.UTF8))
                        return ParseFlatJson(r.ReadToEnd());
                }
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Minimal parser for a flat JSON object of string → string (all the language files need).</summary>
        internal static Dictionary<string, string> ParseFlatJson(string json)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            int i = 0;
            SkipWs(json, ref i);
            Expect(json, ref i, '{');
            SkipWs(json, ref i);
            if (i < json.Length && json[i] == '}') return map;
            while (true)
            {
                SkipWs(json, ref i);
                string key = ReadString(json, ref i);
                SkipWs(json, ref i);
                Expect(json, ref i, ':');
                SkipWs(json, ref i);
                string val = ReadString(json, ref i);
                map[key] = val;
                SkipWs(json, ref i);
                if (i < json.Length && json[i] == ',') { i++; continue; }
                Expect(json, ref i, '}');
                return map;
            }
        }

        private static void SkipWs(string s, ref int i)
        {
            while (i < s.Length && (char.IsWhiteSpace(s[i]) || s[i] == '﻿')) i++;
        }

        private static void Expect(string s, ref int i, char c)
        {
            if (i >= s.Length || s[i] != c) throw new FormatException("Expected '" + c + "' at " + i);
            i++;
        }

        private static string ReadString(string s, ref int i)
        {
            Expect(s, ref i, '"');
            var sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) break;
                char e = s[i++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (i + 4 > s.Length) throw new FormatException("Short \\u escape at " + i);
                        sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        i += 4;
                        break;
                    default: throw new FormatException("Bad escape at " + i);
                }
            }
            throw new FormatException("Unterminated string");
        }
    }
}

namespace MHelper
{
    using System.Collections.Generic;
    using System.Drawing;
    using System.Windows.Forms;

    /// <summary>
    /// Safety net for translated UI: when a translated text does not fit its button / checkbox / one-line label,
    /// the control's font is reduced step by step (to 75 % at most). Does nothing in English, so the English UI
    /// is unchanged. Hooked on every window's Shown event; call Apply again after a window rebuilds itself.
    /// </summary>
    internal static class UiFit
    {
        private const float MinScale = 0.75f;
        private static readonly Dictionary<string, Font> Cache = new Dictionary<string, Font>();

        public static void Hook(Form f)
        {
            f.Shown += delegate { Apply(f); };
        }

        /// <summary>
        /// Window header: start the grey subtitle after the translated title (English titles fit the fixed spot)
        /// and stop it before the close button, cutting it with "…" when it is still too long.
        /// </summary>
        public static void HeaderSub(Label title, Label sub, Control close)
        {
            if (L.Current == "en" || title == null || sub == null || close == null) return;
            int gap = Math.Max(6, title.Font.Height / 2);
            int x = Math.Max(sub.Left, title.Left + title.PreferredWidth + gap);
            int h = sub.PreferredHeight;
            sub.AutoSize = false;
            sub.AutoEllipsis = true;
            sub.Bounds = new Rectangle(x, sub.Top, Math.Max(0, close.Left - gap / 2 - x), h);
        }

        public static void Apply(Control root)
        {
            if (L.Current == "en" || root == null) return;
            try { Walk(root); } catch { }
        }

        // Controls already hooked for text changes, and for each shrunk control: [0] its own font, [1] the font we set.
        private static readonly HashSet<Control> Hooked = new HashSet<Control>();
        private static readonly Dictionary<Control, Font[]> Fitted = new Dictionary<Control, Font[]>();

        private static void Walk(Control c)
        {
            foreach (Control k in c.Controls) Walk(k);
            if (c is Form || !(c is Label || c is ButtonBase)) return;
            if (Hooked.Add(c))
            {
                // Status labels get their text after the window opens: fit again on every change.
                c.TextChanged += delegate { Refit(c); };
                c.FontChanged += delegate { Refit(c); };   // layout code resets fonts (e.g. main popup button rows)
                c.Disposed += delegate { Hooked.Remove(c); Fitted.Remove(c); };
            }
            Fit(c);
        }

        private static bool _fitting;   // our own font change must not re-enter

        private static void Refit(Control c)
        {
            if (_fitting) return;
            try { Fit(c); } catch { }
        }

        private static void Fit(Control c)
        {
            Font own = c.Font;
            Font[] st;
            if (Fitted.TryGetValue(c, out st))
            {
                if (st[1] == c.Font) own = st[0];   // still our shrunk font: start again from the control's own
                else Fitted.Remove(c);              // someone set a new font (text size change): that is the new own
            }
            if (string.IsNullOrEmpty(c.Text)) return;
            int avail = Available(c, own);
            if (avail <= 0) return;
            Font f = own;
            if (Measure(c.Text, own) > avail)
            {
                float size = own.Size;
                while (size > own.Size * MinScale)
                {
                    size -= own.Size * 0.05f;
                    f = Get(own, size);
                    if (Measure(c.Text, f) <= avail) break;
                }
            }
            _fitting = true;
            try
            {
                if (f == own) { Fitted.Remove(c); if (c.Font != own) c.Font = own; return; }
                Fitted[c] = new Font[] { own, f };
                if (c.Font != f) c.Font = f;
            }
            finally { _fitting = false; }
        }

        /// <summary>Width the text may use, or -1 when the control is not a one-line fixed-width text.</summary>
        private static int Available(Control c, Font font)
        {
            Control p = c.Parent;
            if (c is CheckBox || c is RadioButton)
            {
                // Box + gap, measured from the control itself rather than guessed.
                int chrome = Math.Max(0, c.GetPreferredSize(Size.Empty).Width - Measure(c.Text, c.Font));
                if (c.AutoSize) return p == null || p is Form ? -1 : p.ClientSize.Width - 2 - c.Left - chrome;
                return c.Width - chrome;
            }
            if (c is ButtonBase) return c.Width - 8;
            if (c is Label)
            {
                if (c.AutoSize)
                {
                    if (p == null || p is Form || c.Text.IndexOf('\n') >= 0) return -1;
                    return p.ClientSize.Width - c.Left - 4;
                }
                if (c.Text.IndexOf('\n') >= 0 || c.Height >= font.Height * 1.8f) return -1; // wrapping label
                return c.Width;
            }
            return -1;
        }

        private static int Measure(string text, Font f)
        {
            return TextRenderer.MeasureText(text, f, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
        }

        private static Font Get(Font orig, float size)
        {
            string key = orig.FontFamily.Name + "|" + orig.Style + "|" + orig.Unit + "|" + size.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            Font f;
            if (!Cache.TryGetValue(key, out f))
            {
                f = new Font(orig.FontFamily, size, orig.Style, orig.Unit);
                Cache[key] = f;
            }
            return f;
        }
    }

    /// <summary>
    /// Sub-window height: as tall as its content, but never taller than the screen. When it has to be cut, the content
    /// moves into a scrolling panel between the header (stays) and an optional footer (stays). Windows that fit are
    /// left as they are. Call again after every relayout; positions in the content must be relative to other controls.
    /// </summary>
    internal static class UiScroll
    {
        private sealed class State
        {
            public Panel Header, Body;
            public Control Close;
            public int BaseW, CloseLeft;
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Form, State> States =
            new System.Runtime.CompilerServices.ConditionalWeakTable<Form, State>();

        internal static int TestMaxHeight = 0;   // tests only: pretend the screen is this tall

        /// <param name="bottom">Bottom of the content, in the coordinates of the content's current parent (footer not included).</param>
        public static void SetHeight(Form f, int bottom, Panel footer)
        {
            State st;
            if (!States.TryGetValue(f, out st))
            {
                st = new State { BaseW = f.ClientSize.Width };
                foreach (Control c in f.Controls)
                {
                    var p = c as Panel;
                    if (p != null && p.Top <= 1) { st.Header = p; break; }   // every window's header sits at 1,1
                }
                if (st.Header == null) { f.ClientSize = new Size(f.ClientSize.Width, bottom); return; }
                foreach (Control c in st.Header.Controls)
                    if (c is Button) { st.Close = c; st.CloseLeft = c.Left; }
                States.Add(f, st);
            }

            Screen scr = (f.Visible ? Screen.FromControl(f) : Screen.FromPoint(Cursor.Position)) ?? Screen.PrimaryScreen;
            Rectangle wa = scr.WorkingArea;
            int max = TestMaxHeight > 0 ? TestMaxHeight : wa.Height - 16;
            int footH = footer != null ? footer.Height + 1 : 0;
            int content = st.Body == null ? bottom - st.Header.Bottom : bottom - st.Body.AutoScrollPosition.Y;
            int total = st.Header.Bottom + content + footH;
            bool scroll = total > max;

            f.SuspendLayout();
            if (scroll && st.Body == null) Wrap(f, st, footer);

            if (st.Body == null)
            {
                if (footer != null) footer.Top = bottom;
                f.ClientSize = new Size(st.BaseW, total);
            }
            else
            {
                int bar = scroll ? SystemInformation.VerticalScrollBarWidth : 0;
                int h = Math.Min(total, max);
                int w = st.BaseW + bar;
                f.ClientSize = new Size(w, h);
                st.Header.Width = w - 2;
                if (st.Close != null) st.Close.Left = st.CloseLeft + bar;
                if (!scroll) st.Body.AutoScrollPosition = Point.Empty;
                st.Body.AutoScroll = scroll;
                st.Body.AutoScrollMinSize = scroll ? new Size(0, content) : Size.Empty;
                st.Body.Bounds = new Rectangle(1, st.Header.Bottom, w - 2, h - st.Header.Bottom - footH - (footer == null ? 1 : 0));
                if (footer != null) footer.SetBounds(1, h - footH, w - 2, footer.Height);
            }
            f.ResumeLayout(true);

            // Grown while open: keep the bottom on the screen.
            if (f.Visible) f.Top = Math.Max(wa.Top, Math.Min(f.Top, wa.Bottom - f.Height));
            f.Invalidate();
        }

        private static void Wrap(Form f, State st, Panel footer)
        {
            st.Body = new Panel { BackColor = f.BackColor, Location = new Point(1, st.Header.Bottom) };
            var move = new List<Control>();
            foreach (Control c in f.Controls)
                if (c != st.Header && c != footer) move.Add(c);
            foreach (Control c in move)
            {
                c.Top -= st.Header.Bottom;
                st.Body.Controls.Add(c);   // also takes it out of the form
            }
            f.Controls.Add(st.Body);
            if (footer != null) { st.Body.TabIndex = footer.TabIndex; footer.TabIndex++; }   // buttons stay last in tab order
        }

        /// <summary>
        /// For drop-downs and number boxes, which change their value on the mouse wheel: a scroll (easily an accidental
        /// touchpad one) must never change a setting. It scrolls the window instead, or does nothing when all of it fits.
        /// An open drop-down list still scrolls. ModernSlider ignores the wheel by itself.
        /// </summary>
        public static void KeepWheelOff(Control c)
        {
            c.MouseWheel += delegate(object sender, MouseEventArgs e)
            {
                var cb = c as ComboBox;
                var he = e as HandledMouseEventArgs;
                if (he == null || (cb != null && cb.DroppedDown)) return;
                he.Handled = true;
                for (Control p = c.Parent; p != null; p = p.Parent)
                {
                    var sc = p as ScrollableControl;
                    if (sc == null || !sc.AutoScroll) continue;
                    sc.AutoScrollPosition = new Point(-sc.AutoScrollPosition.X, -sc.AutoScrollPosition.Y - e.Delta);
                    return;
                }
            };
        }
    }
}

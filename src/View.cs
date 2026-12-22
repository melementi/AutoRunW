using System;
using System.Collections.Generic;
using System.Text;

namespace AutoRunW {
    // Everything that can be focused or clicked, in the order the arrow keys walk through it.
    public enum Item { None, Start, PlayKey, HoldKey, QuitKey, Sound, Toggle, FocusPause, AutoReady, Accent, Reset, Exit }

    public sealed class Model {
        public Settings Settings;
        public RunState State;
        public Item Focus = Item.Start, Hover, Capturing;
        public string Message;   // null = general help
        public bool Bad;         // the message is a problem
    }

    // Part: 0 = the item itself, 1..n = colour n of the colour row. X1 is exclusive.
    public struct Hit { public Item Item; public int Row, X0, X1, Part; }

    public sealed class Frame {
        public string[] Rows;
        public List<Hit> Hits;
        public Hit At(int x, int y) {
            for (int i = Hits.Count - 1; i >= 0; i--) { // later regions lie on top
                var h = Hits[i];
                if (h.Row == y && x >= h.X0 && x < h.X1) return h;
            }
            return new Hit();
        }
    }

    public static class View {
        const int MaxWidth = 72, MinRows = 20, LogoRows = 27, Bold = 1 << 24;
        const int Back = 0x0D1117, Panel = 0x131A23, HoverRow = 0x1A2430, FocusRow = 0x223142;
        const int Line = 0x30404F, Text = 0xE6EDF3, Dim = 0x92A0AE, Key = 0x33475A, KeyHover = 0x47617A, Dark = 0x0B0F14;
        const int Amber = 0xFBBF24, Green = 0x34D399, Red = 0xF87171;

        static readonly int[] Accents = { 0x22D3EE, 0x60A5FA, 0xA78BFA, 0xF472B6, 0xFB923C, 0xA3E635 };
        static readonly string[] AccentNames = { "Cyan", "Blue", "Violet", "Pink", "Orange", "Lime" };
        // "AUTORUN W" in half blocks.
        static readonly string[] Logo = {
            "\u2588\u2580\u2588 \u2588 \u2588 \u2580\u2588\u2580 \u2588\u2580\u2588 \u2588\u2580\u2588 \u2588 \u2588 \u2588\u2584 \u2588   \u2588   \u2588",
            "\u2588\u2580\u2588 \u2588 \u2588  \u2588  \u2588 \u2588 \u2588\u2580\u2584 \u2588 \u2588 \u2588 \u2580\u2588   \u2588\u2584\u2588\u2584\u2588",
            "\u2580 \u2580 \u2580\u2580\u2580  \u2580  \u2580\u2580\u2580 \u2580 \u2580 \u2580\u2580\u2580 \u2580  \u2580    \u2580 \u2580 "
        };

        public static string Name(Item i) {
            switch (i) {
                case Item.PlayKey: return "Play";
                case Item.HoldKey: return "Hold down";
                case Item.QuitKey: return "Quit";
                case Item.Sound: return "Sound";
                case Item.Toggle: return "Play key also pauses";
                case Item.FocusPause: return "Pause on window switch";
                case Item.AutoReady: return "Ready when opened";
                case Item.Accent: return "Colour";
            }
            return i.ToString();
        }

        public static int KeyOf(Item i, Settings s) { return i == Item.PlayKey ? s.PlayKey : i == Item.HoldKey ? s.HoldKey : s.QuitKey; }
        public static bool IsOn(Item i, Settings s) {
            return i == Item.Sound ? s.Sound : i == Item.Toggle ? s.Toggle : i == Item.FocusPause ? s.FocusPause : s.AutoReady;
        }

        static string About(Item i, Settings s) {
            switch (i) {
                case Item.PlayKey: return "press it in your game";
                case Item.HoldKey: return "is held for you";
                case Item.QuitKey: return "closes AutoRun W in game";
                case Item.Sound: return "beep on play and pause";
                case Item.Toggle: return "press it again to let go";
                case Item.FocusPause: return "when you leave the game";
                case Item.AutoReady: return "no need to click Start";
                default: return AccentNames[s.Accent];
            }
        }

        // A grid of coloured cells; writing outside it is ignored, so no size can go wrong.
        sealed class Canvas {
            public readonly int W, H;
            readonly char[] ch; readonly int[] fg, bg;
            public Canvas(int w, int h) {
                W = w; H = h; ch = new char[w * h]; fg = new int[w * h]; bg = new int[w * h];
                for (int y = 0; y < h; y++) Fill(0, y, w, Back);
            }
            public void Fill(int x, int y, int n, int back) {
                for (int i = Math.Max(x, 0); i < Math.Min(x + n, W); i++) { ch[y * W + i] = ' '; fg[y * W + i] = Text; bg[y * W + i] = back; }
            }
            public void Put(int x, int y, string s, int color, int back = -1) {
                for (int i = 0; i < s.Length; i++, x++) {
                    if (x < 0 || x >= W) continue;
                    int p = y * W + x;
                    ch[p] = s[i]; fg[p] = color;
                    if (back >= 0) bg[p] = back;
                }
            }
            public void Row(StringBuilder b, int y) {
                int f = -1, k = -1;
                for (int p = y * W; p < (y + 1) * W; p++) {
                    if (fg[p] != f && (ch[p] != ' ' || f < 0)) {
                        if (f < 0 || ((f ^ fg[p]) & Bold) != 0) b.Append((fg[p] & Bold) != 0 ? "\x1b[1m" : "\x1b[22m");
                        f = fg[p]; Color(b, 38, f);
                    }
                    if (bg[p] != k) { k = bg[p]; Color(b, 48, k); }
                    b.Append(ch[p]);
                }
                b.Append("\x1b[0m");
            }
            static void Color(StringBuilder b, int kind, int c) {
                b.Append("\x1b["); Num(b, kind); b.Append(";2;");
                Num(b, c >> 16 & 255); b.Append(';'); Num(b, c >> 8 & 255); b.Append(';'); Num(b, c & 255); b.Append('m');
            }
            static void Num(StringBuilder b, int n) { // StringBuilder.Append(int) allocates
                if (n > 99) b.Append((char)('0' + n / 100));
                if (n > 9) b.Append((char)('0' + n / 10 % 10));
                b.Append((char)('0' + n % 10));
            }
        }

        static string Center(string s, int w) { return s.PadLeft((w + s.Length) / 2).PadRight(w); }
        static int Mix(int a, int b) { return ((a & 0xFEFEFE) >> 1) + ((b & 0xFEFEFE) >> 1); }

        public static Frame Render(Model m, int width, int height) {
            width = Math.Max(width, 1); height = Math.Max(height, 1);
            int w = Math.Min(width, MaxWidth), x = (width - w) / 2, accent = Accents[m.Settings.Accent];

            // Spare height becomes the big title first, then empty lines.
            bool logo = height >= LogoRows && w >= 50;
            int rows = MinRows + (logo ? 2 : 0), gaps = Math.Max(0, Math.Min(4, height - rows));
            rows += gaps;
            int y = Math.Max(0, (height - rows) / 2) + (gaps > 3 ? 1 : 0);

            var c = new Canvas(width, Math.Max(rows, height));
            var hits = new List<Hit>(32);
            if (logo) for (int i = 0; i < 3; i++) c.Put(x + 1, y++, Logo[i], i == 0 ? Mix(accent, 0xFFFFFF) : i == 1 ? accent : Mix(accent, Back));
            else c.Put(x + 1, y++, "AUTORUN W", accent | Bold);
            c.Put(x + w - 5, y - 1, "v2.0", Dim);
            if (gaps > 1) y++;

            Status(c, hits, m, x, y, w, accent);
            y += 5;
            Box(c, x, y, w, 5, Line, "KEYS", "click one, then press the new key", accent);
            for (var i = Item.PlayKey; i <= Item.QuitKey; i++) Option(c, hits, m, i, x, ++y, w, accent);
            y += 2;
            Box(c, x, y, w, 7, Line, "OPTIONS", "click to change", accent);
            for (var i = Item.Sound; i <= Item.Accent; i++) Option(c, hits, m, i, x, ++y, w, accent);
            y += gaps > 0 ? 3 : 2;
            int left = Math.Min(23, Math.Max(1, w * 2 / 3)), right = Math.Min(16, Math.Max(1, w - left)), edge = w > 40 ? 1 : 0;
            Button(c, hits, m, Item.Reset, "Reset to defaults", x + edge, y, left, Key, accent);
            Button(c, hits, m, Item.Exit, "Quit", x + w - right - edge, y, right, Key, accent);
            y += gaps > 2 ? 2 : 1;
            Help(c, m, x, y, w);

            // Too small: keep the message on the last line and scroll the rest to the focused item.
            int body = height, top = 0;
            if (height < rows) {
                if (height > 2) body--;
                foreach (var h in hits) if (h.Item == m.Focus) top = h.Row - body / 2; // the last region is the middle one for Start
                top = Math.Max(0, Math.Min(top, (body < height ? y : rows) - body));
                if (top > 0) c.Put(width - 1, top, "\u2191", accent);
                if (top + body < y) c.Put(width - 1, top + body - 1, "\u2193", accent);
            }
            var f = new Frame { Rows = new string[height], Hits = new List<Hit>(hits.Count) };
            var b = new StringBuilder(width * 3);
            for (int r = 0; r < height; r++) {
                c.Row(b, r < body ? r + top : y);
                f.Rows[r] = b.ToString();
                b.Length = 0;
            }
            for (int i = 0; i < hits.Count; i++) {
                var h = hits[i];
                h.Row -= top; h.X0 = Math.Max(h.X0, 0); h.X1 = Math.Min(h.X1, width);
                if (h.Row >= 0 && h.Row < body && h.X0 < h.X1) f.Hits.Add(h);
            }
            return f;
        }

        static void Add(List<Hit> hits, Item item, int row, int x, int w, int part = 0) {
            hits.Add(new Hit { Item = item, Row = row, X0 = x, X1 = x + w, Part = part });
        }

        static void Box(Canvas c, int x, int y, int w, int h, int color, string title, string note, int accent) {
            string bar = new string('\u2500', Math.Max(0, w - 2));
            c.Put(x, y, "\u250C" + bar + "\u2510", color);
            for (int i = 1; i < h - 1; i++) {
                c.Fill(x, y + i, w, Panel);
                c.Put(x, y + i, "\u2502", color, Back);
                c.Put(x + w - 1, y + i, "\u2502", color, Back);
            }
            c.Put(x, y + h - 1, "\u2514" + bar + "\u2518", color);
            if (title == null) return;
            c.Put(x + 2, y, " " + title + " ", accent | Bold);
            if (w >= title.Length + note.Length + 9) c.Put(x + w - note.Length - 4, y, " " + note + " ", Dim);
        }

        static void Status(Canvas c, List<Hit> hits, Model m, int x, int y, int w, int accent) {
            string play = Keys.Display(m.Settings.PlayKey), hold = Keys.Display(m.Settings.HoldKey), quit = Keys.Display(m.Settings.QuitKey);
            int color; string title, line, note;
            if (m.State == RunState.Running) {
                color = Green; title = "\u25BA RUNNING";
                line = "Holding " + hold + ". Press " + hold + " to pause.";
                note = m.Settings.Toggle ? play + " pauses too. " + quit + " closes AutoRun W." : quit + " closes AutoRun W.";
            } else if (m.State == RunState.Ready) {
                color = Amber; title = "\u25CF READY";
                line = "Press " + play + " in your game to hold " + hold + ".";
                note = "No effect? Start AutoRun W as administrator.";
            } else {
                color = Dim; title = "\u25CB OFF";
                line = "Click Start, then go to your game.";
                note = "Until then your keys work as usual.";
            }
            Box(c, x, y, w, 5, color == Dim ? Line : color, null, null, 0);
            c.Put(x + 3, y + 1, title, color | Bold);
            c.Put(x + 3, y + 2, line, Text);
            c.Put(x + 3, y + 3, note, Dim);

            bool on = m.State != RunState.Off, focus = m.Focus == Item.Start;
            int bw = w < 60 ? Math.Min(11, Math.Max(1, w - 2)) : 16, bx = x + w - 2 - bw, back = on ? Red : accent;
            if (w < 40) bx = Math.Max(x, x + w - 1 - bw);
            if (m.Hover == Item.Start) back = Mix(back, 0xFFFFFF);
            c.Put(bx, y + 1, new string('\u2584', bw), back);
            c.Put(bx, y + 2, Center(focus ? (on ? "\u25BA STOP \u25C4" : "\u25BA START \u25C4") : on ? "STOP" : "START", bw), Dark | Bold, back);
            c.Put(bx, y + 3, new string('\u2580', bw), back);
            Add(hits, Item.Start, y + 1, bx, bw); Add(hits, Item.Start, y + 3, bx, bw); Add(hits, Item.Start, y + 2, bx, bw);
        }

        static void Option(Canvas c, List<Hit> hits, Model m, Item i, int x, int y, int w, int accent) {
            bool focus = m.Focus == i, hover = m.Hover == i, capture = m.Capturing == i;
            int back = focus || capture ? FocusRow : hover ? HoverRow : Panel;
            c.Fill(x + 1, y, w - 2, back);
            if (focus) c.Put(x + 1, y, "\u258C", accent);
            c.Put(x + 3, y, Name(i), focus || hover ? Text | Bold : Text);
            if (w >= 66) c.Put(x + 28, y, About(i, m.Settings), Dim);
            Add(hits, i, y, x, w);

            int end = x + w - 2;
            if (i <= Item.QuitKey) {
                if (capture) c.Put(end - 16, y, Center("Press a key", 16), Dark | Bold, Amber);
                else {
                    int b = hover || focus ? KeyHover : i == Item.HoldKey ? Mix(Key, Panel) : Key;
                    c.Put(end - 16, y, Center(Keys.Display(KeyOf(i, m.Settings)), 16), Text | Bold, b);
                }
            } else if (i == Item.Accent) {
                for (int n = 0; n < Accents.Length; n++) {
                    c.Put(end - 18 + n * 3, y, n == m.Settings.Accent ? " \u25CF " : "   ", Dark, Accents[n]);
                    Add(hits, i, y, end - 18 + n * 3, 3, n + 1);
                }
            } else {
                bool on = IsOn(i, m.Settings);
                c.Put(end - 9, y, on ? "\u2550\u2550\u2550\u25CF" : "\u25CB\u2500\u2500\u2500", on ? accent | Bold : Dim);
                c.Put(end - 4, y, on ? "ON" : "OFF", on ? accent | Bold : Dim);
            }
        }

        static void Button(Canvas c, List<Hit> hits, Model m, Item i, string text, int x, int y, int w, int back, int accent) {
            bool focus = m.Focus == i;
            if (focus) back = accent; else if (m.Hover == i) back = KeyHover;
            c.Put(x, y, Center(text, w), focus ? Dark | Bold : Text, back);
            Add(hits, i, y, x, w);
        }

        static void Help(Canvas c, Model m, int x, int y, int w) {
            string s = m.Message;
            if (s == null && m.Capturing != Item.None) s = "Press the new key for " + Name(m.Capturing) + ". Esc or a click elsewhere cancels.";
            int color = m.Bad ? Red : m.Capturing != Item.None ? Amber : m.Message != null ? Text : Dim;
            c.Put(x + 1, y, s ?? (w < 50 ? "Click anything, or use the arrows." : "Click anything, or use the arrow keys and Enter."), color);
        }
    }
}

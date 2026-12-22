using System;
using System.Collections.Generic;
using System.Text;

namespace AutoRunW {
    static class ViewTests {
        static int total, failed;
        static void Check(bool ok, string what) {
            total++;
            if (!ok && ++failed <= 20) Console.WriteLine("FAIL " + what);
        }

        // Text of a row without its colour codes. Any other control character stays in and fails the width check.
        static string Plain(string row) {
            var b = new StringBuilder();
            for (int i = 0; i < row.Length; i++) {
                if (row[i] != '\x1b') { b.Append(row[i]); continue; }
                while (row[i] != 'm') i++;
            }
            return b.ToString();
        }

        const string Glyphs = "\u2500\u2502\u250C\u2510\u2514\u2518\u2550\u2580\u2584\u2588\u258C\u25CF\u25CB\u25C4\u25BA\u2191\u2193";

        static Frame Draw(Model m, int w, int h, string at) {
            var f = View.Render(m, w, h);
            Check(f.Rows.Length == h, at + " row count");
            foreach (var row in f.Rows) {
                string p = Plain(row);
                Check(p.Length == w, at + " width " + p.Length);
                foreach (char c in p) if ((c < ' ' || c > '~') && Glyphs.IndexOf(c) < 0) { Check(false, at + " glyph " + (int)c); break; }
                Check(row.EndsWith("\x1b[0m"), at + " colour leaks into the next row");
            }
            foreach (var hit in f.Hits) Check(hit.Row >= 0 && hit.Row < h && hit.X0 >= 0 && hit.X0 < hit.X1 && hit.X1 <= w, at + " region outside the window " + hit.Item);
            return f;
        }

        static bool Has(Frame f, Item i) { foreach (var h in f.Hits) if (h.Item == i) return true; return false; }

        static Model New() { return new Model { Settings = new Settings() }; }

        static void Sizes() {
            for (int w = 1; w <= 200; w += w < 85 ? 1 : 23)
                for (int h = 1; h <= 60; h += h < 32 ? 1 : 7)
                    for (var i = Item.Start; i <= Item.Exit; i += w % 5 == 0 || w < 4 ? 1 : 5) {
                        var m = New();
                        m.Focus = i; m.State = (RunState)(h % 3); m.Settings.Accent = w % Settings.AccentCount;
                        m.Hover = (Item)(w % 12);
                        if (i >= Item.PlayKey && i <= Item.QuitKey && h % 2 == 0) m.Capturing = i;
                        string at = w + "x" + h + " " + i;
                        Check(Has(Draw(m, w, h, at), i), at + " focused item not visible");
                    }
            Check(View.Render(New(), 0, 0).Rows.Length == 1, "size 0x0");
        }

        static void Regions(int w, int h) {
            var m = New();
            m.Settings.Sound = true;
            string at = w + "x" + h;
            var f = Draw(m, w, h, at);
            var seen = new HashSet<Item>();
            string all = "";
            foreach (var row in f.Rows) all += Plain(row) + "\n";
            foreach (var hit in f.Hits) {
                seen.Add(hit.Item);
                string text = Plain(f.Rows[hit.Row]).Substring(hit.X0, hit.X1 - hit.X0);
                var got = f.At(hit.X0, hit.Row);
                Check(got.Item == hit.Item, at + " click left edge " + hit.Item);
                Check(f.At(hit.X1 - 1, hit.Row).Item == hit.Item, at + " click right edge " + hit.Item);
                string want = null;
                switch (hit.Item) {
                    case Item.Start: want = text.IndexOf("START") >= 0 ? "START" : "\u2588\u2580\u2584"; break;
                    case Item.PlayKey: want = "F10"; break;
                    case Item.HoldKey: want = "W"; break;
                    case Item.QuitKey: want = "End"; break;
                    case Item.Sound: want = "ON"; break;
                    case Item.Toggle: case Item.FocusPause: case Item.AutoReady: want = "OFF"; break;
                    case Item.Reset: want = "Reset to defaults"; break;
                    case Item.Exit: want = "Quit"; break;
                }
                if (want == "\u2588\u2580\u2584") Check(text.Trim('\u2580', '\u2584').Length == 0, at + " start button edge");
                else if (want != null) Check(text.IndexOf(want) >= 0, at + " region of " + hit.Item + " shows '" + text + "'");
                if (hit.Item >= Item.PlayKey && hit.Item <= Item.Accent && hit.Part == 0) Check(text.IndexOf(View.Name(hit.Item)) >= 0, at + " row name " + hit.Item);
                if (hit.Item == Item.Accent && hit.Part > 0) {
                    Check(got.Part == hit.Part, at + " colour part");
                    Check((text.IndexOf('\u25CF') >= 0) == (hit.Part == m.Settings.Accent + 1), at + " colour mark " + hit.Part);
                }
            }
            for (var i = Item.Start; i <= Item.Exit; i++) Check(seen.Contains(i), at + " not clickable: " + i);
            Check(f.At(0, 0).Item == Item.None && f.At(-1, -1).Item == Item.None && f.At(999, 999).Item == Item.None, at + " empty space");
            Check(all.IndexOf("Click anything") >= 0, at + " help shown");
        }

        static string Screen(Model m, int w, int h) {
            string s = "";
            foreach (var row in Draw(m, w, h, "screen").Rows) s += Plain(row) + "\n";
            return s;
        }

        static void States() {
            var m = New();
            string off = Screen(m, 80, 25);
            Check(off.IndexOf("OFF") >= 0 && off.IndexOf("START") >= 0, "off");
            m.State = RunState.Ready;
            string ready = Screen(m, 80, 25);
            Check(ready.IndexOf("READY") >= 0 && ready.IndexOf("STOP") >= 0 && ready.IndexOf("administrator") >= 0, "ready");
            m.State = RunState.Running;
            Check(Screen(m, 80, 25).IndexOf("RUNNING") >= 0, "running");
            m.Capturing = m.Focus = Item.HoldKey;
            string capture = Screen(m, 80, 25);
            Check(capture.IndexOf("Press a key") >= 0 && capture.IndexOf("Press the new key for Hold down") >= 0, "capture");
            m.Message = "Something is wrong."; m.Bad = true;
            for (int h = 3; h < 40; h++) Check(Screen(m, 60, h).IndexOf(m.Message) >= 0, "message visible at height " + h);
            m.Message = new string('x', 500);
            Draw(m, 80, 25, "long message");
            m.Settings.PlayKey = 0xAB; // BrowserFavorites, the longest name
            m.Settings.HoldKey = 0xA1; m.Settings.QuitKey = 0xA5; m.Message = null; m.Capturing = Item.None; m.Settings.Toggle = true;
            Check(Screen(m, 80, 25).IndexOf("BrowserFavorites") >= 0, "long key name");
        }

        static int Main() {
            Sizes();
            Regions(80, 25); Regions(80, 20); Regions(120, 30); Regions(200, 60); Regions(44, 25); Regions(60, 24);
            States();
            Console.WriteLine("ViewTests: " + total + " checks, " + failed + " failed");
            return failed == 0 ? 0 : 1;
        }
    }
}

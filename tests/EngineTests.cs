using System;
using System.IO;

namespace AutoRunW {
    public class EngineTests {
        const int W = 0x57, E = 0x45, F10 = 0x79, End = 0x23, Enter = 0x0D, LShift = 0xA0, RShift = 0xA1;
        static int passed, failed;

        static void Check(string what, bool ok) {
            if (ok) { passed++; return; }
            failed++;
            Console.WriteLine("FAIL  " + what);
        }
        static void Same(string what, object expected, object actual) {
            Check(what + ": expected " + expected + ", got " + actual, Equals(expected, actual));
        }

        // What the program would send now, for example "+57" or "-57 +45".
        static string Sent(Engine e) {
            string log = "";
            int vk; bool down;
            while (e.Next(out vk, out down)) log += (log == "" ? "" : " ") + (down ? "+" : "-") + vk.ToString("X2");
            return log;
        }
        static Engine Ready(Settings s, bool held) { var e = new Engine(s); e.Arm(held); return e; }
        static Engine Running(Settings s) {
            var e = Ready(s, false);
            e.OnKey(F10, true, false); e.OnKey(F10, false, false); Sent(e);
            return e;
        }
        static Effect Down(Engine e, int vk) { return e.OnKey(vk, true, false); }
        static Effect Up(Engine e, int vk) { return e.OnKey(vk, false, false); }
        static bool Has(Effect fx, Effect flag) { return (fx & flag) != 0; }

        public static int Main() {
            Basics(); PhysicalHold(); LeavingRunning(); Races(); Rebinding(); Capture(); Modifiers(); Numpad(); RandomPlay();
            SettingsFile(); KeyNames();
            Console.WriteLine("EngineTests: " + passed + " passed, " + failed + " failed");
            return failed == 0 ? 0 : 1;
        }

        static void Basics() {
            var s = new Settings { Sound = true };
            var e = new Engine(s);
            Same("starts off", RunState.Off, e.State);
            Check("no hook when off", !e.NeedsHook);
            Same("off lets the play key through", Effect.None, Down(e, F10));
            Same("off does not run", RunState.Off, e.State);
            Check("arm reports a change", Has(e.Arm(false), Effect.Changed));
            Same("armed", RunState.Ready, e.State);
            Check("hook when armed", e.NeedsHook);
            Same("other keys pass", Effect.None, Down(e, 0x41));

            Same("play", Effect.Swallow | Effect.Work | Effect.Changed | Effect.BeepHigh, Down(e, F10));
            Same("runs", RunState.Running, e.State);
            Same("holds W", "+57", Sent(e));
            Same("holds W once", "", Sent(e));
            Same("play repeat is only swallowed", Effect.Swallow, Down(e, F10));
            Same("play up is swallowed", Effect.Swallow, Up(e, F10));
            Same("play up without a down passes", Effect.None, Up(e, F10));

            var fx = Down(e, F10);
            Check("play again without toggle keeps running", e.State == RunState.Running && Has(fx, Effect.Swallow));
            Same("play again presses again", "+57", Sent(e));
            Up(e, F10);

            Same("W pauses and reaches the game", Effect.Work | Effect.Changed | Effect.BeepLow, Down(e, W));
            Same("paused", RunState.Ready, e.State);
            Same("no release, the user holds it", "", Sent(e));
            Same("W up passes", Effect.None, Up(e, W));

            foreach (int vk in new[] { F10, End }) {
                e = Ready(new Settings(), false);
                Same("held since before Start " + vk, Effect.None, e.OnKey(vk, true, true));
                Same("its release passes " + vk, Effect.None, Up(e, vk));
                Same("no run and no quit " + vk, RunState.Ready, e.State);
            }

            e = Ready(s, false);
            s.Sound = false;
            e.Apply(s, false);
            Check("silent when sound is off", !Has(Down(e, F10), Effect.BeepHigh));
            Same("VK_PACKET is ignored", Effect.None, Down(e, 0xE7));
        }

        static void PhysicalHold() {
            var e = Ready(new Settings(), false);
            Down(e, W); Down(e, W);
            Down(e, F10); Up(e, F10);
            Same("runs while W is held", "+57", Sent(e));
            Same("W repeat does not pause", Effect.None, Down(e, W));
            Same("still running", RunState.Running, e.State);
            Same("letting go of W is swallowed", Effect.Swallow, Up(e, W));
            Down(e, W);
            Same("a new W press pauses", RunState.Ready, e.State);
            Same("and is not released", "", Sent(e));

            e = Ready(new Settings(), true);
            Down(e, F10); Sent(e);
            Down(e, W);
            Same("W held before arming is a repeat", RunState.Running, e.State);

            e = Ready(new Settings(), true);
            e.HoldKeyIsUp();
            Down(e, F10); Sent(e); Down(e, W);
            Same("a missed W up can be corrected", RunState.Ready, e.State);
        }

        static void LeavingRunning() {
            var toggle = new Settings { Toggle = true, FocusPause = true };
            var e = Running(toggle);
            Down(e, F10);
            Same("toggle pauses", RunState.Ready, e.State);
            Same("toggle releases", "-57", Sent(e));

            e = Running(toggle);
            Check("focus change pauses", Has(e.FocusLost(), Effect.Changed) && e.State == RunState.Ready);
            Same("focus change releases", "-57", Sent(e));
            Same("focus change when ready does nothing", Effect.None, e.FocusLost());
            Same("focus option off", Effect.None, Running(new Settings()).FocusLost());

            e = Running(toggle);
            e.Disarm();
            Same("stop", RunState.Off, e.State);
            Same("stop releases", "-57", Sent(e));
            Same("stop twice", Effect.None, e.Disarm());

            e = Running(toggle);
            var fx = Down(e, End);
            Check("quit passes to the game", Has(fx, Effect.Quit) && !Has(fx, Effect.Swallow));
            Same("quit releases", "-57", Sent(e));
            Check("quit from ready", Has(Down(Ready(toggle, false), End), Effect.Quit));
            Check("quit ignored when off", !Has(Down(new Engine(toggle), End), Effect.Quit));

            e = Ready(toggle, true);
            Down(e, F10); Up(e, F10); Sent(e);
            Down(e, F10);
            Same("no release while the user holds W (toggle)", "", Sent(e));
            Same("his own up then passes", Effect.None, Up(e, W));

            e = Ready(toggle, true);
            Down(e, F10); Sent(e); e.Disarm();
            Same("no release while the user holds W (stop)", "", Sent(e));
        }

        static void Races() {
            var e = Ready(new Settings(), false);
            Down(e, F10); Down(e, W);
            Same("play then W before the press was sent", "", Sent(e));

            e = Ready(new Settings { Toggle = true }, false);
            Down(e, F10); Up(e, F10); Down(e, F10); Up(e, F10);
            Same("play then toggle before the press was sent", "", Sent(e));

            e = Running(new Settings { Toggle = true });
            Down(e, F10); Down(e, W);
            Same("W pressed before the release was sent", "", Sent(e));

            e = Ready(new Settings { Toggle = true }, true);
            Down(e, F10); Up(e, F10); Up(e, W); Down(e, F10);
            Same("a swallowed W up is made good even if nothing was sent yet", "-57", Sent(e));

            e = Running(new Settings());
            Down(e, End); Down(e, W);
            Same("W pressed right after quit", "", Sent(e));

            e = Running(new Settings { Toggle = true });
            Down(e, F10); Up(e, F10); Down(e, F10);
            Same("pause and play before the release was sent", "+57", Sent(e));
        }

        static void Rebinding() {
            var e = Running(new Settings());
            Check("hold key change pauses", Has(e.Apply(new Settings { HoldKey = E }, false), Effect.Changed));
            Same("ready after the change", RunState.Ready, e.State);
            Same("the old key is released", "-57", Sent(e));
            Down(e, F10);
            Same("the new key is held", "+45", Sent(e));
            Same("W is now an ordinary key", Effect.None, Down(e, W));
            Down(e, E);
            Same("E pauses", RunState.Ready, e.State);

            e = Running(new Settings());
            e.Apply(new Settings { PlayKey = 0x78 }, false);
            Same("play key change keeps running", RunState.Running, e.State);
            Same("and sends nothing", "", Sent(e));
            Same("old play key passes", Effect.None, Down(e, F10));
            Check("new play key works", Has(Down(e, 0x78), Effect.Swallow));

            e = Ready(new Settings(), false);
            e.Apply(new Settings { HoldKey = E }, true);
            Down(e, F10); Down(e, E);
            Same("new hold key was already held", RunState.Running, e.State);

            var mine = new Settings();
            e = Ready(mine, false);
            mine.PlayKey = 0x78;
            Check("the engine has its own copy", Has(Down(e, F10), Effect.Swallow));
        }

        static void Capture() {
            var e = new Engine(new Settings());
            e.BeginCapture(Enter);
            Check("hook while capturing", e.NeedsHook);
            Same("the opening key repeats", Effect.Swallow, Down(e, Enter));
            Same("the opening key is let go", Effect.None, Up(e, Enter));
            Same("a key that was already down is skipped", Effect.Swallow, e.OnKey(0x41, true, true));
            Same("ups pass", Effect.None, Up(e, 0x41));
            Same("captured", Effect.Swallow | Effect.Work | Effect.Changed | Effect.Captured, Down(e, 0x78));
            Same("captured key", 0x78, e.Captured);
            Check("hook stays until the key is up", e.NeedsHook);
            Same("captured key repeats", Effect.Swallow, Down(e, 0x78));
            Same("other keys pass again", Effect.None, Down(e, 0x41));
            Same("captured key up", Effect.Swallow | Effect.Work, Up(e, 0x78));
            Check("hook not needed any more", !e.NeedsHook);

            e.BeginCapture(0); Down(e, Enter);
            Same("Enter can be captured when it was let go", Enter, e.Captured);
            Up(e, Enter);
            e.BeginCapture(0); e.CancelCapture();
            Check("cancel", !e.NeedsHook && Down(e, 0x41) == Effect.None);

            e = Running(new Settings());
            foreach (int vk in new[] { F10, W, End }) {
                e.BeginCapture(0);
                var fx = e.OnKey(vk, true, vk == W);
                Check("captured while running " + vk, Has(fx, Effect.Captured) && !Has(fx, Effect.Quit) && e.Captured == vk);
                Down(e, vk); Up(e, vk);
                Same("still running " + vk, RunState.Running, e.State);
                Same("nothing sent " + vk, "", Sent(e));
            }

            e = Ready(new Settings(), false);
            e.BeginCapture(0); Down(e, 0x78);
            e.Apply(new Settings { PlayKey = 0x78 }, false);
            Down(e, 0x78);
            Same("the new play key does not start while still held", RunState.Ready, e.State);
            Up(e, 0x78); Down(e, 0x78);
            Same("and starts on the next press", RunState.Running, e.State);

            e = new Engine(new Settings());
            e.BeginCapture(0); e.Arm(false); e.Disarm();
            Check("arm and stop while capturing", e.NeedsHook && Has(Down(e, 0x41), Effect.Captured));
            e.Stop();
            Check("shutdown needs no hook", !e.NeedsHook && e.State == RunState.Off);
        }

        static void Modifiers() {
            var e = Ready(new Settings { PlayKey = 0x10 }, false);
            Check("Shift means left shift", Has(Down(e, LShift), Effect.Swallow));
            Up(e, LShift);
            Check("Shift means right shift", Has(Down(e, RShift), Effect.Swallow));
            e = Ready(new Settings { PlayKey = LShift }, false);
            Same("left shift is not right shift", Effect.None, Down(e, RShift));
            Check("Ctrl", Keys.Same(0x11, 0xA3) && Keys.Same(0xA2, 0x11) && !Keys.Same(0x11, 0xA4));
            Check("Alt", Keys.Same(0x12, 0xA4) && Keys.Same(0x12, 0xA5) && !Keys.Same(0x12, 0xA6));
        }

        static void Numpad() {
            Same("numpad 0 without NumLock", 0x60, Engine.Normalize(0x2D, 0x52, false));
            Same("Insert", 0x2D, Engine.Normalize(0x2D, 0x52, true));
            Same("numpad 0", 0x60, Engine.Normalize(0x60, 0x52, false));
            Same("numpad 5 without NumLock", 0x65, Engine.Normalize(0x0C, 0x4C, false));
            Same("numpad 7 without NumLock", 0x67, Engine.Normalize(0x24, 0x47, false));
            Same("numpad dot without NumLock", 0x6E, Engine.Normalize(0x2E, 0x53, false));
            Same("numpad minus", 0x6D, Engine.Normalize(0x6D, 0x4A, false));
            Same("numpad plus", 0x6B, Engine.Normalize(0x6B, 0x4E, false));
            Same("sent by a program without a scan code", 0x26, Engine.Normalize(0x26, 0, false));
            Same("W", W, Engine.Normalize(W, 0x11, false));
        }

        // Random input against a small model of Windows. Whatever happens, a key is down for the game
        // exactly when the user holds it or the program is running with it.
        static void RandomPlay() {
            var r = new Random(12345);
            int[] keys = { W, W, W, E, F10, F10, End, 0x41 };
            for (int round = 0; round < 20000; round++) {
                var s = new Settings { Toggle = r.Next(2) == 0, FocusPause = r.Next(2) == 0 };
                var e = new Engine(s);
                bool[] down = new bool[256], finger = new bool[256], seen = new bool[256];
                bool hooked = false;
                string log = "";
                for (int step = 0; step < 60; step++) {
                    int what = r.Next(20), vk = keys[r.Next(keys.Length)];
                    if (what < 12) {
                        bool press = finger[vk] ? r.Next(3) == 0 : true;   // press, repeat or let go
                        log += (press ? " +" : " -") + vk.ToString("X2");
                        var fx = hooked ? e.OnKey(vk, press, down[vk]) : Effect.None;
                        finger[vk] = press;
                        if ((fx & Effect.Swallow) == 0) down[vk] = seen[vk] = press;
                        else if (!press) seen[vk] = false;
                        if (r.Next(3) == 0) continue;   // the posted message comes later
                    }
                    Deliver(e, down);   // commands queue behind earlier posted messages
                    if (what == 12 || what == 13) { log += " arm"; e.Arm(down[s.HoldKey]); }
                    else if (what == 14) { log += " stop"; e.Disarm(); }
                    else if (what == 15) { log += " focus"; e.FocusLost(); }
                    else if (what == 16) { log += " capture"; e.BeginCapture(0); }
                    else if (what == 17) { log += " cancel"; e.CancelCapture(); }
                    else if (what == 18) { log += " rebind"; s.HoldKey = s.HoldKey == W ? E : W; e.Apply(s, down[s.HoldKey]); }
                    Deliver(e, down);
                    hooked = e.NeedsHook;
                    foreach (int k in new[] { F10, End, 0x41 })
                        if (down[k] && !finger[k]) { Check("random play, key " + k.ToString("X2") + " is stuck after" + log, false); return; }
                    foreach (int k in new[] { W, E }) {
                        bool want = seen[k] || (e.State == RunState.Running && s.HoldKey == k);
                        if (down[k] != want) { Check("random play, key " + k.ToString("X2") + " should be " + want + " after" + log, false); return; }
                    }
                }
            }
            Check("random play", true);
        }
        static void Deliver(Engine e, bool[] down) {
            int vk; bool press;
            while (e.Next(out vk, out press)) down[vk] = press;
        }

        static void SettingsFile() {
            string path = Path.GetTempFileName();
            try {
                var a = new Settings { PlayKey = 0x60, HoldKey = LShift, QuitKey = 0xC0, Sound = true, Toggle = true, FocusPause = true, AutoReady = true, Accent = 5 };
                Check("save", a.Save(path));
                var b = Settings.Load(path);
                Check("round trip", b.PlayKey == 0x60 && b.HoldKey == LShift && b.QuitKey == 0xC0 && b.Sound && b.Toggle && b.FocusPause && b.AutoReady && b.Accent == 5);

                b = Read(path, "PlayKey=Nonsense", "HoldKey=", "QuitKey=Enter", "Sound=maybe", "Accent=6", "noise", "=x", "Toggle = TRUE ");
                Check("bad values keep the defaults", b.PlayKey == F10 && b.HoldKey == W && b.QuitKey == End && !b.Sound && b.Accent == 0);
                Check("spaces and case are fine", b.Toggle);
                Same("negative colour", 0, Read(path, "Accent=-1").Accent);

                b = Read(path, "PlayKey=Q", "HoldKey=Q");
                Check("same key twice resets the keys", b.PlayKey == F10 && b.HoldKey == W && b.QuitKey == End);
                b = Read(path, "PlayKey=Shift", "HoldKey=LeftShift");
                Check("Shift and LeftShift are the same key", b.PlayKey == F10 && b.HoldKey == W);
                b = Read(path, "PlayKey=Ctrl", "HoldKey=Shift", "QuitKey=Alt");
                Check("plain modifiers become the left ones", b.PlayKey == 0xA2 && b.HoldKey == LShift && b.QuitKey == 0xA4);
                b = Read(path, "PlayKey=RightShift", "HoldKey=LeftShift");
                Check("left and right shift are two keys", b.PlayKey == RShift && b.HoldKey == LShift);

                Same("missing file", F10, Settings.Load(path + ".none").PlayKey);
                Check("save to a bad path", !new Settings().Save(Path.Combine(path, "x", "y")));
            } finally { File.Delete(path); }
        }
        static Settings Read(string path, params string[] lines) { File.WriteAllLines(path, lines); return Settings.Load(path); }

        static void KeyNames() {
            for (int vk = 1; vk < 255; vk++) {
                int back;
                Check("name of " + vk.ToString("X2"), Keys.TryParse(Keys.ToText(vk), out back) && back == vk);
                Check("display of " + vk.ToString("X2"), !string.IsNullOrEmpty(Keys.Display(vk)));
            }
            Name("NumPad0", 0x60); Name("F9", 0x78); Name("Home", 0x24); Name("Insert", 0x2D); Name("q", 0x51); Name("D1", 0x31); Name("oem3", 0xC0);
            foreach (var bad in new[] { null, "", "0", "121", "+65", "-1", "A,B", "0x", "0x0", "0xFF", "0xFFFFFFFF", "0xZZ", "Nope" }) {
                int vk;
                Check("not a key: " + bad, !Keys.TryParse(bad, out vk));
            }
            Check("Enter, Esc and Windows are refused", Keys.WhyNotAllowed(Enter) != null && Keys.WhyNotAllowed(0x1B) != null && Keys.WhyNotAllowed(0x5B) != null);
            Check("mouse buttons and VK_PACKET are refused", Keys.WhyNotAllowed(1) != null && Keys.WhyNotAllowed(0xE7) != null);
            Check("normal keys are allowed", Keys.WhyNotAllowed(W) == null && Keys.WhyNotAllowed(LShift) == null);
        }
        static void Name(string text, int vk) {
            int got;
            Keys.TryParse(text, out got);
            Same("key " + text, vk, got);
        }
    }
}

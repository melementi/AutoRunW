using System;
using System.Runtime.InteropServices;
using System.Text;

namespace AutoRunW {
    // Console input and output around View. Sleeps until there is input or Runner reports a change.
    public static class Tui {
        [StructLayout(LayoutKind.Sequential)] struct Coord { public short X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct Rect { public short Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct BufferInfo { public Coord Size, Cursor; public ushort Attributes; public Rect Window; public Coord Max; }
        // One layout for the whole INPUT_RECORD union.
        [StructLayout(LayoutKind.Explicit, Size = 20)] struct Record {
            [FieldOffset(0)] public ushort Type;
            [FieldOffset(4)] public int Down;            // key: pressed, focus: gained
            [FieldOffset(10)] public ushort Vk;
            [FieldOffset(12)] public ushort Scan;
            [FieldOffset(16)] public uint KeyState;
            [FieldOffset(4)] public Coord Mouse;
            [FieldOffset(8)] public int Buttons;         // high word: wheel
            [FieldOffset(16)] public uint MouseFlags;
        }
        const int KeyEvent = 1, MouseEvent = 2, SizeEvent = 4, FocusEvent = 16;

        [DllImport("kernel32.dll")] static extern IntPtr GetStdHandle(int id);
        [DllImport("kernel32.dll")] static extern bool GetConsoleMode(IntPtr h, out uint mode);
        [DllImport("kernel32.dll")] static extern bool SetConsoleMode(IntPtr h, uint mode);
        [DllImport("kernel32.dll")] static extern bool GetConsoleScreenBufferInfo(IntPtr h, out BufferInfo info);
        [DllImport("kernel32.dll")] static extern bool GetNumberOfConsoleInputEvents(IntPtr h, out uint n);
        [DllImport("kernel32.dll", EntryPoint = "ReadConsoleInputW")] static extern bool ReadConsoleInput(IntPtr h, [Out] Record[] r, uint n, out uint read);
        [DllImport("kernel32.dll", EntryPoint = "WriteConsoleW", CharSet = CharSet.Unicode)] static extern bool WriteConsole(IntPtr h, string s, int n, out int written, IntPtr zero);
        [DllImport("kernel32.dll")] static extern uint WaitForMultipleObjects(uint n, IntPtr[] handles, bool all, uint ms);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr p, IntPtr min, IntPtr max);

        static IntPtr input, output;
        static Settings settings;
        static string path, message;
        static bool bad, dirty, quit;
        static readonly Model model = new Model();
        static Frame frame;
        static string[] shown;      // rows on the screen now, null = draw everything
        static BufferInfo info;
        static int buttons, heldVk; // to tell new presses from held ones

        public static void Run(Settings s, string settingsPath) {
            uint inMode, outMode;
            input = GetStdHandle(-10);
            output = GetStdHandle(-11);
            if (!GetConsoleMode(input, out inMode) || !GetConsoleMode(output, out outMode)) {
                Console.WriteLine("AutoRun W needs its own console window.");
                return;
            }
            // 7 = processed output, wrap at the end of the line, VT codes
            if (!SetConsoleMode(output, 7)) {
                Program.Tell("This window cannot show AutoRun W. Right-click its title bar, choose Properties, untick \"Use legacy console\" and start it again.", true);
                return;
            }
            settings = model.Settings = s;
            path = settingsPath;
            message = null; bad = quit = false; buttons = heldVk = 0;
            model.Focus = Item.Start; model.Hover = model.Capturing = Item.None;
            try {
                // Extended flags without quick edit, so that clicks reach us instead of selecting text; mouse and window
                // input; no processed input, so that Ctrl+C arrives as a key.
                SetConsoleMode(input, 0x80 | 0x10 | 0x08);
                Write("\x1b[?1049h\x1b[?25l\x1b[?7l");
                shown = null;
                Draw();
                GC.Collect(); // most of the memory was only needed for starting
                SetProcessWorkingSetSize(GetCurrentProcess(), (IntPtr)(-1), (IntPtr)(-1));
                Loop();
            } finally {
                if (model.Capturing != Item.None) Runner.CancelCapture();
                Write("\x1b[0m\x1b[?7h\x1b[?25h\x1b[?1049l");
                SetConsoleMode(output, outMode);
                SetConsoleMode(input, inMode | 0x80); // the flag is needed to turn quick edit back on
            }
        }

        static void Loop() {
            var handles = new[] { input, Runner.Changed.SafeWaitHandle.DangerousGetHandle() };
            var records = new Record[64];
            while (!quit) {
                uint which = WaitForMultipleObjects(2, handles, false, 0xFFFFFFFF), n;
                if (which > 1) return; // the console is gone
                dirty = false;
                if (!GetConsoleScreenBufferInfo(output, out info)) return;
                while (!quit) {
                    if (!GetNumberOfConsoleInputEvents(input, out n)) return;
                    if (n == 0) break;
                    if (!ReadConsoleInput(input, records, (uint)records.Length, out n)) return;
                    for (int i = 0; i < n && !quit; i++) Handle(ref records[i]);
                }
                // After the input: keys pressed before the captured one still belong to the capture.
                // Asked for each time, because steady mouse input would keep Changed from being reported.
                if (which == 1 || Runner.Changed.WaitOne(0)) OnChanged();
                if (dirty && !quit) Draw();
            }
        }

        static void OnChanged() {
            dirty = true;
            if (Runner.QuitRequested) { quit = true; return; }
            int vk = Runner.TakeCaptured();
            if (model.Capturing == Item.None) return;
            if (vk != 0) Captured(vk);
            else if (Runner.Error != null) StopCapture();
        }

        static void Handle(ref Record r) {
            if (r.Type == MouseEvent) OnMouse(ref r);
            else if (r.Type == KeyEvent) {
                if (r.Down == 0) { if (r.Vk == heldVk) heldVk = 0; return; }
                bool repeat = r.Vk == heldVk;
                heldVk = r.Vk;
                OnKey(r.Vk, Engine.Normalize(r.Vk, r.Scan, (r.KeyState & 0x100) != 0), r.KeyState, repeat);
            } else if (r.Type == SizeEvent) { shown = null; dirty = true; }
            else if (r.Type == FocusEvent && r.Down == 0) {
                heldVk = buttons = 0;
                StopCapture();
                Hover(Item.None);
            }
        }

        static void OnMouse(ref Record r) {
            var hit = frame.At(r.Mouse.X - info.Window.Left, r.Mouse.Y - info.Window.Top);
            if (r.MouseFlags == 4) { if (model.Capturing == Item.None) Move(r.Buttons > 0 ? -1 : 1); return; }
            Hover(hit.Item);
            bool click = (r.Buttons & 1) != 0 && (buttons & 1) == 0;
            buttons = r.Buttons;
            if (!click || (hit.Item == model.Capturing && hit.Item != Item.None)) return;
            StopCapture();
            if (hit.Item == Item.None) return;
            Focus(hit.Item);
            if (hit.Part > 0) { settings.Accent = hit.Part - 1; Save(); }
            else Activate(hit.Item, 0);
        }

        static void OnKey(int vk, int bound, uint state, bool repeat) {
            // The key held for the user, and his own game keys, also arrive here when this window is in front.
            // bound: the same key, but numpad keys keep their name when NumLock is off.
            if (Runner.State != RunState.Off && (Keys.Same(settings.HoldKey, bound) || Keys.Same(settings.PlayKey, bound) || Keys.Same(settings.QuitKey, bound))) return;
            if (vk == 'C' && (state & 0x0C) != 0 && (state & 3) == 0) { quit = true; return; } // Alt: AltGr+C is a letter
            if (model.Capturing != Item.None) { if (vk == 0x1B) StopCapture(); return; } // the hook reports the key
            bool shift = (state & 0x10) != 0;
            switch (vk) {
                case 0x09: Move(shift ? -1 : 1); break;
                case 0x26: Move(-1); break;
                case 0x28: Move(1); break;
                case 0x25: Side(-1); break;
                case 0x27: Side(1); break;
                case 0x0D: case 0x20: if (!repeat) Activate(model.Focus, vk); break;
                case 0x1B: Say(null, false); break;
                default:
                    if (Keys.Same(settings.PlayKey, bound)) Say("Choose Start first. " + Keys.Display(bound) + " then works in your game.", false);
                    break;
            }
        }

        static void Say(string text, bool isBad) { message = text; bad = isBad; dirty = true; }
        static void Hover(Item i) { if (model.Hover != i) { model.Hover = i; dirty = true; } }
        static void Focus(Item i) { model.Focus = i; Say(null, false); }
        static void Move(int step) {
            int n = (int)Item.Exit;
            Focus((Item)(((int)model.Focus - 1 + step + n) % n + 1));
        }

        static void Side(int step) {
            var i = model.Focus;
            if (i >= Item.Sound && i <= Item.AutoReady) { if (View.IsOn(i, settings) != step > 0) Activate(i, 0); }
            else if (i == Item.Accent) Accent(step);
            else if (i == Item.Reset && step > 0) Focus(Item.Exit);
            else if (i == Item.Exit && step < 0) Focus(Item.Reset);
        }

        static void Accent(int step) {
            settings.Accent = (settings.Accent + step + Settings.AccentCount) % Settings.AccentCount;
            Save();
        }

        // vk: the key that did it, 0 for the mouse.
        static void Activate(Item i, int vk) {
            Say(null, false);
            switch (i) {
                case Item.Start: if (Runner.State == RunState.Off) Runner.Arm(); else Runner.Disarm(); return;
                case Item.Exit: quit = true; return;
                case Item.PlayKey: case Item.HoldKey: case Item.QuitKey:
                    model.Capturing = i;
                    Runner.BeginCapture(vk);
                    return;
                case Item.Sound: settings.Sound = !settings.Sound; break;
                case Item.Toggle: settings.Toggle = !settings.Toggle; break;
                case Item.FocusPause: settings.FocusPause = !settings.FocusPause; break;
                case Item.AutoReady: settings.AutoReady = !settings.AutoReady; break;
                case Item.Accent: Accent(1); return;
                case Item.Reset: settings = model.Settings = new Settings(); Say("Everything is back to the defaults.", false); break;
            }
            Save();
        }

        static void StopCapture() {
            if (model.Capturing == Item.None) return;
            model.Capturing = Item.None;
            Runner.CancelCapture();
            Say(null, false);
        }

        static void Captured(int vk) {
            var item = model.Capturing;
            if (vk == 0x1B) { StopCapture(); return; }
            string why = Keys.WhyNotAllowed(vk);
            for (var i = Item.PlayKey; i <= Item.QuitKey && why == null; i++)
                if (i != item && Keys.Same(View.KeyOf(i, settings), vk)) why = Keys.Display(vk) + " is already used by " + View.Name(i);
            if (why != null) {
                Say(why + ". Press another key.", true);
                Runner.BeginCapture(0); // Runner itself waits until the refused key is let go
                return;
            }
            model.Capturing = Item.None;
            if (item == Item.PlayKey) settings.PlayKey = vk;
            else if (item == Item.HoldKey) settings.HoldKey = vk;
            else settings.QuitKey = vk;
            string name = Keys.Display(vk);
            Say(View.Name(item) + " is now " + name + "." + (item == Item.PlayKey && Keys.Types(vk) ? " It cannot be typed while AutoRun W is ready." : ""), false);
            Save();
        }

        static void Save() {
            dirty = true;
            Runner.Apply(settings);
            if (!settings.Save(path)) Say("Could not save the settings. They only last until you close AutoRun W.", true);
        }

        static void Draw() {
            if (!GetConsoleScreenBufferInfo(output, out info)) return;
            string error = Runner.Error;
            model.State = Runner.State;
            model.Message = error ?? message;
            model.Bad = error != null || bad;
            frame = View.Render(model, info.Window.Right - info.Window.Left + 1, info.Window.Bottom - info.Window.Top + 1);
            var rows = frame.Rows;
            if (shown == null || shown.Length != rows.Length) shown = new string[rows.Length];
            var b = new StringBuilder();
            for (int i = 0; i < rows.Length; i++)
                if (rows[i] != shown[i]) b.Append("\x1b[").Append(i + 1).Append(";1H").Append(rows[i]);
            shown = rows;
            if (b.Length > 0) Write(b.ToString());
        }

        static void Write(string s) {
            int written;
            WriteConsole(output, s, s.Length, out written, IntPtr.Zero);
        }
    }
}

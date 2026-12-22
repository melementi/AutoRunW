// Drives the real AutoRunW.exe: reads its console, clicks and types into it, and watches the W key.
// A separate exe (stdout is a pipe) so it can detach from its own console and attach to the program's.
// usage: driver.exe <folder with AutoRunW.exe> <screenshot folder> <v1 script or "">
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

static class Driver {
    const int W = 0x57, F9 = 0x78, F10 = 0x79, End = 0x23, Enter = 0x0D, Escape = 0x1B;
    // A settings row is its name, a wide gap, then the value.
    const string PlayRow = @"\bPlay\s{3,}", SoundRow = @"\bSound\s{3,}", QuitRow = @"\bQuit\s{3,}";

    [StructLayout(LayoutKind.Sequential)] struct COORD { public short X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct SMALL_RECT { public short Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct CSBI {
        public COORD Size, Cursor; public ushort Attributes; public SMALL_RECT Window; public COORD MaxWindow;
    }
    [StructLayout(LayoutKind.Sequential)] struct KEY_EVENT_RECORD {
        public int Down; public ushort Repeat, Vk, Scan, Char; public uint Control;
    }
    [StructLayout(LayoutKind.Sequential)] struct MOUSE_EVENT_RECORD {
        public COORD Position; public uint Buttons, Control, Flags;
    }
    [StructLayout(LayoutKind.Explicit)] struct INPUT_RECORD {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(4)] public KEY_EVENT_RECORD Key;
        [FieldOffset(4)] public MOUSE_EVENT_RECORD Mouse;
    }
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT {
        public int dx, dy; public uint data, flags, time; public IntPtr extra;
    }
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT {
        public ushort vk, scan; public uint flags, time; public IntPtr extra;
    }
    [StructLayout(LayoutKind.Explicit)] struct INPUTUNION {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public INPUTUNION u; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("kernel32.dll", SetLastError = true)] static extern bool AttachConsole(uint pid);
    [DllImport("kernel32.dll")] static extern bool FreeConsole();
    [DllImport("kernel32.dll")] static extern IntPtr GetConsoleWindow();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr sec, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern bool GetConsoleScreenBufferInfo(IntPtr h, out CSBI info);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern bool ReadConsoleOutputCharacterW(IntPtr h, [Out] char[] chars, uint length, COORD at, out uint read);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool WriteConsoleInputW(IntPtr h, INPUT_RECORD[] records, uint length, out uint written);
    [DllImport("kernel32.dll")] static extern bool GetConsoleMode(IntPtr h, out uint mode);
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, uint flags);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

    static TextWriter log;
    static string dir, exe, ini, shots;
    static Process app;   // the program currently attached to

    static int Main(string[] args) {
        log = Console.Out;   // taken before any console change
        log.WriteLine("End to end test");
        dir = args[0]; shots = args[1];
        string v1 = args.Length > 2 ? args[2] : "";
        exe = Path.Combine(dir, "AutoRunW.exe");
        ini = Path.Combine(dir, "settings.ini");
        Directory.CreateDirectory(shots);
        SetProcessDPIAware();
        try {
            Scenarios();
            if (v1.Length > 0) MeasureV1(v1);
            log.WriteLine("All checks passed.");
            return 0;
        } catch (Exception e) {
            log.WriteLine("FAILED: " + e.Message);
            log.WriteLine("W is " + (IsDown(W) ? "down" : "up") + ", program " + (app == null || app.HasExited ? "not running" : "running"));
            log.WriteLine("---- screen ----");
            foreach (var row in Screen()) log.WriteLine(row);
            log.WriteLine("----------------");
            log.WriteLine("settings.ini: " + ReadIni().Replace("\r\n", " | "));
            log.WriteLine(e.StackTrace);
            return 1;
        } finally {
            log.Flush();
            KeyUp(W);
            FreeConsole();
            foreach (var p in Process.GetProcessesByName("AutoRunW")) Kill(p);
        }
    }

    static void Scenarios() {
        File.Delete(ini);
        KeyUp(W);

        Launch();
        WaitText("START");
        CheckMouseMode();
        Shot("off.png");
        Check(!IsDown(W), "W is up at start");
        Tap(F10);
        Stays(delegate { return !IsDown(W); }, 500, "play key does nothing while Off");

        Click(@"START");
        WaitText("READY");
        Step("click START gives READY");

        Tap(F10);
        Wait(delegate { return IsDown(W) && Has("RUNNING"); }, "F10 holds W and shows RUNNING");
        Shot("running.png");

        Tap(W);
        Wait(delegate { return !IsDown(W) && !Has("RUNNING"); }, "tapping W pauses and releases");

        KeyDown(W);
        Wait(delegate { return IsDown(W); }, "user holds W");
        Tap(F10);
        Wait(delegate { return Has("RUNNING"); }, "F10 while W is held gives RUNNING");
        KeyUp(W);
        Stays(delegate { return IsDown(W) && Has("RUNNING"); }, 500, "W stays down after the user lets go");

        Bind(QuitRow, W);
        Wait(delegate { return Has("already used"); }, "binding Quit to W is refused");
        Tap(W);
        Stays(delegate { return IsDown(W) && Has("RUNNING"); }, 500, "refused twice, still running");
        Tap(Escape);
        Wait(delegate { return !Has("Press a key"); }, "Esc cancels");

        Click(@"STOP");
        Wait(delegate { return Has("START") && !IsDown(W); }, "stopped");
        KeyDown(F10);
        Wait(delegate { return IsDown(F10); }, "user holds F10");
        Click(@"START");
        WaitText("READY");
        KeyDown(F10);   // auto-repeat
        Stays(delegate { return Has("READY") && !IsDown(W); }, 300, "F10 held since before START does not run");
        KeyUp(F10);
        Wait(delegate { return !IsDown(F10); }, "F10 is not stuck");
        Tap(F10);
        Wait(delegate { return IsDown(W) && Has("RUNNING"); }, "the next F10 runs");

        Click(@"STOP");
        Wait(delegate { return !IsDown(W) && Has("START"); }, "STOP releases W");

        Click(SoundRow);
        Wait(delegate { return IniHas("Sound", "on"); }, "clicking Sound saves Sound=on");

        Bind(PlayRow, F9);
        Wait(delegate { return IniHas("PlayKey", "F9") && HasMatch(PlayRow + @".*\bF9\b"); }, "play key rebound to F9");

        Bind(PlayRow, W);
        Stays(delegate { return IniHas("PlayKey", "F9"); }, 600, "a key used elsewhere is refused");
        if (Has("Press a key")) Tap(Escape);
        Wait(delegate { return HasMatch(PlayRow + @".*\bF9\b") && !IsDown(W); }, "screen still shows F9");

        Click(@"START");
        WaitText("READY");
        Tap(F9);
        Wait(delegate { return IsDown(W) && Has("RUNNING"); }, "new play key works");
        Tap(End);
        Wait(delegate { return app.HasExited; }, "quit key ends the program");
        Wait(delegate { return !IsDown(W); }, "quit key releases W");

        var clock = Stopwatch.StartNew();
        Launch();
        WaitText("START");
        log.WriteLine("v2 start to first screen: " + clock.ElapsedMilliseconds + " ms");
        PressConsoleKey(Enter, '\r');
        WaitText("READY");
        Step("Enter starts");
        MeasureV2();

        Tap(F9);
        Wait(delegate { return IsDown(W); }, "running before the window is closed");
        IntPtr window = GetConsoleWindow();
        FreeConsole();   // otherwise the close event reaches this process too
        PostMessage(window, 0x0010, IntPtr.Zero, IntPtr.Zero);
        Wait(delegate { return app.HasExited; }, "closing the window ends the program", 7000);
        Wait(delegate { return !IsDown(W); }, "closing the window releases W");

        Launch();
        WaitText("START");
        var second = Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = dir });
        bool gone = second.WaitForExit(3000);
        if (!gone) Kill(second);
        Check(gone, "second instance exits at once");
        Check(!app.HasExited, "first instance keeps running");
        Kill(app);
    }

    static void MeasureV2() {
        app.Refresh();
        TimeSpan before = app.TotalProcessorTime;
        Thread.Sleep(5000);
        app.Refresh();
        log.WriteLine("v2 idle CPU over 5 s (Ready): " + (app.TotalProcessorTime - before).TotalMilliseconds.ToString("0.0") + " ms");
        Memory("v2", app);
    }

    // The old version, for comparison. The first run compiles its dll, so the second one is measured.
    static void MeasureV1(string script) {
        try {
            for (int run = 0; run < 2; run++) {
                var old = new HashSet<int>();
                foreach (var p in Process.GetProcessesByName("powershell")) old.Add(p.Id);
                var clock = Stopwatch.StartNew();
                StartInConsole("powershell.exe -NoProfile -ExecutionPolicy Bypass -File \"" + script + "\"");
                app = null;
                Wait(delegate {
                    foreach (var p in Process.GetProcessesByName("powershell"))
                        if (!old.Contains(p.Id)) { app = p; return true; }
                    return false;
                }, null, 10000);
                Attach(app.Id);
                Wait(delegate { return Has("ENTER when ready"); }, null, 20000);
                long ms = clock.ElapsedMilliseconds;
                if (run == 1) {
                    log.WriteLine("v1 start to first screen: " + ms + " ms");
                    PressConsoleKey(Enter, '\r');
                    Wait(delegate { return Has("Ready. Press"); }, null, 10000);
                    Thread.Sleep(1000);
                    Memory("v1", app);
                }
                FreeConsole();
                Kill(app);
            }
        } catch (Exception e) {
            log.WriteLine("v1 could not be measured: " + e.Message);
            if (app != null) Kill(app);
        }
    }

    static void Memory(string name, Process p) {
        p.Refresh();
        log.WriteLine(name + " private bytes (Ready): " + (p.PrivateMemorySize64 / 1024) + " KB");
        log.WriteLine(name + " working set (Ready): " + (p.WorkingSet64 / 1024) + " KB");
    }

    // ---- processes and console ----

    static void StartInConsole(string commandLine) {
        FreeConsole();
        // ShellExecute, so the new console does not inherit this process's pipes.
        Process.Start(new ProcessStartInfo("conhost.exe", commandLine) { UseShellExecute = true, WorkingDirectory = dir });
    }

    static void Launch() {
        Wait(delegate { return Process.GetProcessesByName("AutoRunW").Length == 0; }, "no old instance left");
        StartInConsole("\"" + exe + "\"");
        app = null;
        Wait(delegate {
            var found = Process.GetProcessesByName("AutoRunW");
            if (found.Length > 0) app = found[0];
            return app != null;
        }, "AutoRunW.exe starts", 5000);
        Attach(app.Id);
    }

    static void Attach(int pid) {
        Wait(delegate { FreeConsole(); return AttachConsole((uint)pid); }, "attach to its console", 5000);
        SetForegroundWindow(GetConsoleWindow());
    }

    static void Kill(Process p) {
        try { if (!p.HasExited) { p.Kill(); p.WaitForExit(3000); } } catch (Exception) { }
    }

    static IntPtr Open(string name) {
        return CreateFileW(name, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
    }

    // The visible rows. CONOUT$ is opened each time: it names whichever buffer is active now.
    static List<string> Screen() {
        var rows = new List<string>();
        IntPtr h = Open("CONOUT$");
        CSBI info;
        if (GetConsoleScreenBufferInfo(h, out info)) {
            int width = info.Window.Right - info.Window.Left + 1;
            var chars = new char[width];
            for (int y = info.Window.Top; y <= info.Window.Bottom; y++) {
                uint read;
                var at = new COORD { X = info.Window.Left, Y = (short)y };
                ReadConsoleOutputCharacterW(h, chars, (uint)width, at, out read);
                rows.Add(new string(chars, 0, (int)read).TrimEnd());
            }
        }
        CloseHandle(h);
        return rows;
    }

    static bool Has(string text) {
        foreach (var row in Screen()) if (row.IndexOf(text, StringComparison.Ordinal) >= 0) return true;
        return false;
    }

    static bool HasMatch(string pattern) {
        foreach (var row in Screen()) if (Regex.IsMatch(row, pattern)) return true;
        return false;
    }

    static void CheckMouseMode() {
        IntPtr h = Open("CONIN$");
        uint mode = 0;
        Wait(delegate { return GetConsoleMode(h, out mode) && (mode & 0x10) != 0 && (mode & 0x40) == 0; },
             "mouse input on, quick edit off");
        CloseHandle(h);
    }

    static void Write(params INPUT_RECORD[] records) {
        IntPtr h = Open("CONIN$");
        uint written;
        bool ok = WriteConsoleInputW(h, records, (uint)records.Length, out written);
        CloseHandle(h);
        Check(ok, null);
    }

    // Left click on the last character of the match.
    static void Click(string pattern) {
        COORD at = new COORD();
        Wait(delegate {
            var rows = Screen();
            for (int y = 0; y < rows.Count; y++) {
                Match m = Regex.Match(rows[y], pattern);
                if (!m.Success) continue;
                at.X = (short)(m.Index + m.Length - 1);
                at.Y = (short)y;
                return true;
            }
            return false;
        }, "find " + pattern + " on screen");
        IntPtr h = Open("CONOUT$");
        CSBI info;
        GetConsoleScreenBufferInfo(h, out info);
        CloseHandle(h);
        at.X += info.Window.Left;
        at.Y += info.Window.Top;
        Mouse(at, 0, 1);   // move
        Mouse(at, 1, 0);   // press
        Thread.Sleep(40);
        Mouse(at, 0, 0);   // release
    }

    static void Mouse(COORD at, uint buttons, uint flags) {
        var r = new INPUT_RECORD { Type = 2 };
        r.Mouse = new MOUSE_EVENT_RECORD { Position = at, Buttons = buttons, Flags = flags };
        Write(r);
    }

    static void PressConsoleKey(int vk, char c) {
        var r = new INPUT_RECORD { Type = 1 };
        r.Key = new KEY_EVENT_RECORD { Down = 1, Repeat = 1, Vk = (ushort)vk, Scan = (ushort)MapVirtualKey((uint)vk, 0), Char = c };
        var up = r;
        up.Key.Down = 0;
        Write(r, up);
    }

    // Click a key button, wait for the screen to ask, then press the key for real.
    static void Bind(string pattern, int vk) {
        Click(pattern);
        Wait(delegate { return Has("Press a key"); }, "screen asks for a key");
        Thread.Sleep(100);
        Tap(vk);
    }

    // ---- keyboard, as the user (the hook sees these) ----

    static void Send(int vk, bool up) {
        var i = new INPUT { type = 1 };
        uint flags = up ? 2u : 0u;
        if (vk == End) flags |= 1;
        i.u.ki = new KEYBDINPUT { vk = (ushort)vk, scan = (ushort)MapVirtualKey((uint)vk, 0), flags = flags };
        uint sent = SendInput(1, new[] { i }, Marshal.SizeOf(typeof(INPUT)));
        if (sent != 1) throw new Exception("SendInput failed, error " + Marshal.GetLastWin32Error());
    }
    static void KeyDown(int vk) { Send(vk, false); }
    static void KeyUp(int vk) { Send(vk, true); }
    static void Tap(int vk) { KeyDown(vk); Thread.Sleep(30); KeyUp(vk); Thread.Sleep(30); }
    static bool IsDown(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }

    // ---- checks ----

    static string ReadIni() {
        try { return File.ReadAllText(ini); } catch (IOException) { return ""; }
    }
    static bool IniHas(string name, string value) {
        return Regex.IsMatch(ReadIni(), "(?m)^" + name + "=" + value + "\r?$");
    }

    static void Step(string what) { log.WriteLine("ok   " + what); }

    static void Check(bool ok, string what) {
        if (!ok) throw new Exception("not true: " + (what ?? "console write"));
        if (what != null) Step(what);
    }

    static void Wait(Func<bool> condition, string what) { Wait(condition, what, 3000); }
    static void Wait(Func<bool> condition, string what, int timeout) {
        var clock = Stopwatch.StartNew();
        while (!condition()) {
            if (clock.ElapsedMilliseconds > timeout) throw new Exception("timed out: " + (what ?? "waiting"));
            Thread.Sleep(15);
        }
        if (what != null) Step(what);
    }
    static void WaitText(string text) { Wait(delegate { return Has(text); }, "screen shows " + text); }

    static void Stays(Func<bool> condition, int ms, string what) {
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < ms) {
            if (!condition()) throw new Exception("did not stay: " + what);
            Thread.Sleep(20);
        }
        Step(what);
    }

    static void Shot(string name) {
        try {
            Thread.Sleep(200);   // let the window repaint
            IntPtr window = GetConsoleWindow();
            RECT r;
            GetWindowRect(window, out r);
            using (var bitmap = new Bitmap(r.Right - r.Left, r.Bottom - r.Top)) {
                using (var g = Graphics.FromImage(bitmap)) {
                    IntPtr dc = g.GetHdc();
                    PrintWindow(window, dc, 2);
                    g.ReleaseHdc(dc);
                }
                bitmap.Save(Path.Combine(shots, name), ImageFormat.Png);
            }
        } catch (Exception e) {
            log.WriteLine("no screenshot " + name + ": " + e.Message);
        }
    }
}

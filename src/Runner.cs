using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace AutoRunW {
    // Owns the keyboard hook and sends the keys. One thread does all of it; the public methods only post messages to that thread.
    public static class Runner {
        const uint WM_QUIT = 0x12, WM_USER = 0x400, WM_APP = 0x8000;
        const uint MsgWork = WM_APP, MsgArm = WM_APP + 1, MsgDisarm = WM_APP + 2, MsgApply = WM_APP + 3, MsgCapture = WM_APP + 4, MsgCancel = WM_APP + 5;
        static readonly IntPtr Magic = (IntPtr)0x41525732;   // marks our own key events

        public static readonly AutoResetEvent Changed = new AutoResetEvent(false);
        public static RunState State { get { return state; } }
        public static bool QuitRequested { get { return quit; } }
        public static string Error { get { return error; } }

        static volatile RunState state;
        static volatile bool quit;
        static volatile string error;
        static int captured;
        static Settings newSettings;

        static readonly object gate = new object();   // held while sending
        static readonly ManualResetEvent queueReady = new ManualResetEvent(false);
        static readonly HookProc onKey = OnKey;       // static fields, so the GC never collects what Windows still calls
        static readonly WinEventProc onFocus = OnFocus;
        static readonly WaitCallback beepHigh = delegate { Console.Beep(800, 100); }, beepLow = delegate { Console.Beep(500, 100); };
        static Engine engine;
        static Thread thread;
        static uint threadId;
        static IntPtr keyHook, focusHook;

        public static void Start(Settings s) {
            if (thread != null && thread.IsAlive) { Apply(s); return; }
            if (thread == null) {
                AppDomain.CurrentDomain.UnhandledException += delegate { Shutdown(); };
                AppDomain.CurrentDomain.ProcessExit += delegate { Shutdown(); };
            }
            engine = new Engine(s);
            state = RunState.Off; quit = false; error = null; captured = 0;
            queueReady.Reset();
            // .NET commits the whole stack up front, so keep it small. High priority because every key press
            // on the PC waits for this thread while the hook is in, and Windows drops hooks that are slow.
            thread = new Thread(Loop, 256 * 1024) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "Keyboard" };
            thread.Start();
            queueReady.WaitOne();
        }

        public static void Arm() { Post(MsgArm, 0); }
        public static void Disarm() { Post(MsgDisarm, 0); }
        public static void Apply(Settings s) { Interlocked.Exchange(ref newSettings, s.Clone()); Post(MsgApply, 0); }
        public static void BeginCapture(int ignoreVk) { Post(MsgCapture, ignoreVk); }
        public static void CancelCapture() { Post(MsgCancel, 0); }
        public static int TakeCaptured() { return Interlocked.Exchange(ref captured, 0); }

        public static void Shutdown() {
            var t = thread;
            if (t == null || !t.IsAlive) return;
            Post(WM_QUIT, 0);
            if (t.Join(2000)) return;
            // The thread is stuck. Release from here; the engine is then off, so nothing can press the key again.
            if (!Monitor.TryEnter(gate, 1000)) return;
            try { engine.Stop(); Send(); } finally { Monitor.Exit(gate); }
        }

        static void Post(uint message, int value) {
            if (thread != null && thread.IsAlive) PostThreadMessage(threadId, message, (IntPtr)value, IntPtr.Zero);
        }

        static void Loop() {
            try {
                MSG m;
                threadId = GetCurrentThreadId();
                PeekMessage(out m, IntPtr.Zero, WM_USER, WM_USER, 0);   // makes Windows create the message queue
                queueReady.Set();
                while (GetMessage(out m, IntPtr.Zero, 0, 0) > 0) {
                    int value = unchecked((int)m.wParam.ToInt64());
                    switch (m.message) {
                        case MsgWork: Finish((Effect)value); break;
                        case MsgArm: Finish(engine.Arm(IsDown(engine.HoldKey))); break;
                        case MsgDisarm: Finish(engine.Disarm()); break;
                        case MsgApply:
                            var s = Interlocked.Exchange(ref newSettings, null);
                            if (s != null) Finish(engine.Apply(s, IsDown(s.HoldKey)));
                            break;
                        case MsgCapture:
                            captured = 0;
                            Finish(engine.BeginCapture(IsDown(value) ? value : 0));
                            break;
                        case MsgCancel: captured = 0; Finish(engine.CancelCapture()); break;
                    }
                }
            } catch (Exception) {
                error = "The keyboard part stopped working. Close AutoRun W and start it again.";
            } finally {
                queueReady.Set();
                Finish(engine.Stop() | Effect.Changed);
            }
        }

        // Everything a key press or command leads to, done outside the hook callback.
        static void Finish(Effect fx) {
            lock (gate) Send();
            if (engine.NeedsHook && keyHook == IntPtr.Zero) {
                keyHook = SetWindowsHookEx(13, onKey, GetModuleHandle(null), 0);   // WH_KEYBOARD_LL
                if (keyHook == IntPtr.Zero) {
                    error = "Windows refused the keyboard hook (error " + Marshal.GetLastWin32Error() + "). Close AutoRun W and start it again.";
                    engine.Stop();
                    fx |= Effect.Changed;
                } else error = null;
            } else if (!engine.NeedsHook && keyHook != IntPtr.Zero) {
                UnhookWindowsHookEx(keyHook);
                keyHook = IntPtr.Zero;
            }
            if (engine.NeedsFocusHook && focusHook == IntPtr.Zero) focusHook = SetWinEventHook(3, 3, IntPtr.Zero, onFocus, 0, 0, 0);   // EVENT_SYSTEM_FOREGROUND, out of context
            else if (!engine.NeedsFocusHook && focusHook != IntPtr.Zero) { UnhookWinEvent(focusHook); focusHook = IntPtr.Zero; }

            if ((fx & Effect.BeepHigh) != 0) ThreadPool.QueueUserWorkItem(beepHigh);
            if ((fx & Effect.BeepLow) != 0) ThreadPool.QueueUserWorkItem(beepLow);
            if ((fx & Effect.Captured) != 0) captured = engine.Captured;
            if ((fx & Effect.Quit) != 0) quit = true;
            state = engine.State;
            if ((fx & Effect.Changed) != 0) Changed.Set();
        }

        // Runs for every key press on the PC while the hook is in. Windows waits for the answer: no sending, no waiting, no allocations.
        static IntPtr OnKey(int code, IntPtr message, IntPtr data) {
            try {
                // KBDLLHOOKSTRUCT: vkCode 0, scanCode 4, flags 8, time 12, dwExtraInfo 16
                int scan = code < 0 ? 0x200 : Marshal.ReadInt32(data, 4);
                // Scan codes with 0x200 are Ctrl and Shift events that Windows makes up for AltGr and the numpad.
                if ((scan & 0x200) == 0 && Marshal.ReadIntPtr(data, 16) != Magic) {
                    int flags = Marshal.ReadInt32(data, 8), vk = Engine.Normalize(Marshal.ReadInt32(data), scan, (flags & 1) != 0);
                    bool down = (flags & 0x80) == 0;   // LLKHF_UP
                    if (down && engine.ShouldCheckHoldKey(vk) && !IsDown(engine.HoldKey)) engine.HoldKeyIsUp();
                    var fx = engine.OnKey(vk, down, down && engine.Capturing && IsDown(vk));
                    if ((fx & ~Effect.Swallow) != 0) PostThreadMessage(threadId, MsgWork, (IntPtr)(int)fx, IntPtr.Zero);
                    if ((fx & Effect.Swallow) != 0) return (IntPtr)1;
                }
            } catch (Exception) {   // must not travel through Windows' own code; ending the loop releases the key
                error = "The keyboard part stopped working. Close AutoRun W and start it again.";
                PostQuitMessage(1);
            }
            return CallNextHookEx(IntPtr.Zero, code, message, data);
        }

        static void OnFocus(IntPtr hook, uint ev, IntPtr window, int obj, int child, uint thread, uint time) {
            PostThreadMessage(threadId, MsgWork, (IntPtr)(int)engine.FocusLost(), IntPtr.Zero);
        }

        static bool IsDown(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }

        static void Send() {
            int vk; bool down;
            while (engine.Next(out vk, out down)) {
                uint map = MapVirtualKey((uint)vk, 4), prefix = map >> 8;   // MAPVK_VK_TO_VSC_EX
                // Windows gives arrows, Home, Insert and so on the scan code of the numpad key without the E0 prefix.
                bool extended = prefix == 0xE0 || (vk >= 0x21 && vk <= 0x28) || vk == 0x2D || vk == 0x2E;
                bool byScan = (map & 0xFF) != 0 && prefix != 0xE1;          // games read scan codes; Pause (E1) cannot be sent as one
                var input = new INPUT { type = 1 };
                input.ki.wVk = (ushort)(byScan ? 0 : vk);
                input.ki.wScan = (ushort)(map & 0xFF);
                input.ki.dwFlags = (extended ? 1u : 0) | (down ? 0 : 2u) | (byScan ? 8u : 0);
                input.ki.dwExtraInfo = Magic;
                SendInput(1, ref input, Marshal.SizeOf(typeof(INPUT)));
            }
        }

        delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
        delegate void WinEventProc(IntPtr hook, uint ev, IntPtr window, int obj, int child, uint thread, uint time);

        [StructLayout(LayoutKind.Sequential)]
        struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }
        [StructLayout(LayoutKind.Sequential)]
        struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
        // The real one is a union whose largest member, MOUSEINPUT, is 8 bytes longer than KEYBDINPUT.
        // SendInput refuses any size but 40 bytes (64-bit) or 28 (32-bit).
        [StructLayout(LayoutKind.Sequential)]
        struct INPUT { public uint type; public KEYBDINPUT ki; public int pad1, pad2; }

        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint process, uint thread, uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")] static extern int GetMessage(out MSG m, IntPtr window, uint min, uint max);
        [DllImport("user32.dll")] static extern bool PeekMessage(out MSG m, IntPtr window, uint min, uint max, uint remove);
        [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread, uint message, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern void PostQuitMessage(int code);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);
        [DllImport("user32.dll")] static extern uint SendInput(uint count, ref INPUT input, int size);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    }
}

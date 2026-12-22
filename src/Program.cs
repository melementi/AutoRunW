using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

[assembly: AssemblyTitle("AutoRun W")]
[assembly: AssemblyProduct("AutoRun W")]
[assembly: AssemblyVersion("2.0.0.0")]
[assembly: AssemblyFileVersion("2.0.0.0")]

namespace AutoRunW {
    public static class Program {
        const string Title = "AutoRun W";

        delegate bool CtrlHandler(int type);
        [DllImport("kernel32.dll")] static extern bool SetConsoleCtrlHandler(CtrlHandler h, bool add);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool SetConsoleTitle(string title);
        [DllImport("kernel32.dll")] static extern IntPtr GetConsoleWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr w);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr w, int how);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr w);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int MessageBox(IntPtr owner, string text, string title, uint type);

        static readonly CtrlHandler onClose = OnClose; // Windows keeps only a pointer to it

        // Closing the window, Ctrl+Break, log off: Windows ends the process as soon as this returns.
        static bool OnClose(int type) { Runner.Shutdown(); return false; }

        public static int Main(string[] args) {
            if (args.Length > 0 && args[0] == "--check") return 0; // the installer asks whether Windows lets this file run
            return Run(AppDomain.CurrentDomain.BaseDirectory);
        }

        public static int Run(string baseDir) {
            Mutex single = null;
            bool first = false;
            try { single = new Mutex(true, "Local\\AutoRunW", out first); }
            catch (UnauthorizedAccessException) { } // the other one runs as administrator
            try {
                if (!first) { ShowOther(); return 0; }
                SetConsoleTitle(Title);
                SetConsoleCtrlHandler(onClose, true);
                string path = Path.Combine(baseDir, "settings.ini");
                var settings = Settings.Load(path);
                Runner.Start(settings);
                if (settings.AutoReady) Runner.Arm();
                Tui.Run(settings, path);
                return 0;
            } catch (Exception e) { // caught, because Windows skips the finally blocks of a crash
                Tell("AutoRun W has to close. " + e.Message, true);
                return 1;
            } finally {
                Runner.Shutdown();
                if (single != null) single.Close();
            }
        }

        internal static void Tell(string text, bool isError) { MessageBox(IntPtr.Zero, text, Title, isError ? 0x10u : 0x40u); }

        static void ShowOther() {
            // A shortcut names this window after itself; rename it so that the search cannot find it.
            SetConsoleTitle("AutoRun W is already open");
            Thread.Sleep(50); // Windows Terminal passes the new title on a moment later
            IntPtr other = FindWindow(null, Title);
            if (other == IntPtr.Zero) other = FindWindow(null, "Administrator: " + Title);
            if (other == IntPtr.Zero || other == GetConsoleWindow()) {
                Tell("AutoRun W is already open.", false);
                return;
            }
            if (IsIconic(other)) ShowWindow(other, 9);
            SetForegroundWindow(other);
        }
    }
}

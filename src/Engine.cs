using System;

namespace AutoRunW {
    public enum RunState { Off, Ready, Running }   // Off = no hook installed. Ready = hook on, not holding. Running = holding.

    [Flags]
    public enum Effect {
        None = 0,
        Swallow = 1,    // the key must not reach the game
        Work = 2,       // send what Next() gives and check NeedsHook, outside the hook callback
        BeepHigh = 4, BeepLow = 8,
        Quit = 16, Changed = 32, Captured = 64
    }

    // Decides what every key event means. Only the hook thread may use it. No Windows calls in here.
    public sealed class Engine {
        Settings s;
        int sent;           // key the program has pressed and must still release, 0 = none
        int ignored;        // key that opened the capture, skipped until released
        int muted;          // captured key, swallowed until released so it does not act right away
        bool press;         // a key press is due
        bool playDown;      // to tell auto-repeat from a new press
        bool heldByUser;    // the user's own finger is on the hold key

        public RunState State { get; private set; }
        public bool Capturing { get; private set; }
        public int Captured { get; private set; }
        public int HoldKey { get { return s.HoldKey; } }
        public bool NeedsHook { get { return State != RunState.Off || Capturing || muted != 0; } }
        public bool NeedsFocusHook { get { return State != RunState.Off && s.FocusPause; } }

        public Engine(Settings settings) { s = settings.Clone(); }

        // alreadyDown: Windows had this key down before the event, so this is auto-repeat of a press that started earlier.
        public Effect OnKey(int vk, bool down, bool alreadyDown) {
            if (vk == 0xE7) return Effect.None;   // VK_PACKET: typed text, not a key
            if (vk == muted) {
                if (down) return Effect.Swallow;
                muted = 0;
                return Effect.Swallow | Effect.Work;
            }
            if (vk == ignored) {
                if (down) return Effect.Swallow;
                ignored = 0;
                return Effect.None;
            }
            bool on = State != RunState.Off, play = on && Keys.Same(s.PlayKey, vk), hold = on && Keys.Same(s.HoldKey, vk);
            if (!down) {
                if (play && playDown) { playDown = false; return Effect.Swallow; }
                if (!hold) return Effect.None;
                heldByUser = false;
                if (State != RunState.Running) return Effect.None;
                sent = s.HoldKey;   // passing it on would end the run; from now on the release is the program's job
                return Effect.Swallow;
            }
            if (hold && heldByUser) return Effect.None;
            if (play && playDown) return Effect.Swallow;
            if (Capturing) {
                if (alreadyDown && vk != sent) return Effect.Swallow;
                CancelCapture();
                Captured = muted = vk;
                return Effect.Swallow | Effect.Work | Effect.Changed | Effect.Captured;
            }
            bool quit = on && Keys.Same(s.QuitKey, vk);
            if (alreadyDown && (play || quit)) return Effect.None;   // held since before Start; swallowing its release would leave it stuck
            if (play) {
                playDown = true;
                if (State == RunState.Running && s.Toggle) return Effect.Swallow | Pause();
                press = true;
                var changed = State == RunState.Running ? Effect.None : Effect.Changed;
                State = RunState.Running;
                return Effect.Swallow | Effect.Work | changed | Beep(Effect.BeepHigh);
            }
            if (quit) return Effect.Quit | Disarm();
            if (hold) {
                heldByUser = true;
                if (State == RunState.Running) return Pause();
            }
            if (Keys.Same(sent, vk)) sent = 0;   // a release still on its way would take the key from him
            return Effect.None;
        }

        // The next key to send, false when there is nothing left. Looks at the state now, not at when it was asked for.
        public bool Next(out int vk, out bool down) {
            bool running = State == RunState.Running;
            if (sent != 0 && !(running && sent == s.HoldKey)) { vk = sent; down = false; sent = 0; return true; }
            vk = s.HoldKey; down = true;
            if (!running || !press) return false;
            press = false; sent = vk;
            return true;
        }

        public Effect Arm(bool holdKeyDown) {
            if (State != RunState.Off) return Effect.None;
            heldByUser = holdKeyDown; playDown = false;
            State = RunState.Ready;
            return Effect.Work | Effect.Changed;
        }

        public Effect Disarm() {
            if (State == RunState.Off) return Effect.None;
            Leave(RunState.Off);
            return Effect.Work | Effect.Changed;
        }

        public Effect Apply(Settings settings, bool holdKeyDown) {
            var fx = Effect.Work;
            if (settings.HoldKey != s.HoldKey) {
                if (State == RunState.Running) fx |= Pause();
                heldByUser = holdKeyDown;
            }
            if (settings.PlayKey != s.PlayKey) playDown = false;
            s = settings.Clone();
            return fx;
        }

        public Effect FocusLost() { return State == RunState.Running && s.FocusPause ? Pause() : Effect.None; }

        public Effect BeginCapture(int ignoreVk) { Capturing = true; Captured = 0; ignored = ignoreVk; return Effect.Work; }
        public Effect CancelCapture() { Capturing = false; Captured = 0; ignored = 0; return Effect.Work; }

        public Effect Stop() { CancelCapture(); muted = 0; return Effect.Work | Disarm(); }

        // Key ups are missed while the lock screen or a UAC prompt is up.
        public void HoldKeyIsUp() { heldByUser = false; }
        public bool ShouldCheckHoldKey(int vk) { return heldByUser && Keys.Same(s.PlayKey, vk); }

        Effect Pause() { Leave(RunState.Ready); return Effect.Work | Effect.Changed | Beep(Effect.BeepLow); }
        void Leave(RunState next) {
            State = next;
            if (heldByUser) sent = 0;   // he holds the key himself, so his own release ends it
        }
        Effect Beep(Effect beep) { return s.Sound ? beep : Effect.None; }

        // Numpad keys report Home, Up, ... when NumLock is off or Shift is held. Only the real ones are extended keys.
        public static int Normalize(int vk, int scan, bool extended) {
            if (extended || scan < 0x47 || scan > 0x53 || !(vk == 0x0C || (vk >= 0x21 && vk <= 0x28) || vk == 0x2D || vk == 0x2E)) return vk;
            int numpad = "789-456+1230."[scan - 0x47];
            return numpad == '.' ? 0x6E : numpad >= '0' ? numpad + 0x30 : vk;
        }
    }
}

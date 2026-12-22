using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace AutoRunW {
    // Everything the user can change. Saved as plain "Name=Value" lines in settings.ini.
    public sealed class Settings {
        public const int AccentCount = 6;

        public int PlayKey = 0x79;   // F10
        public int HoldKey = 0x57;   // W
        public int QuitKey = 0x23;   // End
        public bool Sound;           // beep on play and pause
        public bool Toggle;          // pressing the play key while running pauses
        public bool FocusPause;      // pause when another window comes to the front
        public bool AutoReady;       // go straight to Ready when the program starts
        public int Accent;           // 0..AccentCount-1, colour of the interface

        public Settings Clone() { return (Settings)MemberwiseClone(); }

        public static Settings Load(string path) {
            var s = new Settings();
            string[] lines;
            try { lines = File.ReadAllLines(path); } catch { return s; }
            foreach (var line in lines) {
                int eq = line.IndexOf('=');
                if (eq < 1) continue;
                string name = line.Substring(0, eq).Trim().ToLowerInvariant(), value = line.Substring(eq + 1).Trim();
                switch (name) {
                    case "playkey": ReadKey(value, ref s.PlayKey); break;
                    case "holdkey": ReadKey(value, ref s.HoldKey); break;
                    case "quitkey": ReadKey(value, ref s.QuitKey); break;
                    case "sound": ReadBool(value, ref s.Sound); break;
                    case "toggle": ReadBool(value, ref s.Toggle); break;
                    case "focuspause": ReadBool(value, ref s.FocusPause); break;
                    case "autoready": ReadBool(value, ref s.AutoReady); break;
                    case "accent":
                        int n;
                        if (int.TryParse(value, out n) && n >= 0 && n < AccentCount) s.Accent = n;
                        break;
                }
            }
            // A hand-edited file could give two actions the same key; the program would then be unusable.
            if (Keys.Same(s.PlayKey, s.HoldKey) || Keys.Same(s.PlayKey, s.QuitKey) || Keys.Same(s.HoldKey, s.QuitKey)) {
                var d = new Settings();
                s.PlayKey = d.PlayKey; s.HoldKey = d.HoldKey; s.QuitKey = d.QuitKey;
            }
            return s;
        }

        public bool Save(string path) {
            var b = new StringBuilder();
            b.AppendLine("PlayKey=" + Keys.ToText(PlayKey));
            b.AppendLine("HoldKey=" + Keys.ToText(HoldKey));
            b.AppendLine("QuitKey=" + Keys.ToText(QuitKey));
            b.AppendLine("Sound=" + OnOff(Sound));
            b.AppendLine("Toggle=" + OnOff(Toggle));
            b.AppendLine("FocusPause=" + OnOff(FocusPause));
            b.AppendLine("AutoReady=" + OnOff(AutoReady));
            b.AppendLine("Accent=" + Accent);
            try { File.WriteAllText(path, b.ToString()); return true; } catch { return false; }
        }

        static string OnOff(bool b) { return b ? "on" : "off"; }
        static void ReadBool(string v, ref bool target) {
            v = v.ToLowerInvariant();
            if (v == "on" || v == "true" || v == "1") target = true;
            else if (v == "off" || v == "false" || v == "0") target = false;
        }
        static void ReadKey(string v, ref int target) {
            int vk;
            if (!Keys.TryParse(v, out vk) || Keys.WhyNotAllowed(vk) != null) return;
            // Plain Shift, Ctrl or Alt (typed by hand) becomes the left one: only one of the two can be pressed and released.
            target = vk >= 0x10 && vk <= 0x12 ? 0xA0 + (vk - 0x10) * 2 : vk;
        }
    }

    // Virtual key codes <-> names.
    public static class Keys {
        [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);

        static readonly Dictionary<int, string> Extra = new Dictionary<int, string> {
            { 0x10, "Shift" }, { 0x11, "Ctrl" }, { 0x12, "Alt" }, { 0x14, "CapsLock" }, { 0x90, "NumLock" }, { 0x91, "ScrollLock" },
            { 0xA0, "LeftShift" }, { 0xA1, "RightShift" }, { 0xA2, "LeftCtrl" }, { 0xA3, "RightCtrl" }, { 0xA4, "LeftAlt" }, { 0xA5, "RightAlt" }
        };

        // Stable name for the settings file: ConsoleKey names (F10, W, End, D1, Oem3), the names above, or 0xNN.
        public static string ToText(int vk) {
            string s;
            if (Extra.TryGetValue(vk, out s)) return s;
            return Enum.IsDefined(typeof(ConsoleKey), vk) ? ((ConsoleKey)vk).ToString() : "0x" + vk.ToString("X2");
        }

        public static bool TryParse(string text, out int vk) {
            vk = 0;
            if (string.IsNullOrEmpty(text)) return false;
            foreach (var p in Extra) if (string.Equals(p.Value, text, StringComparison.OrdinalIgnoreCase)) { vk = p.Key; return true; }
            if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return int.TryParse(text.Substring(2), System.Globalization.NumberStyles.HexNumber, null, out vk) && vk > 0 && vk < 255;
            ConsoleKey k;
            if (!char.IsLetter(text[0]) || text.IndexOf(',') >= 0 || !Enum.TryParse(text, true, out k) || !Enum.IsDefined(typeof(ConsoleKey), k)) return false;
            vk = (int)k;
            return true;
        }

        // Short name for the screen: "1" instead of "D1", the printed character instead of "Oem3".
        public static string Display(int vk) {
            if (vk >= 0x30 && vk <= 0x39) return ((char)vk).ToString();
            if ((vk >= 0xBA && vk <= 0xC0) || (vk >= 0xDB && vk <= 0xDF) || vk == 0xE2) {
                try {
                    char c = (char)(MapVirtualKey((uint)vk, 2) & 0x7FFF);
                    if (c > ' ' && c < 0x7F) return c.ToString();
                } catch (Exception) { } // not on Windows (tests)
            }
            switch (vk) {
                case 0x20: return "Space";
                case 0x21: return "Page Up";
                case 0x22: return "Page Down";
                case 0x25: return "Left";
                case 0x26: return "Up";
                case 0x27: return "Right";
                case 0x28: return "Down";
                case 0xA0: return "Left Shift";
                case 0xA1: return "Right Shift";
                case 0xA2: return "Left Ctrl";
                case 0xA3: return "Right Ctrl";
                case 0xA4: return "Left Alt";
                case 0xA5: return "Right Alt";
            }
            return ToText(vk);
        }

        // Shift, Ctrl and Alt mean both the left and the right one; Windows itself reports left or right.
        public static bool Same(int a, int b) { return a == b || Either(a) == b || a == Either(b); }
        static int Either(int vk) { return vk >= 0xA0 && vk <= 0xA5 ? 0x10 + (vk - 0xA0) / 2 : vk; }

        // Whether the key types a character. The play key is kept from every program, so binding such a key deserves a warning.
        public static bool Types(int vk) {
            return vk == 0x20 || (vk >= 0x30 && vk <= 0x5A) || (vk >= 0x60 && vk <= 0x6F) || (vk >= 0xBA && vk <= 0xE2);
        }

        // Null when the key may be bound, else the reason to show.
        public static string WhyNotAllowed(int vk) {
            if (vk == 0x0D) return "Enter is used by this menu";
            if (vk == 0x1B) return "Esc is used to cancel";
            if (vk == 0x5B || vk == 0x5C) return "The Windows key cannot be used";
            if (vk < 8 || vk >= 0xE7) return "That key cannot be used";
            return null;
        }
    }
}

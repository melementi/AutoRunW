using System;
using System.IO;
using System.Text;

namespace AutoRunW {
    // Prints one frame: RenderDemo [width] [height] [Name=value ...]
    // Names: state focus hover capture message bad, and every setting in settings.ini (keys by name).
    static class RenderDemo {
        static T Pick<T>(string v) { return (T)Enum.Parse(typeof(T), v, true); }

        static int Main(string[] a) {
            var m = new Model { Settings = new Settings() };
            int w = a.Length > 0 ? int.Parse(a[0]) : 80, h = a.Length > 1 ? int.Parse(a[1]) : 25;
            var ini = new StringBuilder();
            for (int i = 2; i < a.Length; i++) {
                int eq = a[i].IndexOf('=');
                string v = a[i].Substring(eq + 1);
                switch (a[i].Substring(0, eq).ToLowerInvariant()) {
                    case "state": m.State = Pick<RunState>(v); break;
                    case "focus": m.Focus = Pick<Item>(v); break;
                    case "hover": m.Hover = Pick<Item>(v); break;
                    case "capture": m.Capturing = Pick<Item>(v); break;
                    case "message": m.Message = v; break;
                    case "bad": m.Bad = true; break;
                    default: ini.AppendLine(a[i]); break;
                }
            }
            if (ini.Length > 0) {
                string file = Path.GetTempFileName();
                File.WriteAllText(file, ini.ToString());
                m.Settings = Settings.Load(file);
                File.Delete(file);
            }
            var o = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
            foreach (var row in View.Render(m, w, h).Rows) o.Write(row + "\n");
            o.Flush();
            return 0;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace MacWin.Juegos
{
    /// <summary>
    /// The link with Monitor (my FPS and temperatures app): reads the values it publishes in shared memory and changes
    /// its settings through its config file. Monitor is optional and stays a separate program, because it needs
    /// administrator rights and this app doesn't.
    /// </summary>
    public static class MonitorLink
    {
        static readonly CultureInfo inv = CultureInfo.InvariantCulture;
        static readonly CultureInfo es = new CultureInfo("es-ES");
        static readonly string Exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Monitor", "monitor.exe");
        static readonly string ConfigFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Monitor", "config.toml");

        public class Group { public string Label, Name, Color; public (string key, string name)[] Metrics; }

        /// <summary>The same groups, names and colours as in Monitor.</summary>
        public static readonly Group[] Groups =
        {
            new Group { Label = "FPS", Name = "Fotogramas", Color = "#FFC857", Metrics = new[] { ("Fps", "FPS"), ("Fotograma", "Tiempo por fotograma"), ("UnoBajo", "1 % más bajo") } },
            new Group { Label = "GPU", Name = "Gráfica", Color = "#7BD88F", Metrics = new[] { ("GpuTemp", "Temperatura"), ("GpuUso", "Uso"), ("GpuMhz", "Frecuencia"), ("GpuVatios", "Consumo"), ("GpuVram", "Memoria de vídeo") } },
            new Group { Label = "CPU", Name = "Procesador", Color = "#6CB6FF", Metrics = new[] { ("CpuTemp", "Temperatura"), ("CpuUso", "Uso"), ("CpuMhz", "Frecuencia") } },
            new Group { Label = "RAM", Name = "Memoria", Color = "#C79BFF", Metrics = new[] { ("RamPct", "Uso"), ("RamGb", "Memoria ocupada") } },
            new Group { Label = "SSD", Name = "Disco del sistema", Color = "#FF9E80", Metrics = new[] { ("DiscoTemp", "Temperatura"), ("DiscoUso", "Uso") } },
        };

        public static readonly (string key, string name)[] Corners =
        {
            ("ArribaIzquierda", "Arriba izquierda"), ("ArribaDerecha", "Arriba derecha"), ("AbajoIzquierda", "Abajo izquierda"), ("AbajoDerecha", "Abajo derecha"),
        };

        public static bool Installed => File.Exists(Exe);

        public static string Format(string key, Dictionary<string, double> values)
        {
            if (values == null || !values.TryGetValue(key, out double v)) return "--";
            switch (key)
            {
                case "Fps": case "UnoBajo": return v.ToString("0", es);
                case "Fotograma": return v.ToString("0.0", es) + " ms";
                case "CpuTemp": case "GpuTemp": case "DiscoTemp": return v.ToString("0", es) + " °C";
                case "CpuMhz": case "GpuMhz": return v.ToString("0", es) + " MHz";
                case "GpuVatios": return v.ToString("0", es) + " W";
                case "GpuVram": case "RamGb": return v.ToString("0.0", es) + " GB";
                default: return v.ToString("0", es) + " %";
            }
        }

        /// <summary>The latest values, or null if Monitor is not open.</summary>
        public static Dictionary<string, double> Read()
        {
            try
            {
                using (var map = MemoryMappedFile.OpenExisting("Local\\MonitorLecturas", MemoryMappedFileRights.Read))
                using (var view = map.CreateViewAccessor(0, 4096, MemoryMappedFileAccess.Read))
                {
                    var bytes = new byte[4096];
                    for (int tries = 0; tries < 5; tries++)
                    {
                        // odd, or different afterwards: Monitor was writing
                        uint before = view.ReadUInt32(0);
                        view.ReadArray(0, bytes, 0, bytes.Length);
                        if (before % 2 == 0 && view.ReadUInt32(0) == before) return Parse(Encoding.UTF8.GetString(bytes, 8, Math.Min(bytes.Length - 8, BitConverter.ToInt32(bytes, 4))));
                        System.Threading.Thread.Yield();
                    }
                    return new Dictionary<string, double>();
                }
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (ArgumentException) { return null; }
        }

        public static Dictionary<string, double> Parse(string text)
        {
            var r = new Dictionary<string, double>();
            foreach (var line in text.Split('\n'))
            {
                int i = line.IndexOf('=');
                if (i > 0 && double.TryParse(line.Substring(i + 1), NumberStyles.Float, inv, out double v)) r[line.Substring(0, i)] = v;
            }
            return r;
        }

        /// <summary>
        /// Opens Monitor in the background. Its installer leaves a task that does it without the administrator
        /// prompt; without that task, Windows asks (only if <paramref name="ask"/>).
        /// </summary>
        public static bool Start(bool ask)
        {
            if (!Installed) return false;
            try
            {
                using (var p = Process.Start(new ProcessStartInfo("schtasks.exe", "/run /tn Monitor") { UseShellExecute = false, CreateNoWindow = true }))
                    if (p.WaitForExit(5000) && p.ExitCode == 0) return true;
                if (!ask) return false;
                Process.Start(new ProcessStartInfo(Exe, "--fondo") { UseShellExecute = true, Verb = "runas" })?.Dispose();
                return true;
            }
            catch (System.ComponentModel.Win32Exception) { return false; }   // the user said no
        }

        // =================================================================== its settings

        public class Config
        {
            public bool Visible = true;
            public string Corner = "ArribaIzquierda";
            public double Size = 16, Back = 55;
            public int Interval = 1000;
            public HashSet<string> Metrics = new HashSet<string> { "Fps", "GpuTemp", "GpuUso", "CpuTemp", "CpuUso", "RamPct" };

            public static Config Load()
            {
                try { return FromText(File.ReadAllText(ConfigFile)); }
                catch (IOException) { return new Config(); }
                catch (UnauthorizedAccessException) { return new Config(); }
            }

            public static Config FromText(string t)
            {
                var c = new Config();
                string V(string key) { var m = Regex.Match(t, @"(?m)^\s*" + key + @"\s*=\s*""?([^""\r\n#]+)"); return m.Success ? m.Groups[1].Value.Trim() : null; }
                double N(string key, double def) => double.TryParse(V(key), NumberStyles.Float, inv, out double d) ? d : def;
                c.Visible = V("visible") != "false";
                c.Corner = Corners.Any(x => x.key == V("esquina")) ? V("esquina") : c.Corner;
                c.Size = Math.Max(10, Math.Min(40, N("tamano", c.Size)));
                c.Back = Math.Max(0, Math.Min(100, N("fondo", c.Back)));
                c.Interval = (int)N("intervalo_ms", c.Interval);
                var list = Regex.Match(t, @"(?ms)^\s*metricas\s*=\s*\[(.*?)\]");
                if (list.Success) c.Metrics = new HashSet<string>(Regex.Matches(list.Groups[1].Value, @"""(\w+)""").Cast<Match>().Select(m => m.Groups[1].Value));
                return c;
            }

            public string ToText()
            {
                var known = Groups.SelectMany(g => g.Metrics).Select(m => m.key).Where(Metrics.Contains);
                return "visible = " + (Visible ? "true" : "false") + "\nesquina = \"" + Corner + "\"\ntamano = " + Size.ToString("0.0", inv) + "\nfondo = " + Back.ToString("0.0", inv)
                    + "\nintervalo_ms = " + Interval.ToString(inv) + "\nmetricas = [\n" + string.Concat(known.Select(k => "    \"" + k + "\",\n")) + "]\n";
            }

            /// <summary>Monitor notices the change in the file and applies it at once.</summary>
            public void Save()
            {
                if (App.ShotMode) return;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(ConfigFile));
                    string tmp = ConfigFile + ".juegos";
                    File.WriteAllText(tmp, ToText());
                    if (File.Exists(ConfigFile)) File.Replace(tmp, ConfigFile, null); else File.Move(tmp, ConfigFile);
                }
                catch (IOException e) { Scanner.Log(e); }
                catch (UnauthorizedAccessException e) { Scanner.Log(e); }
            }
        }

        // =================================================================== what this window wants

        /// <summary>Tells Monitor that the window shows the values itself: it hides its panel over it, and with
        /// <paramref name="all"/> it reads every value, not just the chosen ones.</summary>
        public static void Mark(IntPtr hwnd, bool on, bool all)
        {
            if (on) SetProp(hwnd, "MonitorIntegrado", new IntPtr(all ? 2 : 1)); else RemoveProp(hwnd, "MonitorIntegrado");
        }

        /// <summary>Tells Monitor which window is the game in front (zero: none), the only one its panel goes over.
        /// The property also tells it that this app is open: when it goes away, the Monitor opened from here closes.</summary>
        public static void MarkGame(IntPtr hwnd, IntPtr game) => SetProp(hwnd, "MonitorJuego", game == IntPtr.Zero ? new IntPtr(1) : game);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SetProp(IntPtr h, string name, IntPtr v);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr RemoveProp(IntPtr h, string name);
    }
}

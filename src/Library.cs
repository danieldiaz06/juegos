using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace MacWin.Juegos
{
    // =====================================================================================
    // A game found on the PC (or added by hand)
    // =====================================================================================

    public class Game
    {
        /// <summary>Stable id: source + key (Epic item, Steam app, folder...). The user's data hangs from it.</summary>
        public string Id;
        public string Name;
        /// <summary>epic, steam, gog, pc, ps4, manual</summary>
        public string Source;
        /// <summary>Install folder: used to see whether the game is running (play time).</summary>
        public string Dir;
        public string Exe, Args;
        /// <summary>Launch through the store (Epic, Steam) instead of the exe.</summary>
        public string LaunchUri;
        /// <summary>PS4: the eboot.bin the emulator opens.</summary>
        public string Eboot;
        public string SteamAppId;
        /// <summary>Microsoft Store product with the game's pictures (known launchers: Minecraft, Roblox...).</summary>
        public string StoreId;
        /// <summary>Pictures: a local file or a URL to download into the cache.</summary>
        public string Cover, CoverUrl, Hero, HeroUrl;
        /// <summary>The cover is square (PS4 icon): shown over a blurred background.</summary>
        public bool SquareCover;
        /// <summary>A square picture that came with the game (Microsoft Store builds): used if nothing better is found.</summary>
        public string LocalArt;
        /// <summary>Shown instead of the platform ("SKlauncher" under Minecraft).</summary>
        public string Subtitle;
        /// <summary>More folders where the game's processes run (Minecraft runs from .minecraft, not from its launcher).</summary>
        public string[] ExtraDirs;
        /// <summary>Colours for the made-up cover when there is no picture (Roblox red, Minecraft green...).</summary>
        public string TintA, TintB;
        /// <summary>Don't look the name up in Steam (it would find the wrong game).</summary>
        public bool NoSearch;
        public string Label => Subtitle ?? SourceName(Source);

        public GameData Data;
        public string DisplayName => string.IsNullOrWhiteSpace(Data?.Name) ? Name : Data.Name;

        public static string SourceName(string s)
        {
            switch (s)
            {
                case "epic": return "Epic Games";
                case "steam": return "Steam";
                case "gog": return "GOG";
                case "ps4": return "PS4";
                case "manual": return "Añadido";
                default: return "PC";
            }
        }
    }

    /// <summary>What the user set or the app learnt about a game (kept between runs).</summary>
    public class GameData
    {
        public string Name { get; set; }
        public string Cover { get; set; }
        public string Exe { get; set; }
        public bool Favorite { get; set; }
        public bool Hidden { get; set; }
        public double Minutes { get; set; }
        public DateTime? LastPlayed { get; set; }
        /// <summary>Steam app found by name for the pictures ("" = searched, nothing found).</summary>
        public string SteamMatch { get; set; }
        /// <summary>Microsoft Store product found by name for the pictures ("" = searched, nothing found).</summary>
        public string StoreMatch { get; set; }
    }

    /// <summary>A game added by hand (an exe, a shortcut...).</summary>
    public class ManualGame
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Path { get; set; }
        public string Args { get; set; }
    }

    public class JuegosSettings
    {
        /// <summary>Folders where each subfolder is a game (installed on their own). X:\Games and X:\Juegos are always looked at.</summary>
        public List<string> Folders { get; set; } = new List<string>();
        /// <summary>Folders with PS4 games (each with sce_sys\param.sfo). X:\PS4 is always looked at.</summary>
        public List<string> Ps4Folders { get; set; } = new List<string>();
        public string Ps4Emulator { get; set; }
        /// <summary>{eboot} is replaced with the game's eboot.bin.</summary>
        public string Ps4Args { get; set; } = "\"{eboot}\"";
        public bool OnlineCovers { get; set; } = true;
        public bool MinimizeOnPlay { get; set; } = true;
        public string Sort { get; set; } = "recent";
        /// <summary>Console mode (full screen, for the controller): the app opens the way it was left.</summary>
        public bool Console { get; set; } = true;
        /// <summary>Open Monitor when console mode starts, if it can be done without asking.</summary>
        public bool MonitorAuto { get; set; } = true;
        public List<ManualGame> Manual { get; set; } = new List<ManualGame>();
        public Dictionary<string, GameData> Games { get; set; } = new Dictionary<string, GameData>();
        /// <summary>Version of the name search for pictures: when it gets better, the games are looked up again.</summary>
        public int CoverSearch { get; set; }

        public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Juegos");
        public static readonly string CacheDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Juegos", "portadas");
        static string FileName => Path.Combine(Dir, "config.json");

        static JavaScriptSerializer Json => new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        public static JuegosSettings Load()
        {
            try
            {
                if (File.Exists(FileName))
                {
                    var s = Json.Deserialize<JuegosSettings>(File.ReadAllText(FileName)) ?? new JuegosSettings();
                    // version 2: sequels no longer match ("Forza Motorsport 7" took "Forza Motorsport"), and the Microsoft Store is searched too
                    if (s.CoverSearch < 2)
                    {
                        foreach (var d in s.Games.Values) d.SteamMatch = d.StoreMatch = null;
                        s.CoverSearch = 2;
                    }
                    return s;
                }
            }
            catch { }
            return new JuegosSettings();
        }

        public void Save()
        {
            // taking a picture must not touch the settings: the app may be open at the same time
            if (App.ShotMode) return;
            try
            {
                Directory.CreateDirectory(Dir);
                string tmp = FileName + ".tmp";
                File.WriteAllText(tmp, Json.Serialize(this));
                if (File.Exists(FileName)) File.Replace(tmp, FileName, null); else File.Move(tmp, FileName);
            }
            catch { }
        }

        public GameData DataFor(string id)
        {
            if (!Games.TryGetValue(id, out var d)) Games[id] = d = new GameData();
            return d;
        }
    }

    // =====================================================================================
    // Finding the games
    // =====================================================================================

    public static class Scanner
    {
        static readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        public static List<Game> ScanAll(JuegosSettings s)
        {
            var list = new List<Game>();
            void Add(IEnumerable<Game> games)
            {
                try
                {
                    foreach (var g in games)
                        if (!list.Any(x => x.Id == g.Id || (x.Dir != null && g.Dir != null && SamePath(x.Dir, g.Dir))))
                            list.Add(g);
                }
                catch (Exception e) { Log(e); }
            }
            // stores first: they know the real name, the pictures and how to launch
            Add(Epic());
            Add(Steam());
            Add(Gog());
            Add(Ps4(s));
            Add(Launchers());
            Add(Installed(s));
            Add(Folders(s));
            foreach (var m in s.Manual) Add(new[] { FromManual(m) });
            foreach (var g in list) if (g.Dir != null && (g.Source == "pc" || g.Source == "manual")) g.LocalArt = FindLocalArt(g.Dir);
            foreach (var g in list) g.Data = s.DataFor(g.Id);
            return list;
        }

        public static void Log(Exception e)
        {
            try
            {
                Directory.CreateDirectory(JuegosSettings.Dir);
                File.AppendAllText(Path.Combine(JuegosSettings.Dir, "errores.log"), DateTime.Now + "  " + e + Environment.NewLine + Environment.NewLine);
            }
            catch { }
        }

        public static bool SamePath(string a, string b) =>
            string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

        static bool Under(string path, string dir) =>
            path != null && dir != null && Path.GetFullPath(path).StartsWith(Path.GetFullPath(dir).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

        static IEnumerable<string> FixedDrives() =>
            DriveInfo.GetDrives().Where(d => { try { return d.DriveType == DriveType.Fixed && d.IsReady; } catch { return false; } }).Select(d => d.RootDirectory.FullName);

        // ---------------------------------------------------------------- Epic Games

        static IEnumerable<Game> Epic()
        {
            var found = new Dictionary<string, Game>();
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

            // the current launcher (com.epicgames.eglv2): one JSON per line, the last line of each install wins
            string v2 = Path.Combine(local, "com.epicgames.eglv2");
            Dictionary<string, object> catalog = null;
            try
            {
                string cat = Path.Combine(v2, "cache", "prod", "catalog-cache.json");
                if (File.Exists(cat) && json.DeserializeObject(File.ReadAllText(cat)) is Dictionary<string, object> c && c.TryGetValue("items", out var items))
                    catalog = items as Dictionary<string, object>;
            }
            catch (Exception e) { Log(e); }

            string inst = Path.Combine(v2, "installations.jsonl");
            if (File.Exists(inst))
            {
                var last = new Dictionary<string, Dictionary<string, object>>();
                foreach (var line in ReadShared(inst).Split('\n'))
                {
                    try
                    {
                        if (!(json.DeserializeObject(line) is Dictionary<string, object> d) || !d.ContainsKey("installationId")) continue;
                        last[(string)d["installationId"]] = d;
                    }
                    catch { }
                }
                foreach (var d in last.Values)
                {
                    string dir = Str(d, "dir"), ns = Str(d, "namespace"), item = Str(d, "itemId"), art = Str(d, "artifactId");
                    if (dir == null || !Directory.Exists(dir) || item == null) continue;
                    if (d.TryGetValue("deleted", out var del) && del is bool b && b) continue;
                    var g = new Game
                    {
                        Id = "epic:" + item,
                        Source = "epic",
                        Dir = dir,
                        Name = Path.GetFileName(dir.TrimEnd('\\')),
                        LaunchUri = "com.epicgames.launcher://apps/" + ns + "%3A" + item + "%3A" + art + "?action=launch&silent=true",
                    };
                    string exe = Str(d, "launchExecutable");
                    if (exe != null) g.Exe = Path.Combine(dir, exe.Replace('/', '\\'));
                    // name: from the store's catalogue, or the launcher's import record
                    string itemFile = Path.Combine(v2, "import-scan", "v1-items", Str(d, "installationId") + ".item");
                    try
                    {
                        if (File.Exists(itemFile) && json.DeserializeObject(ReadShared(itemFile)) is Dictionary<string, object> it)
                        {
                            g.Name = Str(it, "DisplayName") ?? g.Name;
                            if (g.Exe == null && Str(it, "LaunchExecutable") is string le) g.Exe = Path.Combine(dir, le.Replace('/', '\\'));
                        }
                    }
                    catch { }
                    EpicCatalog(g, catalog, item, Path.Combine(v2, "images"));
                    found[g.Id] = g;
                }
            }

            // the old launcher: one .item per game
            string manifests = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests");
            if (Directory.Exists(manifests))
                foreach (var f in Directory.GetFiles(manifests, "*.item"))
                {
                    try
                    {
                        if (!(json.DeserializeObject(ReadShared(f)) is Dictionary<string, object> it)) continue;
                        string dir = Str(it, "InstallLocation"), item = Str(it, "CatalogItemId");
                        if (dir == null || item == null || !Directory.Exists(dir) || found.ContainsKey("epic:" + item)) continue;
                        if (it.TryGetValue("AppCategories", out var cats) && cats is System.Collections.IEnumerable ce && !ce.Cast<object>().Any(x => (x as string) == "games")) continue;
                        var g = new Game
                        {
                            Id = "epic:" + item,
                            Source = "epic",
                            Dir = dir,
                            Name = Str(it, "DisplayName") ?? Path.GetFileName(dir),
                            LaunchUri = "com.epicgames.launcher://apps/" + Str(it, "CatalogNamespace") + "%3A" + item + "%3A" + Str(it, "AppName") + "?action=launch&silent=true",
                        };
                        if (Str(it, "LaunchExecutable") is string le) g.Exe = Path.Combine(dir, le.Replace('/', '\\'));
                        EpicCatalog(g, catalog, item, Path.Combine(v2, "images"));
                        found[g.Id] = g;
                    }
                    catch (Exception e) { Log(e); }
                }
            return found.Values;
        }

        /// <summary>Name and pictures from the launcher's catalogue cache (it keeps the pictures too, named by their md5).</summary>
        static void EpicCatalog(Game g, Dictionary<string, object> catalog, string item, string images)
        {
            if (catalog == null || !catalog.TryGetValue(item, out var o) || !(o is Dictionary<string, object> e)) return;
            if (e.TryGetValue("item", out var io) && io is Dictionary<string, object> it) e = it;
            g.Name = Str(e, "title") ?? g.Name;
            if (!e.TryGetValue("keyImages", out var ki) || !(ki is System.Collections.IEnumerable list)) return;
            foreach (var im in list.Cast<object>().OfType<Dictionary<string, object>>())
            {
                string type = Str(im, "type"), url = Str(im, "url"), md5 = Str(im, "md5");
                string localFile = md5 != null ? Path.Combine(images, md5 + ".jpg") : null;
                if (localFile != null && !File.Exists(localFile)) localFile = null;
                // the launcher sometimes keeps only a small copy (blurry in a big cover): then download the real one
                if (localFile != null && new FileInfo(localFile).Length < 100 * 1024) localFile = null;
                if (type == "DieselGameBoxTall" || (type == "OfferImageTall" && g.CoverUrl == null)) { g.Cover = localFile ?? g.Cover; g.CoverUrl = url; }
                if (type == "DieselGameBox" || (type == "OfferImageWide" && g.HeroUrl == null)) { g.Hero = localFile ?? g.Hero; g.HeroUrl = url; }
            }
        }

        // ---------------------------------------------------------------- Steam

        static readonly HashSet<string> SteamTools = new HashSet<string> { "228980", "250820", "1070560", "1391110", "1628350", "1493710", "1826330" };

        static IEnumerable<Game> Steam()
        {
            string steam = (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string)?.Replace('/', '\\');
            if (string.IsNullOrEmpty(steam) || !Directory.Exists(steam))
                steam = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string;
            if (string.IsNullOrEmpty(steam) || !Directory.Exists(steam)) yield break;

            var libs = new List<string> { steam };
            string vdf = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
            if (File.Exists(vdf))
                foreach (Match m in Regex.Matches(ReadShared(vdf), "\"path\"\\s+\"([^\"]+)\""))
                    libs.Add(m.Groups[1].Value.Replace("\\\\", "\\"));

            foreach (var lib in libs.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string apps = Path.Combine(lib, "steamapps");
                if (!Directory.Exists(apps)) continue;
                foreach (var acf in Directory.GetFiles(apps, "appmanifest_*.acf"))
                {
                    var kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (Match m in Regex.Matches(ReadShared(acf), "\"(\\w+)\"\\s+\"([^\"]*)\""))
                        if (!kv.ContainsKey(m.Groups[1].Value)) kv[m.Groups[1].Value] = m.Groups[2].Value;
                    if (!kv.TryGetValue("appid", out var id) || SteamTools.Contains(id)) continue;
                    kv.TryGetValue("name", out var name);
                    if (name == null || name.StartsWith("Steamworks", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Proton", StringComparison.OrdinalIgnoreCase) || name.Contains("Redistributable")) continue;
                    string dir = kv.TryGetValue("installdir", out var d) ? Path.Combine(apps, "common", d) : null;
                    if (dir == null || !Directory.Exists(dir)) continue;
                    var g = new Game { Id = "steam:" + id, Source = "steam", Name = name, Dir = dir, SteamAppId = id, LaunchUri = "steam://rungameid/" + id };
                    // pictures the Steam client already has (new layout: a folder per game, maybe in a hashed subfolder)
                    string cache = Path.Combine(steam, @"appcache\librarycache");
                    g.Cover = FindSteamImage(cache, id, "library_600x900");
                    g.Hero = FindSteamImage(cache, id, "library_hero");
                    SteamUrls(g, id);
                    yield return g;
                }
            }
        }

        static string FindSteamImage(string cache, string id, string kind)
        {
            try
            {
                string old = Path.Combine(cache, id + "_" + kind + ".jpg");
                if (File.Exists(old)) return old;
                string dir = Path.Combine(cache, id);
                if (Directory.Exists(dir))
                    return Directory.GetFiles(dir, kind + "*.jpg", SearchOption.AllDirectories).OrderByDescending(f => f.Contains("_2x")).FirstOrDefault();
            }
            catch { }
            return null;
        }

        public static void SteamUrls(Game g, string appId)
        {
            g.CoverUrl = "https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/" + appId + "/library_600x900_2x.jpg";
            g.HeroUrl = "https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/" + appId + "/library_hero.jpg";
        }

        // ---------------------------------------------------------------- GOG

        static IEnumerable<Game> Gog()
        {
            using (var root = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games"))
            {
                if (root == null) yield break;
                foreach (var id in root.GetSubKeyNames())
                {
                    Game g = null;
                    using (var k = root.OpenSubKey(id))
                    {
                        string dir = k?.GetValue("path") as string, exe = k?.GetValue("exe") as string;
                        if (dir == null || !Directory.Exists(dir)) continue;
                        g = new Game
                        {
                            Id = "gog:" + id,
                            Source = "gog",
                            Name = (k.GetValue("gameName") as string) ?? Path.GetFileName(dir),
                            Dir = dir,
                            Exe = exe != null && File.Exists(exe) ? exe : GuessExe(dir, null),
                            Args = k.GetValue("launchParam") as string,
                        };
                    }
                    if (g?.Exe != null) yield return g;
                }
            }
        }

        // ---------------------------------------------------------------- PS4 (an emulator: shadPS4)

        static IEnumerable<string> Ps4Roots(JuegosSettings s) =>
            FixedDrives().Select(d => Path.Combine(d, "PS4")).Where(Directory.Exists).Concat(s.Ps4Folders.Where(Directory.Exists)).Distinct(StringComparer.OrdinalIgnoreCase);

        static IEnumerable<Game> Ps4(JuegosSettings s)
        {
            foreach (var root in Ps4Roots(s))
            {
                IEnumerable<string> dirs;
                try { dirs = new[] { root }.Concat(Directory.GetDirectories(root)).Concat(Directory.GetDirectories(root).SelectMany(d => { try { return Directory.GetDirectories(d); } catch { return new string[0]; } })); }
                catch { continue; }
                foreach (var dir in dirs)
                {
                    string sfo = Path.Combine(dir, @"sce_sys\param.sfo"), eboot = Path.Combine(dir, "eboot.bin");
                    if (!File.Exists(sfo) || !File.Exists(eboot)) continue;
                    var p = ReadSfo(sfo);
                    p.TryGetValue("TITLE", out var title);
                    p.TryGetValue("TITLE_ID", out var tid);
                    if (p.TryGetValue("CATEGORY", out var cat) && cat != null && !cat.StartsWith("g")) continue;   // patches, add-ons
                    string sys = Path.Combine(dir, "sce_sys");
                    yield return new Game
                    {
                        Id = "ps4:" + (tid ?? Path.GetFileName(dir)),
                        Source = "ps4",
                        Name = Regex.Replace(title ?? Path.GetFileName(dir), "[™®©]", "").Trim(),
                        Dir = dir,
                        Eboot = eboot,
                        Cover = File.Exists(Path.Combine(sys, "icon0.png")) ? Path.Combine(sys, "icon0.png") : null,
                        SquareCover = true,
                        Hero = new[] { "pic1.png", "pic0.png" }.Select(f => Path.Combine(sys, f)).FirstOrDefault(File.Exists),
                    };
                }
            }
        }

        static Dictionary<string, string> ReadSfo(string file)
        {
            var r = new Dictionary<string, string>();
            try
            {
                var d = File.ReadAllBytes(file);
                int kt = BitConverter.ToInt32(d, 8), dt = BitConverter.ToInt32(d, 12), n = BitConverter.ToInt32(d, 16);
                for (int i = 0; i < n; i++)
                {
                    int e = 20 + i * 16;
                    int ko = BitConverter.ToUInt16(d, e), fmt = BitConverter.ToUInt16(d, e + 2), len = BitConverter.ToInt32(d, e + 4), off = BitConverter.ToInt32(d, e + 12);
                    int kEnd = Array.IndexOf(d, (byte)0, kt + ko);
                    string key = Encoding.ASCII.GetString(d, kt + ko, kEnd - kt - ko);
                    if (fmt != 0x0404) r[key] = Encoding.UTF8.GetString(d, dt + off, len).TrimEnd('\0');
                }
            }
            catch { }
            return r;
        }

        /// <summary>shadPS4 somewhere usual, if the user hasn't said where it is.</summary>
        public static string FindPs4Emulator()
        {
            var places = new List<string>
            {
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            };
            places.AddRange(FixedDrives());
            foreach (var p in places)
            {
                var hit = FindFile(p, f => Regex.IsMatch(Path.GetFileName(f), "^shadps4.*\\.exe$", RegexOptions.IgnoreCase), 3);
                if (hit != null) return hit;
            }
            return null;
        }

        static string FindFile(string dir, Func<string, bool> match, int depth)
        {
            try
            {
                foreach (var f in Directory.GetFiles(dir, "*.exe")) if (match(f)) return f;
                if (depth <= 0) return null;
                foreach (var d in Directory.GetDirectories(dir))
                {
                    string n = Path.GetFileName(d);
                    if (n.StartsWith("$") || n.StartsWith(".") || n == "Windows" || n == "node_modules" || n == "WinSxS") continue;
                    var r = FindFile(d, match, depth - 1);
                    if (r != null) return r;
                }
            }
            catch { }
            return null;
        }

        // ---------------------------------------------------------------- games that come with their own launcher (Roblox, Minecraft...)

        class Known
        {
            public string Pattern, Name, Id, Sub, A, B, Store;
            public string[] Extra;
        }

        static readonly string AppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        static readonly string LocalData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        /// <summary>Found by their Start menu or desktop shortcut, which their launchers keep up to date.</summary>
        /// <summary>Minecraft: Java and Bedrock Edition for PC, in the Microsoft Store.</summary>
        const string Minecraft = "9NXP44L49SHJ";

        static readonly Known[] KnownLaunchers =
        {
            new Known { Pattern = "^Roblox Player$", Name = "Roblox", Id = "app:roblox", Store = "9PMF91N3LZ3M", A = "#E2231A", B = "#5C0A07", Extra = new[] { Path.Combine(LocalData, @"Roblox\Versions") } },
            // "SKlauncher", or with its version since 4.0 ("SKlauncher 4.0")
            new Known { Pattern = @"^SKlauncher( v?\d+(\.\d+)*)?$", Name = "Minecraft", Sub = "SKlauncher", Id = "app:minecraft-sklauncher", Store = Minecraft, A = "#5D9C3B", B = "#26431A", Extra = new[] { Path.Combine(AppData, ".minecraft") } },
            new Known { Pattern = "^Minecraft Launcher$", Name = "Minecraft", Sub = "Minecraft Launcher", Id = "app:minecraft", Store = Minecraft, A = "#5D9C3B", B = "#26431A", Extra = new[] { Path.Combine(AppData, ".minecraft") } },
            new Known { Pattern = "^TLauncher$", Name = "Minecraft", Sub = "TLauncher", Id = "app:minecraft-tlauncher", Store = Minecraft, A = "#5D9C3B", B = "#26431A", Extra = new[] { Path.Combine(AppData, ".minecraft") } },
            new Known { Pattern = "^Prism Launcher$", Name = "Minecraft", Sub = "Prism Launcher", Id = "app:minecraft-prism", Store = Minecraft, A = "#5D9C3B", B = "#26431A", Extra = new[] { Path.Combine(AppData, "PrismLauncher") } },
            new Known { Pattern = "^Lunar Client$", Name = "Lunar Client", Sub = "Minecraft", Id = "app:lunar", Store = Minecraft, A = "#3D7BFF", B = "#14214A", Extra = new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".lunarclient") } },
            new Known { Pattern = "^Badlion Client$", Name = "Badlion Client", Sub = "Minecraft", Id = "app:badlion", Store = Minecraft, A = "#E8833A", B = "#4A2410" },
            new Known { Pattern = "^League of Legends$", Name = "League of Legends", Sub = "Riot", Id = "app:lol", Store = "9PB301R051CQ", A = "#C8AA6E", B = "#0A1428" },
            new Known { Pattern = "^VALORANT$", Name = "VALORANT", Sub = "Riot", Id = "app:valorant", Store = "9N1NLJK9SKRN", A = "#FF4655", B = "#0F1923" },
            new Known { Pattern = "^Genshin Impact$", Name = "Genshin Impact", Sub = "HoYoverse", Id = "app:genshin", Store = "9N7TFFRRZCC9", A = "#6C8EC9", B = "#1C2744" },
        };

        static IEnumerable<Game> Launchers()
        {
            var places = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
            }.Where(Directory.Exists);
            var links = new List<string>();
            foreach (var p in places) { try { links.AddRange(Directory.GetFiles(p, "*.lnk", SearchOption.AllDirectories)); } catch { } }
            var done = new HashSet<string>();
            foreach (var k in KnownLaunchers)
            {
                var lnk = links.FirstOrDefault(l => Regex.IsMatch(Path.GetFileNameWithoutExtension(l), k.Pattern, RegexOptions.IgnoreCase));
                if (lnk == null || !done.Add(k.Id)) continue;
                string target = ShortcutTarget(lnk);
                if (target == null || !File.Exists(target)) continue;
                // the launcher's own folder (for javaw.exe in sklauncher\jre\bin: sklauncher)
                string dir = Path.GetDirectoryName(target);
                var m = Regex.Match(dir, @"^(.*?\\(sklauncher|tlauncher|\.tlauncher))\\", RegexOptions.IgnoreCase);
                if (m.Success) dir = m.Groups[1].Value;
                yield return new Game
                {
                    Id = k.Id, Source = "pc", Name = k.Name, Subtitle = k.Sub, Dir = dir, Exe = lnk,
                    ExtraDirs = k.Extra?.Where(Directory.Exists).ToArray(), TintA = k.A, TintB = k.B, NoSearch = true, StoreId = k.Store,
                };
            }
        }

        static string ShortcutTarget(string lnk)
        {
            try
            {
                dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                string t = sh.CreateShortcut(lnk).TargetPath;
                return string.IsNullOrEmpty(t) ? null : t;
            }
            catch { return null; }
        }

        // ---------------------------------------------------------------- installed programs that are games (installed on their own)

        static readonly string[] NotGames = { "Steam", "Epic Games Launcher", "GOG GALAXY", "Ubisoft Connect", "EA app", "Battle.net", "Riot Client", "Xbox", "Playnite" };

        static IEnumerable<string> LibraryFolders(JuegosSettings s) =>
            FixedDrives().SelectMany(d => new[] { Path.Combine(d, "Games"), Path.Combine(d, "Juegos") }).Where(Directory.Exists)
                .Concat(s.Folders.Where(Directory.Exists)).Distinct(StringComparer.OrdinalIgnoreCase);

        static IEnumerable<Game> Installed(JuegosSettings s)
        {
            var libs = LibraryFolders(s).ToList();
            var roots = new[]
            {
                Registry.LocalMachine.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
                Registry.LocalMachine.OpenSubKey(@"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
                Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
            };
            foreach (var root in roots.Where(r => r != null))
                using (root)
                    foreach (var keyName in root.GetSubKeyNames())
                    {
                        Game g = null;
                        try
                        {
                            using (var k = root.OpenSubKey(keyName))
                            {
                                string name = k.GetValue("DisplayName") as string, dir = (k.GetValue("InstallLocation") as string)?.Trim('"', ' ');
                                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                                if (k.GetValue("SystemComponent") is int sc && sc == 1) continue;
                                if (NotGames.Any(n => name.StartsWith(n, StringComparison.OrdinalIgnoreCase))) continue;
                                string pub = k.GetValue("Publisher") as string;
                                if (pub == "Tema Windows" || keyName.StartsWith("Steam App ") || keyName.StartsWith("EpicGames-")) continue;   // the stores' own entries are read above
                                // an installer without publisher (Inno Setup), a game engine's files, or in a games folder
                                bool standalone = keyName.EndsWith("_is1") && string.IsNullOrEmpty(pub);
                                bool inLib = libs.Any(l => Under(dir, l));
                                if (!standalone && !inLib && !LooksLikeGame(dir)) continue;
                                string icon = (k.GetValue("DisplayIcon") as string)?.Split(',')[0].Trim('"');
                                string exe = icon != null && icon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(icon) && !IsHelperExe(icon) ? icon : GuessExe(dir, name);
                                if (exe == null) continue;
                                g = new Game { Id = "pc:" + dir.TrimEnd('\\').ToLowerInvariant(), Source = "pc", Name = CleanName(name), Dir = dir.TrimEnd('\\'), Exe = exe };
                            }
                        }
                        catch { }
                        if (g != null) yield return g;
                    }
        }

        /// <summary>Each subfolder of a games folder is a game.</summary>
        static IEnumerable<Game> Folders(JuegosSettings s)
        {
            foreach (var lib in LibraryFolders(s))
            {
                string[] dirs;
                try { dirs = Directory.GetDirectories(lib); } catch { continue; }
                foreach (var dir in dirs)
                {
                    string exe = GuessExe(dir, Path.GetFileName(dir));
                    if (exe == null) continue;
                    yield return new Game { Id = "pc:" + dir.ToLowerInvariant(), Source = "pc", Name = CleanName(Path.GetFileName(dir)), Dir = dir, Exe = exe };
                }
            }
        }

        public static Game FromManual(ManualGame m)
        {
            string target = m.Path;
            return new Game
            {
                Id = m.Id,
                Source = "manual",
                Name = m.Name,
                Exe = target,
                Args = m.Args,
                Dir = target != null && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(target) : null,
            };
        }

        static readonly string[] EngineFiles =
        {
            "UnityPlayer.dll", "GameAssembly.dll", "steam_api.dll", "steam_api64.dll", "bink2w64.dll", "binkw64.dll", "binkw32.dll", "bink2w32.dll",
            "fmod.dll", "fmodex.dll", "fmodex64.dll", "fmodstudio.dll", "uwp_emu.xml", "steam_emu.ini", "OnlineFix64.dll", "galaxy64.dll", "galaxy.dll",
            "PhysX3_x64.dll", "PhysXLoader.dll", "PhysX_64.dll", "amd_ags_x64.dll", "nvngx_dlss.dll", "sl.interposer.dll", "GFSDK_Aftermath_Lib.x64.dll", "oo2core_9_win64.dll", "oo2core_8_win64.dll",
        };

        /// <summary>A game engine's tell-tale files at the top of the folder or one level down.</summary>
        public static bool LooksLikeGame(string dir)
        {
            try
            {
                if (Directory.Exists(Path.Combine(dir, @"Engine\Binaries"))) return true;
                foreach (var d in new[] { dir }.Concat(Directory.GetDirectories(dir).Take(40)))
                {
                    foreach (var f in EngineFiles) if (File.Exists(Path.Combine(d, f))) return true;
                    if (Directory.GetDirectories(d, "*_Data").Any(x => File.Exists(Path.Combine(x, "globalgamemanagers")) || File.Exists(Path.Combine(x, "data.unity3d")))) return true;
                    if (Directory.GetFiles(d, "bink*.dll").Length > 0) return true;
                }
            }
            catch { }
            return false;
        }

        static readonly Regex Helper = new Regex(@"^(unins\d*|uninstall.*|setup.*|install.*|.*redist.*|vc_?redist.*|dxsetup|dxwebsetup|dotnet.*|crash.*|.*crashhandler.*|.*crashreport.*|.*reporter.*|unitycrashhandler.*|easyanticheat.*setup.*|.*_be|battleye.*|quicksfv|7z.*|notification_helper|cef.*|.*helper|touchup|oalinst|physx.*|dxcpl|ue4prereq.*|ueprereq.*|.*prereq.*|vcredist.*|directx.*|update.*|patch.*|config.*|settings.*|benchmark.*|server.*|editor.*|modmanager.*|readme.*|language.*|register.*|activation.*|cleanup.*|.*updater.*|launcherpatcher.*)\.exe$", RegexOptions.IgnoreCase);
        static bool IsHelperExe(string f) => Helper.IsMatch(Path.GetFileName(f)) || f.IndexOf("\\_Redist", StringComparison.OrdinalIgnoreCase) >= 0 || f.IndexOf("\\Redist\\", StringComparison.OrdinalIgnoreCase) >= 0 || f.IndexOf("\\_CommonRedist", StringComparison.OrdinalIgnoreCase) >= 0 || f.IndexOf("\\__Installer", StringComparison.OrdinalIgnoreCase) >= 0 || f.IndexOf("\\CrashReport", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>The game's main exe: near the top, named like the game, and big.</summary>
        public static string GuessExe(string dir, string name)
        {
            var found = new List<(string file, int depth)>();
            void Walk(string d, int depth)
            {
                try
                {
                    foreach (var f in Directory.GetFiles(d, "*.exe")) if (!IsHelperExe(f)) found.Add((f, depth));
                    if (depth >= 3) return;
                    foreach (var sub in Directory.GetDirectories(d))
                    {
                        string n = Path.GetFileName(sub);
                        if (n.StartsWith(".") || n.StartsWith("_") || n.Equals("Engine", StringComparison.OrdinalIgnoreCase) || n.IndexOf("redist", StringComparison.OrdinalIgnoreCase) >= 0 || n.EndsWith("_Data")) continue;
                        Walk(sub, depth + 1);
                    }
                }
                catch { }
            }
            Walk(dir, 0);
            if (found.Count == 0) return null;
            string want = Norm(name ?? Path.GetFileName(dir));
            return found.OrderByDescending(x =>
            {
                string n = Norm(Path.GetFileNameWithoutExtension(x.file));
                double score = -x.depth * 3;
                if (n.Length > 0 && want.Length > 0 && (want.Contains(n) || n.Contains(want))) score += 8;
                else if (n.Length >= 3 && want.Length >= 3 && n.Substring(0, 3) == want.Substring(0, 3)) score += 3;
                if (n.Contains("launcher")) score -= 2;
                if (n.EndsWith("shipping")) score += 2;
                long size = 0; try { size = new FileInfo(x.file).Length; } catch { }
                score += Math.Min(6, Math.Log10(Math.Max(1, size)) - 4);   // 100 MB → +4
                return score;
            }).First().file;
        }

        /// <summary>The logo a Microsoft Store build carries (AppxManifest.xml), or a cover picture in the folder.</summary>
        static string FindLocalArt(string dir)
        {
            try
            {
                foreach (var n in new[] { "cover.jpg", "cover.png", "poster.jpg", "poster.png", "folder.jpg" })
                    if (File.Exists(Path.Combine(dir, n))) return Path.Combine(dir, n);
                string manifest = Path.Combine(dir, "AppxManifest.xml");
                if (!File.Exists(manifest)) return null;
                var m = Regex.Match(ReadShared(manifest), "Square310x310Logo=\"([^\"]+)\"");
                if (!m.Success) m = Regex.Match(ReadShared(manifest), "Square150x150Logo=\"([^\"]+)\"");
                if (!m.Success) return null;
                string f = Path.Combine(dir, m.Groups[1].Value);
                if (File.Exists(f)) return f;
                // logos come in scales: Square310x310Logo.scale-200.png
                string folder = Path.GetDirectoryName(f), stem = Path.GetFileNameWithoutExtension(f);
                return Directory.Exists(folder) ? Directory.GetFiles(folder, stem + "*.png").OrderByDescending(x => new FileInfo(x).Length).FirstOrDefault() : null;
            }
            catch { return null; }
        }

        static string Norm(string s) => Regex.Replace((s ?? "").ToLowerInvariant(), "[^a-z0-9]", "");

        /// <summary>"Some.Game.v1.2-GOG" → "Some Game".</summary>
        static string CleanName(string s)
        {
            s = Regex.Replace(s, @"[_\.]+", " ");
            s = Regex.Replace(s, @"\s*[\[\(]?(fitgirl|dodi|elamigos|kaos|codex|cpy|skidrow|plaza|empress|tenoke|rune|gog|repack|razor1911|flt|darksiders)[^\]\)]*[\]\)]?", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\s*[-–]?\s*v?\d+(\.\d+){1,3}[a-z]?\b.*$", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\s+[-–]\s*$", "");
            return Regex.Replace(s, @"\s{2,}", " ").Trim();
        }

        static string Str(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) && v is string s && s.Length > 0 ? s : null;

        /// <summary>Reads a file another program may have open for writing (the launchers).</summary>
        static string ReadShared(string f)
        {
            using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var r = new StreamReader(fs)) return r.ReadToEnd();
        }
    }

    // =====================================================================================
    // Pictures: download what isn't on the PC into the cache; find covers for the others on Steam
    // =====================================================================================

    public static class Covers
    {
        static Covers() { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; }

        static WebClient Client()
        {
            var w = new WebClient { Encoding = Encoding.UTF8 };
            w.Headers[HttpRequestHeader.UserAgent] = "Juegos/1.0";
            return w;
        }

        static string CacheFile(string id, string kind) =>
            Path.Combine(JuegosSettings.CacheDir, Regex.Replace(id, "[^A-Za-z0-9_-]", "_") + "_" + kind + ".jpg");

        /// <summary>Makes sure the game's pictures are on disk (downloading them if needed). Returns true if something changed.</summary>
        public static bool Fetch(Game g, JuegosSettings s)
        {
            bool changed = false;
            // standalone games and games added by hand: look the name up in the Steam store, once
            if (s.OnlineCovers && !g.NoSearch && g.SteamAppId == null && g.CoverUrl == null && g.Cover == null && g.Source != "ps4")
            {
                if (g.Data.SteamMatch == null) { g.Data.SteamMatch = SearchSteam(g.DisplayName) ?? ""; changed = true; }
                if (g.Data.SteamMatch != "") Scanner.SteamUrls(g, g.Data.SteamMatch);
            }
            if (s.OnlineCovers)
            {
                if ((g.Cover == null || !File.Exists(g.Cover)) && g.CoverUrl != null) { var f = Download(g.CoverUrl, CacheFile(g.Id, "cover")); if (f != null) { g.Cover = f; changed = true; } }
                if ((g.Hero == null || !File.Exists(g.Hero)) && g.HeroUrl != null) { var f = Download(g.HeroUrl, CacheFile(g.Id, "hero")); if (f != null) { g.Hero = f; changed = true; } }
                // newer Steam games keep their pictures under a hashed folder: the old address gives a grey filler
                string appId = g.SteamAppId ?? (string.IsNullOrEmpty(g.Data?.SteamMatch) ? null : g.Data.SteamMatch);
                if (appId != null && ((g.Cover == null || !File.Exists(g.Cover)) || (g.Hero == null || !File.Exists(g.Hero))))
                {
                    var assets = SteamAssets(appId);
                    if (assets != null)
                    {
                        if ((g.Cover == null || !File.Exists(g.Cover)) && assets.TryGetValue("library_capsule_2x", out var c)) { var f = Download(c, CacheFile(g.Id, "cover"), true); if (f != null) { g.Cover = f; changed = true; } }
                        if ((g.Hero == null || !File.Exists(g.Hero)) && assets.TryGetValue("library_hero", out var h)) { var f = Download(h, CacheFile(g.Id, "hero"), true); if (f != null) { g.Hero = f; changed = true; } }
                    }
                }
            }
            else
            {
                // only what is already in the cache
                string c = CacheFile(g.Id, "cover"), h = CacheFile(g.Id, "hero");
                if (g.Cover == null && File.Exists(c)) { g.Cover = c; changed = true; }
                if (g.Hero == null && File.Exists(h)) { g.Hero = h; changed = true; }
            }
            // still no proper cover (or only a square icon: PS4, Microsoft Store logo): the Microsoft Store has posters of Xbox and PC games
            bool poor = g.Cover == null || !File.Exists(g.Cover) || g.SquareCover;
            if ((poor || g.Hero == null || !File.Exists(g.Hero)) && g.Data?.Cover == null && (g.StoreId != null || !g.NoSearch) && g.Source != "steam" && g.Source != "epic")
                changed |= FetchStore(g, s, poor);
            if ((g.Cover == null || !File.Exists(g.Cover)) && g.LocalArt != null) { g.Cover = g.LocalArt; g.SquareCover = true; changed = true; }
            return changed;
        }

        static bool FetchStore(Game g, JuegosSettings s, bool wantCover)
        {
            bool changed = false;
            string cf = CacheFile(g.Id, "cover"), hf = CacheFile(g.Id, "hero");
            if (s.OnlineCovers)
            {
                string id = g.StoreId;
                if (id == null)
                {
                    if (g.Data.StoreMatch == null) { g.Data.StoreMatch = SearchStore(g.DisplayName) ?? ""; changed = true; }
                    if (g.Data.StoreMatch != "") id = g.Data.StoreMatch;
                }
                if (id != null && ((wantCover && !File.Exists(cf)) || ((g.Hero == null || !File.Exists(g.Hero)) && !File.Exists(hf))))
                {
                    var im = StoreImages(id);
                    if (im != null)
                    {
                        if (wantCover && im.TryGetValue("Poster", out var c)) Download(c + "?w=720", cf, true);
                        string h = im.TryGetValue("SuperHeroArt", out var sh) ? sh : im.TryGetValue("TitledHeroArt", out var th) ? th : null;
                        if ((g.Hero == null || !File.Exists(g.Hero)) && h != null) Download(h + "?w=1920", hf, true);
                    }
                }
            }
            if (wantCover && File.Exists(cf)) { g.Cover = cf; g.SquareCover = false; changed = true; }
            if ((g.Hero == null || !File.Exists(g.Hero)) && File.Exists(hf)) { g.Hero = hf; changed = true; }
            return changed;
        }

        const string StoreApi = "https://displaycatalog.mp.microsoft.com/v7.0/";

        /// <summary>The product's pictures in the Microsoft Store by purpose (Poster, SuperHeroArt…), or null.</summary>
        static Dictionary<string, string> StoreImages(string id)
        {
            try
            {
                string body;
                using (var w = Client()) body = w.DownloadString(StoreApi + "products?bigIds=" + Uri.EscapeDataString(id) + "&market=ES&languages=es-es,neutral");
                var d = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(body) as Dictionary<string, object>;
                var p = (d?["Products"] as object[])?.FirstOrDefault() as Dictionary<string, object>;
                var lp = (p?["LocalizedProperties"] as object[])?.FirstOrDefault() as Dictionary<string, object>;
                if (!(lp?["Images"] is object[] images)) return null;
                var r = new Dictionary<string, string>();
                foreach (var im in images.OfType<Dictionary<string, object>>())
                    if (im["ImagePurpose"] is string purpose && im["Uri"] is string uri && !r.ContainsKey(purpose))
                        r[purpose] = uri.StartsWith("//") ? "https:" + uri : uri;
                return r;
            }
            catch { return null; }
        }

        /// <summary>The Microsoft Store game whose name matches, or null. "EA SPORTS UFC 4" finds nothing, so it tries again without the first words.</summary>
        public static string SearchStore(string name)
        {
            var words = Regex.Split(Regex.Replace(name ?? "", "[™®©]", ""), @"\s+").Where(x => x.Length > 0).ToList();
            for (int skip = 0; skip < words.Count && (skip == 0 || words.Count - skip >= 1); skip++)
            {
                string q = string.Join(" ", words.Skip(skip));
                if (skip > 0 && Words(q).Count == 0) break;
                try
                {
                    string body;
                    using (var w = Client()) body = w.DownloadString(StoreApi + "productFamilies/autosuggest?market=ES&languages=es-ES&productFamilyNames=Games&query=" + Uri.EscapeDataString(q));
                    if (!(new JavaScriptSerializer().DeserializeObject(body) is Dictionary<string, object> d) || !(d["Results"] is object[] results)) continue;
                    var found = results.OfType<Dictionary<string, object>>().SelectMany(r => (r["Products"] as object[] ?? new object[0]).OfType<Dictionary<string, object>>())
                        .Where(x => (x["Type"] as string) == "Game")
                        .Select(x => new KeyValuePair<string, string>(x["ProductId"] as string, x["Title"] as string));
                    string best = Best(name, found);
                    if (best != null) return best;
                }
                catch { return null; }
            }
            return null;
        }

        /// <summary>The id whose name is the closest to the game's (most words in common, and the same numbers), or null.</summary>
        static string Best(string name, IEnumerable<KeyValuePair<string, string>> candidates)
        {
            var want = Words(name);
            string best = null; double bestScore = 0;
            foreach (var c in candidates)
            {
                var have = Words(c.Value);
                if (have.Count == 0 || want.Count == 0) continue;
                // "Forza Motorsport 7" is not "Forza Motorsport": a sequel shares every word but the number
                if (!new HashSet<string>(want.Where(IsNumber)).SetEquals(have.Where(IsNumber))) continue;
                double inter = want.Intersect(have).Count(), score = inter / want.Union(have).Count();
                // all the words of the shorter name in the longer one: "GTA V" in "GTA V Enhanced", "UFC 4" in "EA SPORTS UFC 4"
                if (inter == Math.Min(want.Count, have.Count) && inter >= 2) score = Math.Max(score, 0.7);
                if (score > bestScore) { bestScore = score; best = c.Key; }
            }
            return bestScore >= 0.6 ? best : null;
        }

        static bool IsNumber(string w) => Regex.IsMatch(w, @"^(\d+|ii|iii|iv|v|vi|vii|viii|ix|x)$");

        static readonly HashSet<string> failed = new HashSet<string>();

        // Steam answers a missing picture with a plain grey JPEG (a few KB) instead of a 404
        const long Filler = 10 * 1024;

        static string Download(string url, string file, bool retry = false)
        {
            if (File.Exists(file))
            {
                long len = new FileInfo(file).Length;
                if (len > Filler) return file;
                try { File.Delete(file); } catch { }
            }
            if (!retry && (failed.Contains(file) || File.Exists(file + ".none"))) return null;
            try
            {
                Directory.CreateDirectory(JuegosSettings.CacheDir);
                using (var w = Client()) w.DownloadFile(url, file + ".part");
                if (new FileInfo(file + ".part").Length <= Filler) { File.Delete(file + ".part"); return null; }
                if (File.Exists(file)) File.Delete(file);
                try { File.Delete(file + ".none"); } catch { }
                File.Move(file + ".part", file);
                return file;
            }
            catch (WebException e) when ((e.Response as HttpWebResponse)?.StatusCode == HttpStatusCode.NotFound)
            {
                // the picture doesn't exist: don't ask again
                try { File.WriteAllText(file + ".none", ""); File.Delete(file + ".part"); } catch { }
                return null;
            }
            catch { failed.Add(file); try { File.Delete(file + ".part"); } catch { } return null; }
        }

        /// <summary>The app's picture addresses from the Steam store (library_capsule_2x, library_hero…), or null.</summary>
        static Dictionary<string, string> SteamAssets(string appId)
        {
            try
            {
                string input = "{\"ids\":[{\"appid\":" + int.Parse(appId) + "}],\"context\":{\"language\":\"spanish\",\"country_code\":\"ES\"},\"data_request\":{\"include_assets\":true}}";
                string body;
                using (var w = Client()) body = w.DownloadString("https://api.steampowered.com/IStoreBrowseService/GetItems/v1/?input_json=" + Uri.EscapeDataString(input));
                var d = new JavaScriptSerializer().DeserializeObject(body) as Dictionary<string, object>;
                var items = (d?["response"] as Dictionary<string, object>)?["store_items"] as object[];
                var a = (items?.FirstOrDefault() as Dictionary<string, object>)?["assets"] as Dictionary<string, object>;
                if (a == null || !(a.TryGetValue("asset_url_format", out var fmt) && fmt is string format)) return null;
                var result = new Dictionary<string, string>();
                foreach (var kv in a)
                    if (kv.Key != "asset_url_format" && kv.Value is string name && name.Length > 0)
                        result[kv.Key] = "https://shared.akamai.steamstatic.com/store_item_assets/" + format.Replace("${FILENAME}", name);
                return result;
            }
            catch { return null; }
        }

        /// <summary>Forgets the pictures found by name (to look again with a new name).</summary>
        public static void Forget(Game g)
        {
            foreach (var k in new[] { "cover", "hero" })
            {
                string f = CacheFile(g.Id, k);
                try { File.Delete(f); File.Delete(f + ".none"); } catch { }
                failed.Remove(f);
            }
            g.Data.SteamMatch = null;
            g.Data.StoreMatch = null;
            if (g.SteamAppId == null) { g.Cover = g.Hero = g.CoverUrl = g.HeroUrl = null; }
        }

        /// <summary>The Steam app whose name matches (most words in common), or null.</summary>
        public static string SearchSteam(string name)
        {
            try
            {
                string q = Regex.Replace(name, @"\b(legacy|repack|edition|remastered|definitive|goty|complete|deluxe|ultimate)\b", "", RegexOptions.IgnoreCase).Trim();
                string body;
                using (var w = Client()) body = w.DownloadString("https://store.steampowered.com/api/storesearch/?term=" + Uri.EscapeDataString(q) + "&l=spanish&cc=ES");
                if (!(new JavaScriptSerializer().DeserializeObject(body) is Dictionary<string, object> d) || !(d["items"] is object[] items)) return null;
                return Best(name, items.OfType<Dictionary<string, object>>().Select(it => new KeyValuePair<string, string>(Convert.ToString(it["id"]), it["name"] as string)));
            }
            catch { return null; }
        }

        static HashSet<string> Words(string s) =>
            new HashSet<string>(Regex.Split((s ?? "").ToLowerInvariant().Replace("™", "").Replace("®", ""), "[^a-z0-9]+").Where(w => w.Length > 0 && !EditionWords.Contains(w)));

        /// <summary>Words that say which edition or build, not which game.</summary>
        static readonly HashSet<string> EditionWords = new HashSet<string> { "the", "of", "edition", "edici", "n", "legacy", "enhanced", "standard", "deluxe", "ultimate", "for", "pc", "windows", "xbox", "one", "series", "launcher", "game", "goty" };
    }

    // =====================================================================================
    // Playing: launch, and count the time while the game's process runs
    // =====================================================================================

    public static class Runner
    {
        public static string Launch(Game g, JuegosSettings s)
        {
            try
            {
                if (g.Source == "ps4")
                {
                    string emu = s.Ps4Emulator;
                    if (string.IsNullOrEmpty(emu) || !File.Exists(emu)) return "ps4";
                    var a = (s.Ps4Args ?? "\"{eboot}\"").Replace("{eboot}", g.Eboot).Replace("{dir}", g.Dir);
                    Process.Start(new ProcessStartInfo(emu, a) { WorkingDirectory = Path.GetDirectoryName(emu), UseShellExecute = true });
                    return null;
                }
                string exe = g.Data?.Exe;
                if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
                {
                    Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe), UseShellExecute = true });
                    return null;
                }
                if (g.LaunchUri != null)
                {
                    Process.Start(new ProcessStartInfo(g.LaunchUri) { UseShellExecute = true });
                    return null;
                }
                if (g.Exe == null || (!File.Exists(g.Exe) && !g.Exe.Contains("://"))) return "No se encuentra el ejecutable del juego. Clic derecho → Cambiar ejecutable.";
                var psi = new ProcessStartInfo(g.Exe, g.Args ?? "") { UseShellExecute = true };
                // a shortcut brings its own folder and arguments
                if (File.Exists(g.Exe) && g.Exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) psi.WorkingDirectory = Path.GetDirectoryName(g.Exe);
                Process.Start(psi);
                return null;
            }
            catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223) { return null; }   // the user said no to admin rights
            catch (Exception e) { return e.Message; }
        }

        /// <summary>The games whose files are running now (by the path of each process).</summary>
        public static HashSet<Game> Running(IEnumerable<Game> games)
        {
            var result = new HashSet<Game>();
            var dirs = games.Where(g => g.Dir != null || g.Data?.Exe != null || g.Source == "ps4").ToList();
            if (dirs.Count == 0) return result;
            var paths = Processes().Select(p => p.path).ToList();
            foreach (var g in dirs)
            {
                // a PS4 game runs inside the emulator: counted apart, while the emulator is open after launching it
                if (g.Source == "ps4") continue;
                if (paths.Any(p => IsOf(g, p))) result.Add(g);
            }
            return result;
        }

        static bool IsOf(Game g, string path) =>
            new[] { g.Dir ?? Path.GetDirectoryName(g.Data.Exe) }.Concat(g.ExtraDirs ?? new string[0]).Any(d => path.StartsWith(d.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));

        /// <summary>A window of the game, minimized or not; zero if it has none.</summary>
        public static IntPtr WindowOf(Game g, List<Game> games, JuegosSettings s)
        {
            IntPtr window = IntPtr.Zero;
            Native.EnumWindows((h, l) =>
            {
                if (!Native.IsWindowVisible(h) || Native.GetWindowTextLength(h) == 0 || GameOf(h, games, s) != g) return true;
                window = h;
                return false;
            }, IntPtr.Zero);
            return window;
        }

        /// <summary>The game a window belongs to, or null.</summary>
        public static Game GameOf(IntPtr window, IEnumerable<Game> games, JuegosSettings s)
        {
            Native.GetWindowThreadProcessId(window, out uint pid);
            IntPtr h = pid == 0 ? IntPtr.Zero : Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024); int size = sb.Capacity;
                if (!Native.QueryFullProcessImageName(h, 0, sb, ref size)) return null;
                string path = sb.ToString();
                // in the emulator, the PS4 game opened last
                if (string.Equals(path, s.Ps4Emulator, StringComparison.OrdinalIgnoreCase)) return games.Where(g => g.Source == "ps4").OrderByDescending(g => g.Data.LastPlayed).FirstOrDefault();
                return games.FirstOrDefault(g => g.Source != "ps4" && (g.Dir != null || g.Data?.Exe != null) && IsOf(g, path));
            }
            finally { Native.CloseHandle(h); }
        }

        /// <summary>Asks the game's windows to close, as with their X; with force, ends its processes.</summary>
        public static void Close(Game g, JuegosSettings s, bool force)
        {
            if (g.Source != "ps4" && g.Dir == null && g.Data?.Exe == null) return;
            foreach (var (pid, path) in Processes())
            {
                if (!(g.Source == "ps4" ? string.Equals(path, s.Ps4Emulator, StringComparison.OrdinalIgnoreCase) : IsOf(g, path))) continue;
                try { using (var p = Process.GetProcessById(pid)) { if (force) p.Kill(); else p.CloseMainWindow(); } }
                catch (Exception e) when (e is ArgumentException || e is InvalidOperationException || e is System.ComponentModel.Win32Exception) { }   // already closed, or protected
            }
        }

        static List<(int pid, string path)> Processes()
        {
            var paths = new List<(int, string)>();
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id <= 4) continue;
                    IntPtr h = Native.OpenProcess(0x1000 /*QUERY_LIMITED_INFORMATION*/, false, (uint)p.Id);
                    if (h == IntPtr.Zero) continue;
                    try
                    {
                        var sb = new StringBuilder(1024); int size = sb.Capacity;
                        if (Native.QueryFullProcessImageName(h, 0, sb, ref size)) paths.Add((p.Id, sb.ToString()));
                    }
                    finally { Native.CloseHandle(h); }
                }
                catch { }
                finally { p.Dispose(); }
            }
            return paths;
        }

        public static bool ProcessRunning(string exe)
        {
            if (string.IsNullOrEmpty(exe)) return false;
            string name = Path.GetFileNameWithoutExtension(exe);
            var ps = Process.GetProcessesByName(name);
            bool r = ps.Length > 0;
            foreach (var p in ps) p.Dispose();
            return r;
        }
    }
}

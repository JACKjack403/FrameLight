using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace FrameLight
{
    // Build on a worker, then publish a read-only snapshot to the tray.
    // No process enumeration, process memory, graphics queries, timers or network lookups.
    internal sealed class Detection
    {
        const StringComparison CI = StringComparison.OrdinalIgnoreCase;
        const string SteamMarker = @"\steamapps\common\";
        static readonly string[] Helpers = {
            "launcher", "crash", "helper", "updater", "installer", "unins", "setup", "splash",
            "editor", "config", "settings", "benchmark", "monitor", "display", "overlay",
            "anticheat", "anti-cheat", "wallpaper", "videoplayer", "server", "redist",
            "reporter", "bootstrap", "recorder", "diagnostic", "browser", "webview",
            "dump", "patcher", "screensaver", "telemetry", "conhost", "supporttool"
        };
        static readonly HashSet<string> Other = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "chrome", "msedge", "firefox", "brave", "opera", "vlc", "mpv", "potplayer",
            "obs", "obs32", "obs64", "resolve", "blender", "capcut", "jianyingpro",
            "unrealeditor", "unity", "steam", "steamwebhelper", "eadesktop", "origin",
            "start_protected_game", "playgtav", "gta5_enhanced_be", "hoyoplay", "explorer"
        };

        public string Identify(string exePath, string windowClass)
        {
            // Only names, window classes and cached paths are consulted here.
            try { return IdentifyLocal(exePath, windowClass ?? ""); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (NotSupportedException) { }
            catch (System.Security.SecurityException) { }
            return null;
        }

        static bool LocalPath(string path)
        {
            return !String.IsNullOrEmpty(path) && path.Length >= 3 && path[1] == ':' &&
                   (path[2] == '\\' || path[2] == '/');
        }

        string IdentifyLocal(string path, string cls)
        {
            if (!LocalPath(path) || !path.EndsWith(".exe", CI) || cls == "#32770" ||
                cls.StartsWith("Chrome_WidgetWin", CI) || cls.StartsWith("MozillaWindow", CI) ||
                cls.StartsWith("WindowsForms10.", CI) || cls.StartsWith("HwndWrapper", CI)) return null;
            path = Path.GetFullPath(path);
            string stem = Path.GetFileNameWithoutExtension(path);
            switch (stem.ToLowerInvariant())
            {
                case "yuanshen": case "genshinimpact": return "原神";
                case "r5apex": case "r5apex_dx11": case "r5apex_dx12": return "Apex";
            }
            if (Other.Contains(stem) || path.StartsWith(WindowsRoot, CI) ||
                path.IndexOf(@"\wallpaper_engine\", CI) >= 0 || path.IndexOf(@"\OBS Studio\", CI) >= 0 ||
                path.IndexOf(@"\__Installer\", CI) >= 0 || path.IndexOf(@"\_CommonRedist\", CI) >= 0) return null;
            foreach (string pattern in Helpers) if (stem.IndexOf(pattern, CI) >= 0) return null;
            string name;
            bool engine = cls.Equals("UnityWndClass", CI) || cls.Equals("Engine", CI) || cls.StartsWith("Godot", CI);
            if (games.TryGetValue(path, out name)) return engine || !engineOnly.Contains(path) ? name : null;
            bool unreal = cls.Equals("UnrealWindow", CI) && stem.EndsWith("-Shipping", CI) &&
                          path.IndexOf(@"\Binaries\Win", CI) >= 0;
            if (engine || unreal)
                for (string dir = Path.GetDirectoryName(path); dir != null; dir = Path.GetDirectoryName(dir))
                    if (roots.TryGetValue(dir, out name)) return name;
            return unreal && path.IndexOf(SteamMarker, CI) < 0 ? stem : null;
        }

        static readonly string WindowsRoot = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
        readonly Dictionary<string,string> games = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,string> roots = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> engineOnly = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public bool Partial { get; private set; }

        // A locked or corrupt entry must not hide other games.
        void TryRead(Action read)
        {
            try { read(); }
            catch (IOException) { Partial = true; }
            catch (UnauthorizedAccessException) { Partial = true; }
            catch (ArgumentException) { Partial = true; }
            catch (NotSupportedException) { Partial = true; }
            catch (System.Security.SecurityException) { Partial = true; }
            catch (RegexMatchTimeoutException) { Partial = true; }
        }

        static string Folder(string path)
        {
            if (!LocalPath(path) || !Char.IsLetter(path[0])) return null;
            string dir = Path.GetFullPath(path).TrimEnd('\\');
            return dir.Length > 3 && new DriveInfo(dir.Substring(0,3)).DriveType == DriveType.Fixed ? dir : null;
        }

        void Files(string dir, string pattern, int limit, Action<string> visit)
        {
            if (dir == null || !Directory.Exists(dir)) return;
            foreach (string file in Directory.EnumerateFiles(dir, pattern))
            {
                if (--limit < 0) { Partial = true; break; }
                TryRead(delegate { visit(file); });
            }
        }

        void Children(RegistryKey parent, string key, Action<RegistryKey> visit)
        {
            using (var root = parent.OpenSubKey(key))
            {
                if (root == null) return;
                foreach (string name in root.GetSubKeyNames())
                    TryRead(delegate {
                        using (var child = root.OpenSubKey(name))
                            if (child != null) visit(child);
                    });
            }
        }

        public static Detection Scan()
        {
            var list = new Detection();
            list.TryRead(delegate {
                list.Children(Registry.CurrentUser, @"Software\miHoYo\HYP", channel =>
                    list.Children(channel, "", game => list.AddEngineFolder(game.GetValue("GameInstallPath") as string, true)));
            });
            list.TryRead(list.Steam);
            list.TryRead(list.Epic);
            foreach (string key in new[]{@"Software\", @"Software\WOW6432Node\"})
            {
                list.TryRead(delegate {
                    list.Children(Registry.LocalMachine, key + "EA Games", game =>
                        list.Ea(game.GetValue("Install Dir") as string));
                });
                foreach (var hive in new[]{Registry.LocalMachine, Registry.CurrentUser})
                    list.TryRead(delegate {
                        list.Children(hive, key + @"Microsoft\Windows\CurrentVersion\Uninstall", game => {
                            string path = game.GetValue("InstallLocation", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                            if (!LocalPath(path) || path.IndexOf(SteamMarker, CI) >= 0) return;
                            string publisher = game.GetValue("Publisher") as string;
                            if (path.IndexOf(@"\EA Games\", CI) >= 0 || path.IndexOf(@"\Origin Games\", CI) >= 0 ||
                                (publisher != null && publisher.StartsWith("Electronic Arts", CI))) list.Ea(path);
                            else if (path.IndexOf(@"\Games\", CI) >= 0 || path.IndexOf(@"\Game\", CI) >= 0 ||
                                     path.IndexOf(@"\游戏\", CI) >= 0) list.AddEngineFolder(path, false);
                        });
                    });
            }
            return list;
        }

        internal void AddEngineFolder(string path, bool launcher)
        {
            string dir = Folder(path);
            Files(dir, "*.exe", 64, exe => {
                string stem = Path.GetFileNameWithoutExtension(exe);
                string data = Path.Combine(dir, stem + "_Data");
                if (!File.Exists(Path.Combine(data, "globalgamemanagers")) &&
                    !(launcher && Directory.Exists(data)) && !File.Exists(Path.ChangeExtension(exe, ".pck"))) return;
                games[exe] = stem;
                if (!launcher) engineOnly.Add(exe);
                else {
                    string info = Path.Combine(data, "app.info");
                    if (!File.Exists(info)) return;
                    using (var reader = new StringReader(ReadSmall(info))) {
                        reader.ReadLine();
                        string title = reader.ReadLine();
                        if (!String.IsNullOrWhiteSpace(title) && title.Length <= 100) games[exe] = title.Trim();
                    }
                }
            });
        }

        void Ea(string path)
        {
            string dir = Folder(path);
            if (dir == null || roots.ContainsKey(dir)) return;
            string file = Path.Combine(dir, @"__Installer\installerdata.xml");
            if (!File.Exists(file)) return;
            AddEa(dir, ReadSmall(file));
        }

        internal void AddEa(string dir, string xml)
        {
            string name = roots[dir] = Path.GetFileName(dir);
            foreach (Match m in Regex.Matches(xml, @"<filePath\b[^>]*>\s*([^<]+)</filePath>",
                                              RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(50))) {
                string relative = m.Groups[1].Value.Trim().Trim('"').Replace('/', '\\');
                if (relative.StartsWith(@"[INSTALLDIR]\", CI)) relative = relative.Substring(@"[INSTALLDIR]\".Length);
                AddLaunch(dir, relative, name);
            }
        }

        void AddLaunch(string dir, string relative, string name)
        {
            if (!relative.EndsWith(".exe", CI) || relative.StartsWith(@"\\", CI)) return;
            string exe = Path.GetFullPath(Path.Combine(dir, relative));
            if (exe.StartsWith(dir + "\\", CI)) games[exe] = name;
        }

        void Epic()
        {
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                                         @"Epic\EpicGamesLauncher\Data\Manifests");
            Files(folder, "*.item", 512, file => AddEpic(ReadSmall(file)));
        }

        internal void AddEpic(string json)
        {
            string dir = Folder(Field(json, "InstallLocation", true));
            if (dir == null) return;
            string main = Field(json, "MainGameAppName", true);
            if (main.Length > 0 && !main.Equals(Field(json, "AppName", true), CI)) return;
            if (!Regex.IsMatch(json, @"""AppCategories""\s*:\s*\[[^\]]*""games""", RegexOptions.IgnoreCase,
                TimeSpan.FromMilliseconds(50))) return;
            string name = Field(json, "DisplayName", true);
            if (name.Length == 0) name = Path.GetFileName(dir);
            roots[dir] = name;
            AddLaunch(dir, Field(json, "LaunchExecutable", true), name);
        }

        void Steam()
        {
            string home = Folder(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string);
            if (home == null) return;
            var libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {home};
            string vdf = Path.Combine(home, @"steamapps\libraryfolders.vdf");
            if (File.Exists(vdf)) TryRead(delegate {
                foreach (Match m in Regex.Matches(ReadSmall(vdf), @"""path""\s+""([^""]+)""")) {
                    string dir = Folder(m.Groups[1].Value.Replace(@"\\", @"\"));
                    if (dir != null) libraries.Add(dir);
                }
            });
            foreach (string dir in libraries) TryRead(delegate {
                string apps = Path.Combine(dir, "steamapps");
                Files(apps, "appmanifest_*.acf", 1500, file => {
                    string text = ReadSmall(file);
                    uint id;
                    if (!UInt32.TryParse(Field(text, "appid", false), out id) || id == 431960 || id == 1905180) return;
                    string folder = Field(text, "installdir", false), name = Field(text, "name", false);
                    if (name.Length == 0 || folder.Length == 0 || folder != Path.GetFileName(folder) || folder == ".." || folder == ".") return;
                    string root = Path.Combine(apps, "common", folder);
                    string fields;
                    bool? game = SteamGame(home, id, out fields);
                    if (game == false) return;
                    roots[root] = name;
                    if (game != true) return;
                    foreach (string relative in fields.Split('\0'))
                        if (relative.EndsWith(".exe", CI)) TryRead(delegate { AddLaunch(root, relative, name); });
                    if (File.Exists(Path.Combine(root, "steam_api64.dll")) || File.Exists(Path.Combine(root, "steam_api.dll")))
                        Files(root, "*.exe", 64, exe => games[exe] = name);
                });
            });
        }

        static string ReadSmall(string file)
        {
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream, Encoding.UTF8))
                return stream.Length <= 512 * 1024 ? reader.ReadToEnd() : "";
        }

        static string Field(string text, string key, bool json)
        {
            Match m = Regex.Match(text, "\"" + key + "\"" + (json ? @"\s*:\s*" : @"\s+") +
                @"""((?:[^""\\]|\\.)*)""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50));
            return m.Success ? Regex.Unescape(m.Groups[1].Value) : "";
        }

        // Steam v42 stores one local metadata shard per MurmurHash3 bucket.
        // Layout reference https://github.com/xPaw/SteamAppInfo
        // Read only this product's small metadata record, never the whole app cache.
        internal static bool? SteamGame(string home, uint id, out string fields)
        {
            fields = "";
            uint h = id;
            unchecked
            {
                h = (h ^ (h >> 16)) * 0x85ebca6bU;
                h = (h ^ (h >> 13)) * 0xc2b2ae35U;
                h = (h ^ (h >> 16)) & 255;
            }
            string file = Path.Combine(home, @"appcache\appinfo\appinfo_" + h.ToString("x2") + ".vdf");
            if (!File.Exists(file)) return null;
            using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var br = new BinaryReader(f))
            {
                if (br.ReadUInt32() != 0x0756442a) return null;
                f.Position = 16;
                int count = br.ReadInt32(), index = br.ReadInt32();
                br.ReadUInt32();
                int keys = br.ReadInt32();
                if (count < 1 || count > 16384 || index < 0 || index > 4194304 || keys < 1 || keys > 1048576) return null;
                f.Position = 44;
                for (int i = 0; i < count && f.Position + 16 <= 44 + index; i++)
                {
                    uint app = br.ReadUInt32();
                    long offset = br.ReadUInt32();
                    int length = br.ReadInt32();
                    uint summary = br.ReadUInt32();
                    if (summary > 44 + index - f.Position) return null;
                    f.Position += summary;
                    if (app != id) continue;
                    if (length < 44 || length > 1048576 || 44 + index + keys + offset + length > f.Length) return null;
                    f.Position = 44 + index;
                    string[] table = Encoding.UTF8.GetString(br.ReadBytes(keys)).Split('\0');
                    int typeKey = Array.IndexOf(table, "type");
                    if (typeKey < 0) return null;
                    f.Position = 44 + index + keys + offset + 20;
                    byte[] payload = br.ReadBytes(length - 20);
                    // The common/type string is near the start of the record. Reject tools, apps and DLC.
                    for (int j = 24; j < 512 && j + 5 < payload.Length; j++)
                    {
                        if (payload[j] != 1 || BitConverter.ToInt32(payload, j + 1) != typeKey) continue;
                        int stop = Array.IndexOf(payload, (byte)0, j + 5);
                        if (stop < 0) return null;
                        string type = Encoding.ASCII.GetString(payload, j + 5, stop - j - 5);
                        if (!type.Equals("game", CI) && !type.Equals("demo", CI)) return false;
                        fields = Encoding.UTF8.GetString(payload).Replace('/', '\\');
                        return true;
                    }
                    return null;
                }
                return null;
            }
        }
    }
}

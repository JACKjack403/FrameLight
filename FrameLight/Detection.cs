using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace FrameLight
{
    // Called off the UI thread when the foreground process changes.
    // No process enumeration, process memory, graphics queries, timers or network lookups.
    internal static class Detection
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

        public static string Identify(string exePath, string windowClass)
        {
            // Incomplete or changing installation files are normal during updates.
            try { return IdentifyLocal(exePath, windowClass ?? ""); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (NotSupportedException) { }
            catch (System.Security.SecurityException) { }
            catch (RegexMatchTimeoutException) { }
            return null;
        }

        static bool LocalPath(string path)
        {
            return !String.IsNullOrEmpty(path) && path.Length >= 3 && path[1] == ':' &&
                   (path[2] == '\\' || path[2] == '/');
        }

        static string IdentifyLocal(string path, string cls)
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
            if (Other.Contains(stem) || path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\", CI) ||
                path.IndexOf(@"\wallpaper_engine\", CI) >= 0 || path.IndexOf(@"\OBS Studio\", CI) >= 0 ||
                path.IndexOf(@"\__Installer\", CI) >= 0 || path.IndexOf(@"\_CommonRedist\", CI) >= 0) return null;
            foreach (string pattern in Helpers) if (stem.IndexOf(pattern, CI) >= 0) return null;
            string dir = Path.GetDirectoryName(path);
            bool unity = cls.Equals("UnityWndClass", CI) && File.Exists(Path.Combine(dir, "UnityPlayer.dll")) &&
                         File.Exists(Path.Combine(dir, stem + @"_Data\globalgamemanagers"));
            bool unreal = cls.Equals("UnrealWindow", CI) && stem.EndsWith("-Shipping", CI) &&
                          dir.IndexOf(@"\Binaries\Win", CI) >= 0;
            bool godot = (cls.Equals("Engine", CI) || cls.StartsWith("Godot", CI)) &&
                         File.Exists(Path.ChangeExtension(path, ".pck"));
            bool engine = unity || unreal || godot;

            int marker = path.IndexOf(SteamMarker, CI);
            if (marker >= 0)
            {
                int end = path.IndexOf('\\', marker + SteamMarker.Length);
                if (end <= marker + SteamMarker.Length) return null;
                string root = path.Substring(0, end);
                string apps = Path.GetDirectoryName(Path.GetDirectoryName(root));
                Product product = SteamProduct(apps, Path.GetFileName(root));
                if (product == null || product.Id == 431960 || product.Id == 1905180) return null;
                bool exact;
                bool? game = SteamGame(product.Id, path.Substring(end + 1), out exact);
                if (game == false) return null;
                if (engine || (game == true && (exact || File.Exists(Path.Combine(dir, "steam_api64.dll")) ||
                    File.Exists(Path.Combine(dir, "steam_api.dll"))))) return product.Name;
                return null;
            }

            // Only query store metadata for a foreground candidate. Never crawl a library tree.
            bool epic = path.IndexOf(@"\Epic Games\", CI) >= 0 || Directory.Exists(Path.Combine(dir, ".egstore"));
            if (epic)
            {
                string match = EpicProduct(path, engine);
                if (match != null) return match;
            }
            string eaFile = Path.Combine(dir, @"__Installer\installerdata.xml");
            if (path.IndexOf(@"\EA Games\", CI) >= 0 || path.IndexOf(@"\Origin Games\", CI) >= 0 ||
                File.Exists(eaFile))
            {
                for (var parent = new DirectoryInfo(dir); parent != null && parent.Parent != null;
                     parent = parent.Parent)
                {
                    string xml = Path.Combine(parent.FullName, @"__Installer\installerdata.xml");
                    if (!File.Exists(xml)) continue;
                    string relative = path.Substring(parent.FullName.Length + 1);
                    if (engine || EaEntry(ReadSmall(xml), relative)) return parent.Name;
                }
            }
            // A Unity or Godot window alone can also be a creative tool.
            if (unreal || (engine && (path.IndexOf(@"\Games\", CI) >= 0 ||
                path.IndexOf(@"\Game\", CI) >= 0 || path.IndexOf(@"\游戏\", CI) >= 0))) return stem;
            return null;
        }

        static string ReadSmall(string file)
        {
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream, Encoding.UTF8))
                return stream.Length <= 512 * 1024 ? reader.ReadToEnd() : "";
        }

        static string EpicProduct(string path, bool engine)
        {
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                                         @"Epic\EpicGamesLauncher\Data\Manifests");
            if (!Directory.Exists(folder)) return null;
            int count = 0;
            foreach (string file in Directory.EnumerateFiles(folder, "*.item"))
            {
                if (++count > 512) break;
                string product = EpicEntry(ReadSmall(file), path, engine);
                if (product != null) return product;
            }
            return null;
        }

        internal static bool EaEntry(string xml, string relative)
        {
            foreach (Match m in Regex.Matches(xml, @"<filePath\b[^>]*>\s*([^<]+)</filePath>",
                         RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(50)))
            {
                string value = m.Groups[1].Value.Trim().Trim('"').Replace('/', '\\');
                if (value.Equals(relative, CI) || value.EndsWith("\\" + relative, CI)) return true;
            }
            return false;
        }

        internal static string EpicEntry(string json, string path, bool engine)
        {
            string root = Field(json, "InstallLocation", true).Replace('/', '\\').TrimEnd('\\');
            if (!LocalPath(root) || !path.StartsWith(root + "\\", CI)) return null;
            string launch = Field(json, "LaunchExecutable", true).Replace('/', '\\');
            string main = Field(json, "MainGameAppName", true);
            if (main.Length > 0 && !main.Equals(Field(json, "AppName", true), CI)) return null;
            if (!engine && !path.Equals(root + "\\" + launch, CI)) return null;
            if (!Regex.IsMatch(json, @"""AppCategories""\s*:\s*\[[^\]]*""games""", RegexOptions.IgnoreCase,
                TimeSpan.FromMilliseconds(50))) return null;
            string name = Field(json, "DisplayName", true);
            return name.Length > 0 ? name : Path.GetFileName(root);
        }

        static string Field(string text, string key, bool json)
        {
            Match m = Regex.Match(text, "\"" + key + "\"" + (json ? @"\s*:\s*" : @"\s+") +
                @"""((?:[^""\\]|\\.)*)""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50));
            return m.Success ? Regex.Unescape(m.Groups[1].Value) : "";
        }

        sealed class Product { public uint Id; public string Name; }
        sealed class Library
        {
            public DateTime Stamp;
            public Dictionary<string, Product> Products = new Dictionary<string, Product>(StringComparer.OrdinalIgnoreCase);
        }
        static readonly Dictionary<string, Library> Libraries = new Dictionary<string, Library>(StringComparer.OrdinalIgnoreCase);
        static Product SteamProduct(string apps, string folder)
        {
            lock (Libraries)
            {
                DateTime stamp = Directory.GetLastWriteTimeUtc(apps);
                Library library;
                if (!Libraries.TryGetValue(apps, out library) || stamp != library.Stamp)
                {
                    library = new Library { Stamp = stamp };
                    int count = 0;
                    foreach (string acf in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
                    {
                        if (++count > 1500) break;
                        string text = ReadSmall(acf);
                        uint id;
                        if (!UInt32.TryParse(Field(text, "appid", false), out id)) continue;
                        string dir = Field(text, "installdir", false);
                        string name = Field(text, "name", false);
                        if (name.Length > 0 && dir.Length > 0) library.Products[dir] = new Product { Id = id, Name = name };
                    }
                    Libraries[apps] = library;
                }
                Product result;
                return library.Products.TryGetValue(folder, out result) ? result : null;
            }
        }

        // Steam v42 stores one local metadata shard per MurmurHash3 bucket.
        // Layout reference https://github.com/xPaw/SteamAppInfo
        // Read only this product's small metadata record, never the whole app cache.
        internal static bool? SteamGame(uint id, string relative, out bool exact)
        {
            exact = false;
            string home = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
            if (!LocalPath(home)) return null;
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
                        string fields = Encoding.UTF8.GetString(payload).Replace('/', '\\');
                        exact = fields.IndexOf("\0" + relative + "\0", CI) >= 0 ||
                                fields.IndexOf("\0.\\" + relative + "\0", CI) >= 0;
                        return true;
                    }
                    return null;
                }
                return null;
            }
        }
    }
}

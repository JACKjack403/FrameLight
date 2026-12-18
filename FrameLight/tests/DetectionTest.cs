using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace FrameLight
{
    internal static class DetectionTest
    {
        static Detection list = new Detection();
        static int cases;
        static void Expect(string path, string cls, string expected)
        {
            string actual = list.Identify(path, cls);
            if (actual != expected) throw new Exception(path + ": " + actual + " expected " + expected);
            cases++;
        }

        public static void Main(string[] args)
        {
            Expect(@"C:\Program Files\Genshin Impact\GenshinImpact.exe", "UnityWndClass", "原神");
            Expect(@"D:\原神\YuanShen.exe", "UnityWndClass", "原神");
            Expect(@"D:\Apex\r5apex.exe", "Respawn001", "Apex");
            Expect(@"D:\Apex\r5apex_DX11.exe", "", "Apex");
            Expect(@"D:\Apex\r5apex_DX12.exe", "", "Apex");
            Expect(@"D:\Apex\r5apex_DX12.exe", "#32770", null);
            Expect(@"D:\Apex\EAAntiCheat.GameServiceLauncher.exe", "Respawn001", null);
            Expect(@"D:\游戏\launcher.exe", "UnityWndClass", null);
            Expect(@"D:\Games\UnrealEditor.exe", "UnrealWindow", null);
            Expect(@"D:\Games\record.exe", "UnityWndClass", null);
            Expect(@"D:\Demo\Binaries\Win64\Demo-Win64-Shipping.exe", "UnrealWindow", "Demo-Win64-Shipping");
            Expect(@"D:\Demo\Binaries\Win64\Demo-Win64-Shipping.exe", "Chrome_WidgetWin_1", null);
            Expect(@"D:\steamapps\common\OBS Studio\bin\64bit\obs64.exe", "QtWindow", null);
            Expect(@"D:\steamapps\common\wallpaper_engine\wallpaper64.exe", "", null);
            Expect(@"\\server\share\Games\YuanShen.exe", "", null);
            Expect(null, null, null);
            Expect("YuanShen.exe", "", null);
            const string epic = @"{""InstallLocation"":""D:\\Epic Games\\Alpine"",""AppCategories"":[""games"",""applications""],""LaunchExecutable"":""Bin/Alpine.exe"",""DisplayName"":""Alpine""}";
            const string exe = @"D:\Epic Games\Alpine\Bin\Alpine.exe";
            string drive = Path.GetPathRoot(Path.GetTempPath()).Substring(0,2);
            string epicPath = exe.Replace("D:", drive);
            string json = epic.Replace("D:", drive);
            list.AddEpic(json.Replace("games", "tools"));
            Expect(epicPath, "", null);
            list.AddEpic(json);
            Expect(epicPath, "", "Alpine");
            Expect(epicPath.Replace("Bin", "Other"), "", null);
            Expect(epicPath.Replace("Alpine\\", "Alpine2\\"), "UnityWndClass", null);
            const string ea = @"<game><filePath>[INSTALLDIR]\bin\Alpine.exe</filePath></game>";
            list.AddEa(@"D:\EA\Alpine", ea);
            Expect(@"D:\EA\Alpine\bin\Alpine.exe", "", "Alpine");
            Expect(@"D:\EA\Alpine\pine.exe", "", null);
            string temp = Path.Combine(Path.GetTempPath(), "FrameLightDetectionTest-" + Guid.NewGuid().ToString("N"));
            string game = Path.Combine(temp, "Games");
            string data = Path.Combine(game, "Demo_Data");
            string dll = Path.Combine(game, "UnityPlayer.dll");
            string marker = Path.Combine(data, "globalgamemanagers");
            Directory.CreateDirectory(data);
            try
            {
                File.WriteAllText(dll, "");
                File.WriteAllText(marker, "");
                File.WriteAllText(Path.Combine(game, "Demo.exe"), "");
                Expect(Path.Combine(game, "Demo.exe"), "UnityWndClass", null);
                list.AddEngineFolder(game, false);
                File.Delete(marker);
                Expect(Path.Combine(game, "Demo.exe"), "UnityWndClass", "Demo");
                Expect(Path.Combine(game, "Demo.exe"), "QtWindow", null);
                Expect(Path.Combine(game, "Test.exe"), "UnityWndClass", null);
                list = new Detection();
                list.AddEngineFolder(game, false);
                Expect(Path.Combine(game, "Demo.exe"), "UnityWndClass", null);
            }
            finally
            {
                File.Delete(Path.Combine(game, "Demo.exe"));
                File.Delete(dll);
                File.Delete(marker);
                Directory.Delete(data);
                Directory.Delete(game);
                Directory.Delete(temp);
            }
            Console.WriteLine("Portable checks passed: " + cases);
            if (args.Length > 0 && args[0] == "--local")
            {
                string home = (string)Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null);
                Stopwatch watch = Stopwatch.StartNew();
                foreach (uint id in new uint[] { 1172470, 431960, 1905180, 646570, 391540, 870780, 403640 })
                {
                    string fields;
                    bool? got = Detection.SteamGame(home, id, out fields);
                    bool exact = fields.IndexOf("\0UNDERTALE.exe\0", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (got != (id != 431960 && id != 1905180) || exact != (id == 391540))
                        throw new Exception("Steam category or metadata mismatch " + id + " " + got + " " + exact);
                }
                Console.WriteLine("Steam v42 checks passed in {0:0.0}ms", watch.Elapsed.TotalMilliseconds);
                watch.Restart();
                list = Detection.Scan();
                Console.WriteLine("Scan: {0:0.0}ms, partial={1}", watch.Elapsed.TotalMilliseconds, list.Partial);
                watch.Restart();
                string planet = (string)Registry.GetValue(@"HKEY_CURRENT_USER\Software\miHoYo\HYP\1_1\hyg_cn", "GameInstallPath", null);
                if (planet != null) {
                    Expect(Path.Combine(planet, "PetitPlanet.exe"), "UnityWndClass", "星布谷地");
                    Expect(Path.Combine(planet, "PetitPlanet.exe"), "", "星布谷地");
                    Expect(Path.Combine(planet, "UnityCrashHandler64.exe"), "", null);
                    Expect(Path.Combine(planet, "Unrelated.exe"), "UnityWndClass", null);
                }
                Expect(Path.Combine(home, @"steamapps\common\Control\Control_DX12.exe"), "GameWindow", "Control Ultimate Edition");
                Expect(Path.Combine(home, @"steamapps\common\SlayTheSpire\SlayTheSpire.exe"), "", "Slay the Spire");
                Expect(Path.Combine(home, @"steamapps\common\Control\VC_redist.x64.exe"), "", null);
                Expect(@"D:\SteamLibrary\steamapps\common\Undertale\UNDERTALE.exe", "", "Undertale");
                Expect(@"D:\SteamLibrary\steamapps\common\Stardew Valley\Stardew Valley.exe", "", "Stardew Valley");
                Expect(@"D:\SteamLibrary\steamapps\common\Stardew Valley\createdump.exe", "", null);
                Expect(@"D:\SteamLibrary\steamapps\common\Goose Goose Duck\Goose Goose Duck.exe", "UnityWndClass", "Goose Goose Duck");
                Expect(@"D:\SteamLibrary\steamapps\common\Goose Goose Duck\UnityCrashHandler64.exe", "", null);
                Expect(@"D:\SteamLibrary\steamapps\common\Apex Legends\r5apex_dx12.exe", "", "Apex");
                Console.WriteLine("Installed games passed in {0:0.0}ms. Total {1}", watch.Elapsed.TotalMilliseconds, cases);
            }
        }
    }
}

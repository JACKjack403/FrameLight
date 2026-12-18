using System;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace FrameLight {
    internal sealed class Settings {
        const string Run=@"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Key="FrameLight";
        static string AutoCommand {get{return "\""+Application.ExecutablePath+"\" --tray";}}
        static readonly string Home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),Key);
        static readonly string FilePath=Path.Combine(Home,"display.ini");
        public static readonly int[] Fonts={15,18,22};
        public static readonly int[] Drops={15,25,35,0};
        public static readonly int[] FpsWindows={100,250,500,1000}, LowWindows={1000,2000,3000,5000};
        public int FpsMs=1000, LowMs=5000;
        public bool Enabled=true;
        public int FontSize=18, Threshold=25;
        public bool Auto {
            get {
                using(RegistryKey key=Registry.CurrentUser.OpenSubKey(Run))
                    return key!=null && string.Equals(key.GetValue(Key) as string,AutoCommand,StringComparison.OrdinalIgnoreCase);
            }
            set {
                using(RegistryKey key=Registry.CurrentUser.CreateSubKey(Run)) {
                    object old=key.GetValue(Key);
                    if(old!=null && !string.Equals(old as string,AutoCommand,StringComparison.OrdinalIgnoreCase))
                        throw new IOException("已有其他同名登录启动项，已保留原有设置。");
                    if(value) key.SetValue(Key,AutoCommand);
                    else key.DeleteValue(Key,false);
                }
            }
        }
        public Settings() {
            if(!File.Exists(FilePath)) return;
            foreach(string s in File.ReadAllLines(FilePath)) {
                string[] item=s.Split('=');
                int n;
                if(item.Length!=2 || !int.TryParse(item[1],out n))continue;
                if(item[0]=="FpsMs" && Array.IndexOf(FpsWindows,n)>=0) FpsMs=n;
                if(item[0]=="LowMs" && Array.IndexOf(LowWindows,n)>=0) LowMs=n;
                if(item[0]=="Enabled") Enabled=n!=0;
                if(item[0]=="Font" && Array.IndexOf(Fonts,n)>=0) FontSize=n;
                if(item[0]=="Drop" && Array.IndexOf(Drops,n)>=0) Threshold=n;
            }
        }
        public void Save() {
            Directory.CreateDirectory(Home);
            string name=FilePath+".new";
            File.WriteAllLines(name,new[]{"Enabled="+(Enabled?1:0),"Font="+FontSize,"Drop="+Threshold,"FpsMs="+FpsMs,"LowMs="+LowMs});
            if(File.Exists(FilePath)) File.Replace(name,FilePath,null);
            else File.Move(name,FilePath);
        }
        public static void LastError(string message) {
            try {Directory.CreateDirectory(Home);
                 File.WriteAllText(Path.Combine(Home,"last-error.txt"),DateTime.Now.ToString("s")+"  "+message);}
            catch {}
        }
    }
}

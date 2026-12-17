using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Windows.Forms;

class Launcher {
    // 首次启动时只复制与采帧进程校验值一致的 Intel 客户端。
    const string Digest="B63DBB9C6A6BA48BFE06FD0F65D6732B4AC3FE84F016384731F8C94B4A7C418C";
    static bool Matches(string file) {
        if(!File.Exists(file)) return false;
        using(var sha=SHA256.Create())
        using(var stream=File.OpenRead(file))
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","")==Digest;
    }
    static void Prepare(string root) {
        string dir=Path.Combine(root,"ApexCapture");
        string dest=Path.Combine(dir,"PresentMonAPI2-IGS.dll");
        if(Matches(dest)) return;
        if(File.Exists(dest)) throw new IOException("已有客户端校验失败，请重新解压到空文件夹。");
        string cmd="(Get-AppxPackage -Name AppUp.IntelArcSoftware).InstallLocation";
        var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"),
            "-NoProfile -NonInteractive -Command \""+cmd+"\"") {
            CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true
        };
        string location;
        using(var p=Process.Start(info)) {
            if(!p.WaitForExit(15000)) {p.Kill();throw new IOException("查询 Intel Graphics Software 超时。");}
            location=p.StandardOutput.ReadToEnd().Trim();
        }
        string src=Path.Combine(location,@"VFS\ProgramFilesX64\Intel\Intel Graphics Software\PresentMonAPI2.dll");
        if(!Path.IsPathRooted(location)||!Matches(src))
            throw new IOException("没有找到匹配的 Intel Graphics Software 客户端 (PresentMon 2.5.1.1)。请查看 README 中的兼容性说明。");
        Directory.CreateDirectory(dir);
        using(var input=File.OpenRead(src)) using(var output=new FileStream(dest,FileMode.CreateNew,FileAccess.Write)) input.CopyTo(output);
        if(!Matches(dest)) throw new IOException("Intel 客户端校验失败。");
    }
    [STAThread] static int Main(string[] args) {
        bool check=args.Length==1 && args[0]=="--check-only";
        try {
            string root=AppDomain.CurrentDomain.BaseDirectory;
            string folder=Path.Combine(root,"FrameLight");
            string exe=Path.Combine(folder,"FrameLight.exe");
            if(!File.Exists(exe)||!File.Exists(Path.Combine(folder,"FrameLightReader.exe")))
                throw new IOException("请先完整解压 ZIP 文件。");
            Prepare(root);
            if(!check) Process.Start(new ProcessStartInfo(exe){WorkingDirectory=folder,UseShellExecute=false});
            return 0;
        } catch(Exception e) {
            if(!check) MessageBox.Show(e.Message,"FrameLight",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            return 1;
        }
    }
}


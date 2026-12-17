using System;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace FrameLight {
    internal static class Windows {
        public delegate void WinEvent(IntPtr hook,uint what,IntPtr window,int obj,int child,uint thread,uint when);
        [DllImport("user32")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] public static extern IntPtr SetWinEventHook(uint a,uint b,IntPtr h,WinEvent callback,uint pid,uint tid,uint flags);
        [DllImport("user32")] public static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32")] static extern bool GetClientRect(IntPtr h, out Rectangle rect);
        [DllImport("user32")] static extern bool ClientToScreen(IntPtr h, ref Point p);
        [DllImport("user32")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder text,int length);
        [DllImport("kernel32")] static extern IntPtr OpenProcess(uint rights,bool inherit,int pid);
        [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageName(
            IntPtr handle, uint flags, StringBuilder text, ref int length);
        [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
        public static int Pid(IntPtr h) {int pid; GetWindowThreadProcessId(h, out pid); return pid;}
        public static string PathOf(int pid) {
            IntPtr h=OpenProcess(0x1000,false,pid);
            if(h==IntPtr.Zero) return null;
            try{
                var sb=new StringBuilder(2048);
                int len=sb.Capacity;
                return QueryFullProcessImageName(h,0,sb,ref len) ? sb.ToString() : null;
            } finally {CloseHandle(h);}
        }
        public static string Class(IntPtr h) {
            var c=new StringBuilder(256); GetClassName(h,c,c.Capacity); return c.ToString();
        }
        public static bool Corner(IntPtr h,out Point at) {
            Rectangle r;
            at=Point.Empty;
            return h!=IntPtr.Zero && IsWindowVisible(h) && !IsIconic(h) &&
                GetClientRect(h,out r) && r.Width>=320 && r.Height>=180 && ClientToScreen(h,ref at);
        }
    }
    internal static class Probe {
        // Restricted to the disposable test target. No watcher, autostart,
        // tray, user settings, or writes to v3's records in this mode.
        [STAThread]
        public static int Main(string[] args) {
            Windows.SetProcessDpiAwarenessContext(new IntPtr(-4));
            int pid;
            if(args.Length!=4 || args[0]!="--probe" || !int.TryParse(args[1],out pid) ||
               !string.Equals(Path.GetFileName(Windows.PathOf(pid)),"D3DProbe.exe",StringComparison.OrdinalIgnoreCase)) return 2;
            bool show=args[2]=="1";
            try {
                using(Process target=Process.GetProcessById(pid))
                using(StreamWriter log=new StreamWriter(new FileStream(args[3],FileMode.CreateNew,FileAccess.Write,FileShare.Read)))
                using(Overlay hud=show ? new Overlay() : null)
                using(Timer timer=new Timer{Interval=Channel.DisplayInterval}) {
                    log.AutoFlush=true;
                    log.WriteLine("qpc_ms,pid,worker_pid,frame_qpc_ms,age_ms,fps,low,alert,visible,paints,source");
                    double last=0;
                    Channel channel=null;
                    timer.Tick+=delegate {
                        if(target.HasExited) {Application.ExitThread(); return;}
                        IntPtr h=Windows.GetForegroundWindow();
                        Point corner;
                        if(Windows.Pid(h)!=pid || !Windows.Corner(h,out corner)) {
                            if(channel!=null){channel.Dispose();channel=null;}
                            if(show) hud.Hide();
                            return;
                        }
                        if(channel==null) channel=new Channel(pid,false,25);
                        Frame frame=channel.Read(25);
                        if(channel.Error!=null) {File.WriteAllText(args[3]+".error",channel.Error);Application.ExitThread();return;}
                        if(frame==null) {
                            if(show && channel.WarmingUp)hud.Render(h,corner,18,-1,-1,false);
                            else if(show)hud.Hide();
                            return;
                        }
                        if(show) hud.Render(h,corner,18,frame.Fps,frame.Low,frame.Red);
                        if(frame.Time==last) return;
                        last=frame.Time;
                        double now=Channel.Now;
                        log.WriteLine(string.Format(CultureInfo.InvariantCulture,
                            "{0:F3},{1},{2},{3:F3},{4:F3},{5},{6},{7},{8},{9},{10}",
                            now,pid,frame.Worker,last,now-last,frame.Fps,frame.Low<1?"":frame.Low.ToString(),
                            frame.Red?1:0,show && hud.Visible?1:0,show?hud.Paints:0,frame.Source));
                    };
                    timer.Start();
                    try {Application.Run();} finally {if(channel!=null)channel.Dispose();}
                }
                return 0;
            } catch(Exception ex){File.WriteAllText(args[3]+".error",ex.ToString());return 3;}
        }
    }
}

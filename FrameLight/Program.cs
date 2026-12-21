using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Timer=System.Windows.Forms.Timer;

namespace FrameLight {
    static class Program {
        [STAThread]
        public static int Main(string[] args) {
            if(args.Length>0 && args[0]=="--probe") return Probe.Main(args);
            Windows.SetProcessDpiAwarenessContext(new IntPtr(-4));
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string mode=args.Length==0?"":args[0];
            if(mode=="--preview" && args.Length==2) {Preferences.Export(args[1]); return 0;}
            try {
                bool first;
                using(var mutex=new Mutex(true,@"Local\FrameLight.Tray.v1",out first))
                using(var open=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\FrameLight.Open.v1")) {
                    if(!first) {if(mode=="")open.Set(); return 0;}
                    Settings options=new Settings();
                    if(mode=="--install") {options.Auto=true; options.Save();}
                    using(Tray app = new Tray(options,open)) {
                        if(mode=="") app.ShowPreferences();
                        Application.Run(app);
                    }
                }
                return 0;
            } catch(Exception ex) {
                Settings.LastError(ex.ToString());
                if(mode=="") MessageBox.Show(ex.Message,"FrameLight",MessageBoxButtons.OK,MessageBoxIcon.Error);
                return 1;
            }
        }
    }

    internal sealed class Tray : ApplicationContext {
        readonly Settings options;
        readonly Windows.WinEvent notify;
        readonly Control dispatch=new Control();
        readonly NotifyIcon tray=new NotifyIcon();
        ContextMenuStrip menu;
        ToolStripMenuItem toggle, status;
        readonly Timer debounce=new Timer {Interval=180};
        readonly Timer updates=new Timer {Interval=Channel.DisplayInterval};
        Detection catalog=new Detection();
        bool scanning;
        string scanStatus;
        readonly RegisteredWaitHandle reopen;
        readonly int me=Process.GetCurrentProcess().Id;
        IntPtr hook, target;
        int pid, generation, previousGame;
        bool closing;
        string warning, statusText, waiting, delayed, sharing, standalone;
        Channel channel;
        Overlay hud;
        Preferences prefs;

        public Tray(Settings opt, EventWaitHandle open) {
            options=opt;
            dispatch.CreateControl();
            IntPtr handle=dispatch.Handle;
            reopen=ThreadPool.RegisterWaitForSingleObject(open,delegate {Post(ShowPreferences);},null,-1,false);
            tray.Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            tray.MouseClick+=delegate(object s,MouseEventArgs e){if(e.Button==MouseButtons.Left) ShowPreferences();};
            // NotifyIcon opens its context menu on right-button up. Keep the
            // ToolStrip, font and accessibility resources cold until needed.
            tray.MouseDown+=delegate(object s,MouseEventArgs e){
                if(e.Button==MouseButtons.Right && menu==null) BuildMenu();
            };
            tray.Visible=true;
            debounce.Tick+=delegate{debounce.Stop(); Inspect();};
            updates.Tick+=delegate{Tick();};
            notify=delegate {Post(FocusChanged);};
            hook=Windows.SetWinEventHook(3,3,IntPtr.Zero,notify,0,0,0); // EVENT_SYSTEM_FOREGROUND, out of context
            if(hook==IntPtr.Zero) throw new InvalidOperationException("无法接收 Windows 前台窗口事件");
            Application.ThreadException+=OnFailure;
            Changed();
            RefreshGames();
        }
        void RefreshGames() {
            if(scanning || closing)return;
            scanning=true;
            scanStatus="正在读取本机游戏列表…";
            if(prefs!=null)prefs.ScanState(scanning,scanStatus);
            ThreadPool.QueueUserWorkItem(delegate {
                Detection next=null;
                try {next=Detection.Scan();}
                catch(Exception ex) {Settings.LastError(ex.ToString());}
                Post(delegate {
                    scanning=false;
                    if(next!=null) {
                        catalog=next;
                        scanStatus=next.Partial?"部分安装记录未能读取，请重试":"上次刷新  "+DateTime.Now.ToString("HH:mm:ss")+"  ·  启动时自动刷新";
                        // Invalidate pending matches without interrupting an active game.
                        if(channel==null)FocusChanged();
                    } else scanStatus="刷新失败，已保留原列表";
                    if(prefs!=null)prefs.ScanState(scanning,scanStatus);
                });
            });
        }
        void BuildMenu() {
            menu=new ContextMenuStrip();
            toggle=new ToolStripMenuItem("游戏内显示") {Checked=options.Enabled};
            status=new ToolStripMenuItem(MenuText(statusText)) {Enabled=false};
            menu.Items.Add(status);
            menu.Items.Add(new ToolStripSeparator());
            toggle.Click+=delegate {
                bool previous=options.Enabled;
                try { options.Enabled=!previous; options.Save(); Changed(); }
                catch(Exception ex) { options.Enabled=previous;MessageBox.Show(ex.Message,"FrameLight"); }
            };
            menu.Items.Add(toggle);
            menu.Items.Add("设置…",null,delegate {ShowPreferences();});
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出 FrameLight",null,delegate {ExitThread();});
            tray.ContextMenuStrip=menu;
        }
        void OnFailure(object sender, ThreadExceptionEventArgs e) {
            Stop(); Report(e.Exception.Message);
        }
        void Post(Action action) {
            if(closing) return;
            try {dispatch.BeginInvoke((MethodInvoker)delegate{if(!closing)action();});} catch(InvalidOperationException){}
        }
        public void ShowPreferences() {
            if(prefs==null || prefs.IsDisposed) {
                prefs=new Preferences(options,Changed,RefreshGames);
                prefs.ScanState(scanning,scanStatus);
                prefs.FormClosed+=delegate {prefs=null;};
            }
            prefs.RefreshOptions();
            prefs.Show(); prefs.WindowState=FormWindowState.Normal; prefs.Activate(); prefs.BringToFront();
        }
        void Changed() {
            if(toggle!=null)toggle.Checked=options.Enabled;
            warning=null;
            if(!options.Enabled) Stop();
            else FocusChanged();
            SetStatus(options.Enabled?"等待游戏进入前台":"游戏内显示已关闭");
            if(prefs!=null && !prefs.IsDisposed) prefs.RefreshOptions();
        }
        static string MenuText(string value) {
            return value!=null && value.Length>65 ? value.Substring(0,65)+"…" : value;
        }
        void SetStatus(string value) {
            if(statusText==value) return;
            statusText=value;
            if(status!=null)status.Text=MenuText(value);
            tray.Text="FrameLight  ·  "+value.Substring(0,Math.Min(42,value.Length));
        }
        void Report(string value) {
            SetStatus(value);
            if(warning==value)return;
            warning=value;
            Settings.LastError(value);
            tray.ShowBalloonTip(4500,"FrameLight",value,ToolTipIcon.Warning);
        }
        void FocusChanged() {
            if(closing || !options.Enabled)return;
            IntPtr h=Windows.GetForegroundWindow();
            if(channel!=null && h==target && pid==Windows.Pid(h))return;
            Stop();
            if(h!=IntPtr.Zero && Windows.Pid(h)!=me) {
                // A returning game can skip the debounce, but still verify
                // the executable and window class in case its PID was reused.
                if(previousGame!=0 && Windows.Pid(h)==previousGame) Inspect();
                else debounce.Start();
            }
        }
        void Inspect() {
            if(closing || !options.Enabled) return;
            int serial=generation;
            IntPtr h=Windows.GetForegroundWindow();
            int process=Windows.Pid(h);
            if(process==0 || process==me) return;
            string cls=Windows.Class(h);
            Detection snapshot=catalog;
            ThreadPool.QueueUserWorkItem(delegate {
                string path=Windows.PathOf(process);
                if(string.IsNullOrEmpty(path))return;
                string match=snapshot.Identify(path,cls);
                if(match!=null) Post(delegate {
                    if(serial!=generation || h!=Windows.GetForegroundWindow() || Windows.Pid(h)!=process ||
                       !options.Enabled || channel!=null) return;
                    previousGame=pid=process; target=h;
                    waiting=match+" · 正在等待帧数据";
                    delayed=match+" · 暂时没有可用帧，请检查 PresentMon 服务";
                    sharing=match+" · 共享 v3 帧流";
                    standalone=match+" · 仅采集帧率";
                    channel=new Channel(pid,match=="Apex" || match=="原神",options.Threshold,
                                        options.FpsMs,options.LowMs,FrameChanged);
                    SetStatus(waiting);
                    Tick();
                });
            });
        }
        void FrameChanged(Channel sender) {
            Post(delegate {
                if(channel!=sender) return; // A previous foreground session ended.
                sender.OnSignal();
                Tick();
            });
        }
        void Tick() {
            if(channel==null)return;
            if(Windows.GetForegroundWindow()!=target || Windows.Pid(target)!=pid) {FocusChanged();return;}
            Point corner;
            Frame frame=channel.Read(options.Threshold);
            updates.Interval=channel.NextCheck;
            updates.Start();
            bool pending=frame==null && (channel.WarmingUp || channel.Stale);
            if((frame==null && !pending) || !Windows.Corner(target,out corner)) {
                if(hud!=null)hud.Hide();
                if(channel.Error!=null) Report("采帧不可用 · "+channel.Error);
                else SetStatus(channel.Delayed?delayed:waiting);
                return;
            }
            if(hud==null)hud=new Overlay();
            if(Windows.GetForegroundWindow()!=target) {FocusChanged();return;}
            if(pending) {
                hud.Render(target,corner,options.FontSize,-1,-1,false);
                if(channel.Stale) SetStatus(waiting);
                return;
            }
            hud.Render(target,corner,options.FontSize,frame.Fps,frame.Low,frame.Red);
            warning=null;
            SetStatus(frame.Source==2?sharing:standalone);
        }
        void Stop() {
            generation++;
            debounce.Stop(); updates.Stop();
            if(hud!=null){hud.Dispose(); hud=null;}
            if(channel!=null){channel.Close(closing);channel=null;}
            pid=0;target=IntPtr.Zero;
            if(!closing)SetStatus(warning??(options.Enabled?"等待游戏进入前台":"游戏内显示已关闭"));
        }
        protected override void Dispose(bool disposing) {
            if(disposing && !closing) {
                closing=true;
                Application.ThreadException-=OnFailure;
                Windows.UnhookWinEvent(hook); reopen.Unregister(null);
                Stop();
                if(prefs!=null)prefs.Dispose();
                tray.Visible=false; tray.Icon.Dispose(); tray.Dispose();
                if(menu!=null)menu.Dispose();
                debounce.Dispose(); updates.Dispose(); dispatch.Dispose();
                GC.KeepAlive(notify);
            }
            base.Dispose(disposing);
        }
    }
}

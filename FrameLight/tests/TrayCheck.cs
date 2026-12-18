// Load the real tray without changing the user's preferences or capturing a game.
// Measure externally before invoking the menu's first right-button down.
using System;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Timer=System.Windows.Forms.Timer;

namespace FrameLight {
    internal static class TrayCheck {
        [STAThread]
        public static int Main(string[] args) {
            Windows.SetProcessDpiAwarenessContext(new IntPtr(-4));
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var open=new EventWaitHandle(false,EventResetMode.AutoReset))
            using (var app=new Tray(new Settings{Enabled=false},open))
            using (var timer=new Timer{Interval=3500}) {
                object original=null;
                const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
                Func<string,object> field=name=>typeof(Tray).GetField(name,flags).GetValue(app);
                timer.Tick+=delegate {
                    timer.Stop();
                    if((bool)field("scanning") || ((Timer)field("updates")).Enabled ||
                       ((Timer)field("debounce")).Enabled) Environment.Exit(3);
                    if(original!=null) {
                        if(original==field("catalog")) Environment.Exit(4);
                        app.ExitThread();
                        return;
                    }
                    var icon=(NotifyIcon)typeof(Tray).GetField("tray",flags).GetValue(app);
                    typeof(NotifyIcon).GetMethod("OnMouseDown",flags).Invoke(icon,
                        new object[]{new MouseEventArgs(MouseButtons.Right,1,0,0,0)});
                    var menu=icon.ContextMenuStrip;
                    if(menu==null || menu.Items.Count!=6 || menu.Items[0].Text!="游戏内显示已关闭" ||
                       ((ToolStripMenuItem)menu.Items[2]).Checked || menu.Items[5].Text!="退出 FrameLight")
                        Environment.Exit(2);
                    original=field("catalog");
                    Action refresh=(Action)Delegate.CreateDelegate(typeof(Action),app,"RefreshGames");
                    using(var view=new Preferences(new Settings(),delegate{},refresh)) {
                        foreach(Control c in view.Controls)
                            if(c.AccessibleName=="刷新游戏列表")
                                c.GetType().GetMethod("OnClick",flags).Invoke(c,new object[]{EventArgs.Empty});
                    }
                    if(!(bool)field("scanning")) Environment.Exit(5);
                    timer.Start();
                };
                timer.Start();
                Application.Run(app);
            }
            return 0;
        }
    }
}

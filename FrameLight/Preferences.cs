using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace FrameLight {
    // UI resources are allocated only while the settings window is open.
    internal sealed class Preferences : Form {
        static readonly Color Main=Color.FromArgb(29,29,32), Hint=Color.FromArgb(98,99,105);
        static readonly Color Surface=Color.FromArgb(246,246,248);
        static readonly Color Accent=Color.FromArgb(10,121,246);
        readonly Settings options;
        readonly Action changed;
        readonly float s;
        Bitmap scene;
        bool alarm;
        readonly Choice power, startup, font, drop, sample, fps, low, refresh;
        string scanStatus="启动时自动刷新，安装新游戏后可手动刷新";
        readonly Timer reset=new Timer {Interval=2500};
        int D(float n){return (int)Math.Round(n*s);}
        Rectangle Box(int x,int y,int w,int h){return new Rectangle(D(x),D(y),D(w),D(h));}
        public Preferences(Settings settings, Action change, Action refreshGames=null) {
            options=settings; changed=change;
            AutoScaleMode=AutoScaleMode.None;
            using(var g=Graphics.FromHwnd(IntPtr.Zero))s=Math.Max(1,g.DpiX/96f);
            s=Math.Min(s,Math.Max(.8f,(Screen.PrimaryScreen.WorkingArea.Height-85)/730f));
            DoubleBuffered=true; BackColor=Surface;
            Text="FrameLight"; Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            FormBorderStyle=FormBorderStyle.FixedSingle; MaximizeBox=false; MinimizeBox=false;
            StartPosition=FormStartPosition.CenterScreen;
            ClientSize=new Size(D(528),D(726));
            scene=Art.Preview(s);
            power=Add("游戏内帧率显示",Box(454,44,42,25),null,delegate(int i){options.Enabled=i==1;});
            sample=Add("预览掉帧",Box(374,205,106,30),new[]{"预览掉帧"},delegate(int i){
                alarm=!alarm; reset.Stop(); if(alarm)reset.Start();
            },false);
            reset.Tick+=delegate{reset.Stop();alarm=false;RefreshOptions();};
            font=Add("文字大小",Box(294,291,182,32),new[]{"小","标准","大"},
                delegate(int i){options.FontSize=Settings.Fonts[i];});
            drop=Add("掉帧变红",Box(243,355,233,32),new[]{"15%","25%","35%","关"},
                delegate(int i){options.Threshold=Settings.Drops[i];});
            fps=Add("FPS 统计时长",Box(216,459,260,32),new[]{"0.1 秒","0.25 秒","0.5 秒","1 秒"},
                delegate(int i){options.FpsMs=Settings.FpsWindows[i];});
            low=Add("1% 统计时长",Box(216,515,260,32),new[]{"1 秒","2 秒","3 秒","5 秒"},
                delegate(int i){options.LowMs=Settings.LowWindows[i];});
            refresh=Add("刷新游戏列表",Box(353,588,123,34),new[]{"刷新游戏列表"},
                delegate(int i){if(refreshGames!=null)refreshGames();},false);
            startup=Add("登录时启动",Box(434,656,42,25),null,delegate(int i){options.Auto=i==1;},false);
            RefreshOptions();
        }
        Choice Add(string label, Rectangle bounds,string[] labels,Action<int> action,bool save=true) {
            Choice c=new Choice(s,labels){Bounds=bounds,AccessibleName=label,
                BackColor=bounds.Top<D(101)?Surface:Color.White};
            if(labels!=null && labels.Length==1 && bounds.Top<D(260)) {
                // Copy the same scene pixels under the preview pill. Transparent
                // WinForms buttons otherwise replay the parent's entire paint pass.
                c.Scene=scene;
                c.SceneOffset=new Point(D(32)-bounds.X,D(101)-bounds.Y);
            }
            c.SelectItem=delegate(int i) {
                bool oldEnabled=options.Enabled;
                int oldFps=options.FpsMs, oldLow=options.LowMs;
                int oldFont=options.FontSize, oldThreshold=options.Threshold;
                try {
                    action(i);
                    if(save){options.Save();changed();}
                } catch(Exception ex) {
                    options.FpsMs=oldFps;options.LowMs=oldLow;
                    options.Enabled=oldEnabled;options.FontSize=oldFont;options.Threshold=oldThreshold;
                    MessageBox.Show(this,ex.Message,"FrameLight",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                }
                RefreshOptions();
            };
            Controls.Add(c);
            return c;
        }
        public void ScanState(bool busy, string status) {
            refresh.Enabled=!busy;
            scanStatus=status;
            Invalidate(true);
        }
        public void RefreshOptions() {
            power.Active=options.Enabled?1:0;
            startup.Active=options.Auto?1:0;
            font.Active=Array.IndexOf(Settings.Fonts,options.FontSize);
            drop.Active=Array.IndexOf(Settings.Drops,options.Threshold);
            fps.Active=Array.IndexOf(Settings.FpsWindows,options.FpsMs);
            low.Active=Array.IndexOf(Settings.LowWindows,options.LowMs);
            sample.Active=alarm?1:0;
            Invalidate(true);
        }
        static void Label(Graphics g,string text,float size,bool bold,Color color,Rectangle rect,bool center=false) {
            using(Font f=new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))
            using(Brush brush=new SolidBrush(color))
            using(StringFormat fmt=(StringFormat)StringFormat.GenericTypographic.Clone()) {
                fmt.Alignment=center?StringAlignment.Center:StringAlignment.Near;
                fmt.LineAlignment=StringAlignment.Center;
                fmt.Trimming=StringTrimming.EllipsisCharacter;
                fmt.FormatFlags|=StringFormatFlags.NoWrap;
                g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.DrawString(text,f,brush,rect,fmt);
            }
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            Label(g,"帧率显示",D(25),true,Main,Box(32,25,386,38));
            Label(g,options.Enabled?"自动识别游戏，切出时隐藏":"游戏内显示已关闭",D(13),false,Hint,Box(33,65,394,22));
            Rectangle r=new Rectangle(D(32),D(101),scene.Width,scene.Height);
            using(var path=Art.Rounded(r,D(16)))
            using(var texture=new TextureBrush(scene,WrapMode.Clamp)) {
                texture.TranslateTransform(r.Left,r.Top);
                g.FillPath(texture,path);
            }
            Numerals.Draw(g,D(47),D(113),D(options.FontSize),alarm?74:168,alarm?46:112,alarm);
            Art.Round(g,Color.White,Box(32,275,464,128),D(16));
            Label(g,"文字大小",D(15),false,Main,Box(52,288,180,38));
            using(Pen line=new Pen(Color.FromArgb(235,235,238),Math.Max(1,D(1))))
                g.DrawLine(line,D(52),D(339),D(476),D(339));
            Label(g,"掉帧变红",D(15),false,Main,Box(52,352,165,38));
            string detail=options.Threshold==0?"掉帧时保持橙黄色。":
                "相比前 5 秒，帧率下降 "+options.Threshold+"% 时，两行数字变红至少 2 秒。";
            Label(g,detail,D(12),false,Hint,Box(43,408,450,26));
            Art.Round(g,Color.White,Box(32,447,464,112),D(16));
            Label(g,"FPS 统计时长",D(15),false,Main,Box(52,456,160,38));
            Label(g,"1% 统计时长",D(15),false,Main,Box(52,512,160,38));
            Art.Round(g,Color.White,Box(32,574,464,123),D(16));
            using(Pen line=new Pen(Color.FromArgb(235,235,238),Math.Max(1,D(1)))) {
                g.DrawLine(line,D(52),D(503),D(476),D(503));
                g.DrawLine(line,D(52),D(637),D(476),D(637));
            }
            Label(g,"游戏识别",D(15),false,Main,Box(52,582,250,24));
            Label(g,scanStatus,D(12),false,Hint,Box(52,605,294,22));
            Label(g,"登录时启动",D(15),false,Main,Box(52,647,285,40));
        }
        protected override void Dispose(bool disposing) {
            if(disposing){reset.Dispose();if(scene!=null){scene.Dispose();scene=null;}}
            base.Dispose(disposing);
        }

        // Use the child HWND paint path, including each control's background.
        public static void Export(string dir) {
            Directory.CreateDirectory(dir);
            using(Preferences view=new Preferences(new Settings(),delegate{})) {
                IntPtr formHandle=view.Handle;
                foreach(Control child in view.Controls) { IntPtr handle=child.Handle; }
                foreach(bool red in new[]{false,true}) {
                    view.alarm=red;view.RefreshOptions();
                    using(var window=new Bitmap(view.Width,view.Height)) {
                        view.DrawToBitmap(window,new Rectangle(Point.Empty,view.Size));
                        Point origin=view.PointToScreen(Point.Empty);
                        origin.Offset(-view.Left,-view.Top);
                        using(var img=window.Clone(new Rectangle(origin,view.ClientSize),PixelFormat.Format24bppRgb))
                            img.Save(Path.Combine(dir,red?"drop.png":"settings.png"),ImageFormat.Png);
                    }
                }
            }
        }

        sealed class Choice : Button {
            readonly float s;
            readonly string[] labels;
            public Bitmap Scene;
            public Point SceneOffset;
            int hover=-1;
            bool pressed;
            int active;
            public Action<int> SelectItem;
            public int Active {
                get{return active;}
                set{active=value;AccessibleDescription=labels==null?(active==1?"开":"关"):
                   (labels.Length==1?(active==1?"恢复预览":"预览掉帧"):labels[active]);}
            }
            int D(float v){return (int)Math.Round(s*v);}
            public Choice(float scale,string[] choices) {
                s=scale;labels=choices;
                FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;
                SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint|
                         ControlStyles.Opaque,true);
                Cursor=Cursors.Hand;
                AccessibleRole=labels==null?AccessibleRole.CheckButton:AccessibleRole.PushButton;
            }
            protected override void OnClick(EventArgs e) {
                if(labels==null)SelectItem(1-Active);
                else if(labels.Length==1)SelectItem(0);
                else {
                    var m=e as MouseEventArgs;
                    SelectItem(m==null ? (Active+1)%labels.Length :
                        Math.Max(0,Math.Min(labels.Length-1,m.X*labels.Length/Width)));
                }
                base.OnClick(e);
            }
            protected override void OnMouseMove(MouseEventArgs e) {
                int i=ClientRectangle.Contains(e.Location)?e.X*(labels==null?1:labels.Length)/Width:-1;
                if(hover!=i){hover=i;Invalidate();}
                base.OnMouseMove(e);
            }
            protected override void OnMouseLeave(EventArgs e){hover=-1;Invalidate();base.OnMouseLeave(e);}
            protected override void OnMouseDown(MouseEventArgs e){pressed=e.Button==MouseButtons.Left;Invalidate();base.OnMouseDown(e);}
            protected override void OnMouseUp(MouseEventArgs e){pressed=false;Invalidate();base.OnMouseUp(e);}
            protected override void OnMouseCaptureChanged(EventArgs e){if(!Capture){pressed=false;Invalidate();}base.OnMouseCaptureChanged(e);}
            protected override void OnPaint(PaintEventArgs e) {
                Graphics g=e.Graphics;
                g.Clear(BackColor);
                if(Scene!=null)g.DrawImageUnscaled(Scene,SceneOffset);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                var face=new RectangleF(.5f,.5f,Width-1,Height-1);
                bool over=hover>=0;
                if(labels==null) {
                    Color track=active==1?(over?Color.FromArgb(0,108,231):Accent):
                        (over?Color.FromArgb(176,176,184):Color.FromArgb(199,199,205));
                    Art.Round(g,track,face,face.Height/2f);
                    float pad=2*s, d=face.Height-2*pad;
                    float x=active==1?face.Right-d-pad:face.Left+pad;
                    using(var shadow=new SolidBrush(Color.FromArgb(36,20,22,26)))
                        g.FillEllipse(shadow,x-.5f,face.Top+pad+.5f,d+1,d+1);
                    g.FillEllipse(pressed?Brushes.WhiteSmoke:Brushes.White,x,face.Top+pad,d,d);
                } else if(labels.Length==1 && Scene==null) {
                    Art.Round(g,Color.FromArgb(pressed?212:over?221:232,239,255),face,D(9));
                    Label(g,Enabled?labels[0]:"刷新中…",D(13),true,Enabled?Accent:Hint,ClientRectangle,true);
                } else if(labels.Length==1) {
                    Art.Round(g,Color.FromArgb(pressed?196:over?255:235,250,251,253),face,face.Height/2f);
                    using(Brush b=new SolidBrush(active==1?Color.FromArgb(241,141,7):Color.FromArgb(244,68,61)))
                        g.FillEllipse(b,D(14),(Height-D(6))*.5f,D(6),D(6));
                    Label(g,active==1?"恢复预览":"预览掉帧",D(13),false,Main,
                          new Rectangle(D(25),0,Width-D(34),Height),true);
                } else {
                    Art.Round(g,Color.FromArgb(239,239,242),face,D(9));
                    for(int i=0;i<labels.Length;i++) {
                        int left=i*Width/labels.Length, right=(i+1)*Width/labels.Length;
                        Rectangle r=new Rectangle(left,0,right-left,Height);
                        if(i==Active) {
                            Rectangle item=Rectangle.Inflate(r,-D(2),-D(2));
                            item.Offset(0,1);
                            Art.Round(g,Color.FromArgb(42,49,49,52),item,D(7));
                            item.Offset(0,-1);
                            Art.Round(g,Color.White,item,D(7));
                        } else if(i==hover) {
                            Art.Round(g,Color.FromArgb(pressed?24:12,20,20,24),Rectangle.Inflate(r,-D(2),-D(2)),D(7));
                        }
                        Label(g,labels[i],D(13),i==active,Main,r,true);
                    }
                }
                if(Focused && ShowFocusCues) {
                    face.Inflate(-1,-1);
                    using(var edge=Art.Rounded(face,labels==null||labels.Length==1?face.Height/2:D(8)))
                    using(var pen=new Pen(Accent,1.5f*s))g.DrawPath(pen,edge);
                }
            }
        }
    }
}

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FrameLight {
    // Shared by the settings preview and the small, per-pixel-alpha HUD.
    internal static class Numerals {
        public static void Draw(Graphics g, float x, float y, float em, int fps, int low, bool red) {
            using (FontFamily font = new FontFamily("Consolas"))
            using (GraphicsPath lines = new GraphicsPath())
            using (StringFormat fmt = (StringFormat)StringFormat.GenericTypographic.Clone()) {
                int columns = Math.Max(3, Math.Max(fps,low).ToString().Length);
                for(int line=0;line<2;line++) {
                    float top=y+line*em*.94f;
                    lines.AddString(line==0?"FPS":"1%", font,(int)FontStyle.Bold,em,new PointF(x,top),fmt);
                    int n=line==0?fps:low;
                    string digits=(n<=0?"—":n.ToString()).PadLeft(columns);
                    lines.AddString(digits,font,(int)FontStyle.Bold,em,new PointF(x+em*1.99f,top),fmt);
                }
                using (Pen border = new Pen(Color.FromArgb(244, 16, 12, 9), Math.Max(2, em * .117f)))
                using (Brush fill = new SolidBrush(red ? Color.FromArgb(255, 61, 55) : Color.FromArgb(255, 173, 28))) {
                    border.LineJoin = LineJoin.Round;
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.DrawPath(border, lines);
                    g.FillPath(fill, lines);
                }
            }
        }
    }

    internal sealed class Overlay : NativeWindow, IDisposable {
        [StructLayout(LayoutKind.Sequential)]
        struct Blend { public byte op, flags, alpha, format; }
        [StructLayout(LayoutKind.Sequential)]
        struct Info {
            public uint size;
            public int width, height;
            public ushort planes, bits;
            public uint compression, data;
            public int hres, vres;
            public uint used, important;
        }
        [DllImport("gdi32")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32")] static extern IntPtr CreateDIBSection(IntPtr dc, ref Info info, uint usage, out IntPtr data, IntPtr section, uint offset);
        [DllImport("gdi32")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("user32", SetLastError=true)] static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr screen,
            ref Point dest, ref Size size, IntPtr src, ref Point origin, int key, ref Blend blend, int flags);
        [DllImport("user32")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x,int y,int w,int h,int flags);
        [DllImport("user32")] static extern bool ShowWindow(IntPtr hwnd, int how);
        [DllImport("user32")] static extern uint GetDpiForWindow(IntPtr hwnd);
        IntPtr dc, dib, original;
        Bitmap pixels;
        int lastFps, lastLow, em;
        bool lastAlert;
        Point lastPoint;
        public int Paints {get; private set;}
        public bool Visible {get; private set;}

        public Overlay() {
            // WS_POPUP, LAYERED | TRANSPARENT | NOACTIVATE | TOOLWINDOW | TOPMOST.
            CreateHandle(new CreateParams { Style=unchecked((int)0x80000000), ExStyle=0x080800A8,
                                            Caption="FrameLight HUD", Width=1, Height=1 });
        }
        protected override void WndProc(ref Message m) {
            if (m.Msg == 0x84) { m.Result = new IntPtr(-1); return; } // HTTRANSPARENT
            if (m.Msg == 0x21) { m.Result = new IntPtr(3); return; } // MA_NOACTIVATE
            base.WndProc(ref m);
        }
        void Allocate(int font) {
            ReleaseSurface();
            em = font;
            Info info = new Info {size=40, width=em*5, height=-(int)Math.Ceiling(2.14*em), planes=1,bits=32};
            dc = CreateCompatibleDC(IntPtr.Zero);
            IntPtr data;
            dib = CreateDIBSection(dc, ref info, 0, out data, IntPtr.Zero, 0);
            if (dc == IntPtr.Zero || dib == IntPtr.Zero) throw new InvalidOperationException("无法创建透明画面");
            original = SelectObject(dc,dib);
            pixels = new Bitmap(info.width, -info.height, info.width*4,PixelFormat.Format32bppPArgb,data);
        }
        public void Render(IntPtr target, Point corner, int font, int fps, int low, bool red) {
            float scale = Math.Max(1,GetDpiForWindow(target)/96f);
            int size = (int)Math.Round(font*scale);
            int margin = (int)Math.Round(9*scale);
            Point dest = new Point(corner.X+margin, corner.Y+margin), zero = Point.Empty;
            bool redraw = !Visible || size!=em || fps!=lastFps || low!=lastLow || red!=lastAlert;
            if (!redraw && lastPoint==dest) return;
            if (pixels == null || size!=em) Allocate(size);
            if (redraw) {
                using (Graphics g=Graphics.FromImage(pixels)) {
                    g.Clear(Color.Transparent);
                    Numerals.Draw(g,2,1,em,fps,low,red);
                }
                Size bounds=pixels.Size;
                Blend blend=new Blend {alpha=255,format=1};
                if(!UpdateLayeredWindow(Handle,IntPtr.Zero,ref dest,ref bounds,dc,ref zero,0,ref blend,2))
                    throw new System.ComponentModel.Win32Exception();
                Paints++;
            }
            if (!Visible || dest!=lastPoint)
                SetWindowPos(Handle,new IntPtr(-1),dest.X,dest.Y,0,0,0x51); // show, no size/activation
            lastPoint=dest; lastFps=fps; lastLow=low; lastAlert=red; Visible=true;
        }
        public void Hide() {
            if(Visible) ShowWindow(Handle,0);
            Visible=false;
        }
        void ReleaseSurface() {
            if(pixels!=null) {pixels.Dispose(); pixels=null;}
            if(original!=IntPtr.Zero) SelectObject(dc,original);
            if(dib!=IntPtr.Zero) DeleteObject(dib);
            if(dc!=IntPtr.Zero) DeleteDC(dc);
            original=dib=dc=IntPtr.Zero;
        }
        public void Dispose() {
            Hide(); ReleaseSurface(); DestroyHandle();
        }
    }
}

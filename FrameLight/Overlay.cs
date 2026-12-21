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
            using (StringFormat fmt = StringFormat.GenericTypographic)
                DrawRows(g,x,y,em,fps,low,red,font,fmt,true,true);
        }
        public static void DrawRows(Graphics g,float x,float y,float em,int fps,int low,bool red,
                                    FontFamily font,StringFormat fmt,bool topRow,bool bottomRow) {
            using (GraphicsPath lines = new GraphicsPath())
            {
                int columns = Math.Max(3, Math.Max(fps,low).ToString().Length);
                for(int line=0;line<2;line++) {
                    if(line==0 ? !topRow : !bottomRow) continue;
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

    // Keep only a few recently drawn rows. Each surface owns its font, DPI
    // and pixel format, so a size change invalidates the entire cache.
    internal sealed class RowCache : IDisposable {
        sealed class Row {
            readonly byte[][] entries;
            readonly int[] keys;
            readonly IntPtr address;
            readonly int length;
            int next;
            public Row(IntPtr address,int length,int capacity) {
                this.address=address; this.length=length;
                entries=new byte[capacity][]; keys=new int[capacity];
            }
            public byte[] Find(int key) {
                for(int i=0;i<keys.Length;i++) if(keys[i]==key && entries[i]!=null) return entries[i];
                return null;
            }
            public void RestoreOrSave(int key,byte[] hit) {
                if(hit!=null) { Marshal.Copy(hit,0,address,length); return; }
                if(entries[next]==null) entries[next]=new byte[length];
                Marshal.Copy(address,entries[next],0,length);
                keys[next]=key;
                next=(next+1)%entries.Length;
            }
        }
        readonly FontFamily font=new FontFamily("Consolas");
        readonly StringFormat fmt=StringFormat.GenericTypographic;
        readonly Row top,bottom;
        readonly int em;
        public readonly int SplitY;
        public RowCache(IntPtr data,int em,int stride,int height) {
            this.em=em;
            int capacity=Math.Min(16,524288/(stride*height));
            if(capacity<2) return;
            SplitY=1+(int)Math.Round(em*1.04);
            int split=stride*SplitY;
            top=new Row(data,split,capacity);
            bottom=new Row(IntPtr.Add(data,split),stride*height-split,capacity);
        }
        public void Draw(Bitmap pixels,int fps,int low,bool red,bool sameTop=false,bool sameBottom=false) {
            // The common column width can change both rows for four-digit values.
            bool cache=top!=null && Math.Max(fps,low)<=999;
            int a=2*fps+(red?1:0), b=2*low+(red?1:0);
            byte[] first=cache?top.Find(a):null, second=cache?bottom.Find(b):null;
            bool cleared=first==null || second==null;
            if(cleared) {
                using(Graphics g=Graphics.FromImage(pixels)) {
                    g.Clear(Color.Transparent);
                    Numerals.DrawRows(g,2,1,em,fps,low,red,font,fmt,first==null,second==null);
                }
            }
            if(cache) {
                if(cleared || !sameTop) top.RestoreOrSave(a,first);
                if(cleared || !sameBottom) bottom.RestoreOrSave(b,second);
            }
        }
        public void Dispose() { fmt.Dispose(); font.Dispose(); }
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
        [StructLayout(LayoutKind.Sequential)]
        struct Update {
            public uint cbSize;
            public IntPtr screen, dest, size, src, origin;
            public uint key;
            public IntPtr blend;
            public uint flags;
            public IntPtr dirty;
        }
        [DllImport("user32")] static extern bool UpdateLayeredWindowIndirect(IntPtr hwnd,ref Update info);
        Update update;
        IntPtr updateData;
        bool fullOnly;
        bool SubmitRow(bool upper) {
            if(fullOnly) return false;
            if(updateData==IntPtr.Zero) {
                // A POINT (source origin), BLENDFUNCTION and RECT live for
                // the lifetime of this DIB. Size and position stay unchanged.
                updateData=Marshal.AllocHGlobal(28);
                Marshal.WriteInt64(updateData,0);
                Marshal.WriteInt32(updateData,8,0x01ff0000); // alpha=255, AC_SRC_ALPHA
                update=new Update {cbSize=(uint)Marshal.SizeOf(typeof(Update)),src=dc,
                    origin=updateData,blend=IntPtr.Add(updateData,8),flags=2,dirty=IntPtr.Add(updateData,12)};
                Marshal.WriteInt32(update.dirty,0,0);
                Marshal.WriteInt32(update.dirty,8,pixels.Width);
            }
            Marshal.WriteInt32(update.dirty,4,upper?0:rows.SplitY);
            Marshal.WriteInt32(update.dirty,12,upper?rows.SplitY:pixels.Height);
            if(UpdateLayeredWindowIndirect(Handle,ref update)) return true;
            fullOnly=true;
            return false;
        }
        [DllImport("user32")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x,int y,int w,int h,int flags);
        [DllImport("user32")] static extern bool ShowWindow(IntPtr hwnd, int how);
        [DllImport("user32")] static extern uint GetDpiForWindow(IntPtr hwnd);
        IntPtr dc, dib, original;
        Bitmap pixels;
        RowCache rows;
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
            rows = new RowCache(data,em,info.width*4,-info.height);
        }
        public void Render(IntPtr target, Point corner, int font, int fps, int low, bool red) {
            float scale = Math.Max(1,GetDpiForWindow(target)/96f);
            int size = (int)Math.Round(font*scale);
            int margin = (int)Math.Round(9*scale);
            Point dest = new Point(corner.X+margin, corner.Y+margin), zero = Point.Empty;
            bool redraw = !Visible || size!=em || fps!=lastFps || low!=lastLow || red!=lastAlert;
            if (!redraw && lastPoint==dest) return;
            bool resized=pixels==null || size!=em;
            if (resized) Allocate(size);
            if (redraw) {
                bool partial=Visible && dest==lastPoint && !resized && rows.SplitY!=0 &&
                    lastAlert==red && Math.Max(lastFps,lastLow)<=999 && Math.Max(fps,low)<=999 &&
                    ((fps==lastFps) != (low==lastLow));
                rows.Draw(pixels,fps,low,red,partial && fps==lastFps,partial && low==lastLow);
                Size bounds=pixels.Size;
                Blend blend=new Blend {alpha=255,format=1};
                if(!(partial && SubmitRow(low==lastLow)) &&
                   !UpdateLayeredWindow(Handle,IntPtr.Zero,ref dest,ref bounds,dc,ref zero,0,ref blend,2))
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
            if(updateData!=IntPtr.Zero){Marshal.FreeHGlobal(updateData); updateData=IntPtr.Zero;}
            if(rows!=null) {rows.Dispose(); rows=null;}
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

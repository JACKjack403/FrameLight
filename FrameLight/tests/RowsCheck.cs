// Compile beside Overlay.cs. The reference draws both rows unconditionally.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.IO;

namespace FrameLight {
    static class RowsCheck {
        static int Main(string[] args) {
            int tested=0, failed=0;
            foreach(int em in new[]{15,18,19,22,23,27,28,30,32,33,36,38,39,44,45,55,66,88}) {
                int w=em*5,h=(int)Math.Ceiling(2.14*em),size=w*h*4;
                IntPtr a=Marshal.AllocHGlobal(size),b=Marshal.AllocHGlobal(size);
                int mismatches=0;
                try {
                    using(var original=new Bitmap(w,h,w*4,PixelFormat.Format32bppPArgb,a))
                    using(var actual=new Bitmap(w,h,w*4,PixelFormat.Format32bppPArgb,b))
                    using(var cache=new RowCache(b,em,w*4,h)) {
                        byte[] x=new byte[size],y=new byte[size],last=new byte[size];
                        int previousFps=-1,previousLow=-1;
                        bool previousRed=false,ready=false;
                        Action<int,int,bool> verify=delegate(int fps,int low,bool red) {
                            using(var g=Graphics.FromImage(original)) {
                                g.Clear(Color.Transparent);
                                Numerals.Draw(g,2,1,em,fps,low,red);
                            }
                            bool partial=ready && cache.SplitY!=0 && previousRed==red &&
                                Math.Max(previousFps,previousLow)<=999 && Math.Max(fps,low)<=999 &&
                                ((previousFps==fps)!=(previousLow==low));
                            cache.Draw(actual,fps,low,red,partial && previousFps==fps,partial && previousLow==low);
                            Marshal.Copy(a,x,0,size); Marshal.Copy(b,y,0,size);
                            if(partial) {
                                int split=cache.SplitY*w*4;
                                int begin=previousFps==fps?0:split, stop=begin==0?split:size;
                                for(int i=begin;i<stop;i++) if(x[i]!=last[i]) {
                                    Console.WriteLine("dirty region excluded a changed pixel"); failed++; break;
                                }
                            }
                            Buffer.BlockCopy(y,0,last,0,size);
                            previousFps=fps;previousLow=low;previousRed=red;ready=true;
                            tested++;
                            for(int i=0;i<size;++i) if(x[i]!=y[i]) {
                                if(mismatches==0) Console.WriteLine("em={0} fps={1} low={2} y={3}",em,fps,low,i/(4*w));
                                mismatches++; failed++; break;
                            }
                        };
                        foreach(bool red in new[]{false,true,false}) {
                            for(int n=40;n<180;n++){ verify(n,58,red); verify(n,59,red); }
                            foreach(int n in new[]{-1,0,1,8,11,24,60,95,101,167,233,999,1000,60,8}) {
                                verify(n,58,red); verify(165,n,red); verify(n,n,red);
                            }
                        }
                        if(em==22 || em==33) foreach(string file in args) {
                            foreach(string line in File.ReadLines(file)) {
                                string[] v=line.Split(',');
                                if(v[0]=="segment")continue;
                                verify(int.Parse(v[2]),int.Parse(v[3]),v[4]=="1");
                            }
                        }
                    }
                } finally {Marshal.FreeHGlobal(a); Marshal.FreeHGlobal(b);}
            }
            Console.WriteLine("checked={0}, failed={1}",tested,failed);
            return failed==0?0:1;
        }
    }
}

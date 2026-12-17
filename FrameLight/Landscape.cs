using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Collections.Generic;

namespace FrameLight {
    internal static class Art {
        public static GraphicsPath Rounded(RectangleF r, float radius) {
            GraphicsPath p=new GraphicsPath();
            float d=radius*2;
            p.AddArc(r.Left,r.Top,d,d,180,90);p.AddArc(r.Right-d,r.Top,d,d,270,90);
            p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.Left,r.Bottom-d,d,d,90,90);
            p.CloseFigure();
            return p;
        }
        public static void Round(Graphics g,Color color,RectangleF r,float radius) {
            using(var path=Rounded(r,radius))
            using(var b=new SolidBrush(color))g.FillPath(b,path);
        }
        static void Ridge(Graphics g,Random rand,Color top,Color bottom,int scatter,params int[] profile) {
            List<PointF> points=new List<PointF>();
            for(int i=2;i<profile.Length;i+=2) {
                int x0=profile[i-2], y0=profile[i-1], x1=profile[i], y1=profile[i+1];
                float jiggle=0;
                for(int x=x0;x<x1;x++) {
                    float t=(x-x0)/(float)(x1-x0);
                    jiggle=(jiggle+(float)(rand.NextDouble()-.5)*scatter)*.77f;
                    points.Add(new PointF(x,y0+(y1-y0)*t+jiggle));
                }
            }
            points.Add(new PointF(465,155));points.Add(new PointF(-1,155));
            using(var b=new LinearGradientBrush(new Rectangle(0,16,1,145),top,bottom,90f))
                g.FillPolygon(b,points.ToArray());
        }
        // A static vector landscape for checking contrast, never drawn by the HUD.
        public static Bitmap Preview(float scale) {
            Bitmap img=new Bitmap((int)Math.Ceiling(464*scale),(int)Math.Ceiling(148*scale),PixelFormat.Format32bppPArgb);
            using(var g=Graphics.FromImage(img)) {
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.ScaleTransform(scale,scale);
                using(var sky=new LinearGradientBrush(new Rectangle(0,0,464,150),Color.FromArgb(150,171,192),Color.FromArgb(252,219,183),72f)) {
                    ColorBlend tone=new ColorBlend();
                    tone.Colors=new[]{Color.FromArgb(147,169,193),Color.FromArgb(238,220,201),Color.FromArgb(251,218,180)};
                    tone.Positions=new[]{0f,.52f,1f};
                    sky.InterpolationColors=tone;
                    g.FillRectangle(sky,0,0,464,150);
                }
                Random rng=new Random(137);
                using(Brush sun=new SolidBrush(Color.FromArgb(255,251,236)))g.FillEllipse(sun,298,30,32,32);
                Ridge(g,rng,Color.FromArgb(162,166,179),Color.FromArgb(245,219,192),2, -1,48,95,70,155,48,210,73,242,54,255,61,274,53,297,72,308,69,330,77,398,39,466,52);
                Ridge(g,rng,Color.FromArgb(96,119,150),Color.FromArgb(250,224,199),2, -1,16,116,56,154,76,185,70,215,54,225,57,238,65,254,72,280,79,302,89,335,80,396,62,428,43,466,49);
                Ridge(g,rng,Color.FromArgb(57,78,101),Color.FromArgb(175,185,193),2, -1,50,103,69,188,89,226,84,272,100,300,99,350,79,388,71,422,49,466,38);
                Ridge(g,rng,Color.FromArgb(32,52,74),Color.FromArgb(108,132,148),1, -1,65,80,53,132,73,176,86,230,92,252,101,322,116,366,125,466,109);
                using(var water=new LinearGradientBrush(new Rectangle(0,117,1,37),Color.FromArgb(215,207,196),Color.FromArgb(138,157,171),90f))
                    g.FillRectangle(water,0,118,465,32);
                using(var gleam=new Pen(Color.FromArgb(96,253,231,199),.7f))
                    for(int i=0;i<100;i++){
                        int x=rng.Next(255,356),y=rng.Next(119,148);
                        g.DrawLine(gleam,x,y,x+rng.Next(2,19),y);
                    }
                Ridge(g,rng,Color.FromArgb(28,47,60),Color.FromArgb(80,99,112),1,-1,55,152,155,230,157,319,121,366,93,398,90,425,75,466,60);
                Ridge(g,rng,Color.FromArgb(30,46,60),Color.FromArgb(51,74,88),1,-1,30,31,41,68,66,101,88,151,112,225,126,269,141,309,151,466,152);
                using(var dark=new SolidBrush(Color.FromArgb(37,57,69))) {
                    for(int x=0;x<210;x++) {
                        float baseY=79+69*(float)Math.Sqrt(x/205f);
                        float h=(float)(.3+.7*rng.NextDouble())*(205-x)*.33f;
                        g.FillRectangle(dark,x,baseY,2,150-baseY);
                        for(int i=0;i<5;i++) {
                            float y=baseY-h+i*h*.17f, width=h*(i+2)*.025f;
                            g.FillPolygon(dark,new[]{new PointF(x,y),new PointF(x-width,y+h*.36f),new PointF(x+width,y+h*.36f)});
                        }
                    }
                }
            }
            return img;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;

namespace RainyDesktop
{
    // Work only from the snapshot. Keep a margin of empty bar on both
    // sides of a cutout so the shader can reconstruct each row underneath.
    internal static unsafe class Taskbar
    {
        public const int Limit=8;

        static int Delta(byte* a,byte* b) {
            return Math.Max(Math.Abs(a[0]-b[0]),Math.Max(Math.Abs(a[1]-b[1]),Math.Abs(a[2]-b[2])));
        }
        public static RectangleF[] Detect(Bitmap image,float scale,int seed) {
            int w=image.Width,h=image.Height;
            if (w<120 || h<180) return new RectangleF[0];
            BitmapData bits=image.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            try {
                int stride=bits.Stride,top=0,best=0;
                byte* data=(byte*)bits.Scan0;
                // A taskbar starts at a sustained horizontal edge across most
                // of the screen. Avoid mistaking wallpaper texture for a bar.
                int step=Math.Max(1,w/400);
                for (int y=h-(int)(104*scale);y<=h-Math.Max(8,(int)(24*scale));y++) {
                    int votes=0;
                    for (int x=0;x<w;x+=step) {
                        byte* p=data+y*stride+4*x;
                        if (Delta(p-stride,p+stride)>=15 && Delta(p+stride,p+2*stride)<9) votes++;
                    }
                    if (votes>best) { top=y; best=votes; }
                }
                if (best*step<w*.58f) return new RectangleF[0];

                int height=h-top, gap=Math.Max(3,height/5),pad=Math.Max(1,gap/3);
                int start=-1,end=0,minY=h,maxY=0;
                var groups=new List<RectangleF>();
                for (int x=0;x<=w+gap;x++) {
                    if (x<w) {
                        byte* column=data+4*x;
                        byte* a=column+(top+1)*stride;
                        byte* b=column+(h-2)*stride;
                        int hits=0,lo=h,hi=0;
                        for (int y=top+2;y<h-2;y++) {
                            byte* p=column+y*stride;
                            if (Delta(p,a)<18 || Delta(p,b)<18) continue;
                            lo=Math.Min(lo,y); hi=y; hits++;
                        }
                        if (hits>=Math.Max(1,height/22)) {
                            if (start<0) start=x;
                            end=x; minY=Math.Min(minY,lo); maxY=Math.Max(maxY,hi);
                        }
                    }
                    if (start<0 || x-end<gap) continue;
                    int width=end-start+1;
                    if (start>pad && end+pad<w-1 && width>=height/7 && width<=4*height && maxY-minY>=height/8) {
                        groups.Add(RectangleF.FromLTRB((start-pad)/scale,Math.Max(top+1,minY-pad)/scale,
                            (end+1+pad)/scale,Math.Min(h-1,maxY+1+pad)/scale));
                    }
                    start=-1; minY=h; maxY=0;
                }
                // Favor Start and the clock, randomly thin crowded app clusters.
                if (groups.Count<2) return new RectangleF[0];
                var rng=new Random(seed^0x642b);
                while (groups.Count>Limit) groups.RemoveAt(rng.Next(1,groups.Count-1));
                return groups.ToArray();
            } finally { image.UnlockBits(bits); }
        }
    }
}

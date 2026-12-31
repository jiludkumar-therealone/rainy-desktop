using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Threading.Tasks;
using System.Globalization;

namespace RainyDesktop
{
    // Immutable collision geometry shared by the render and audio clocks.
    // Simulation distances are in units of 1/1080 of the source height.
    internal sealed class Scene
    {
        readonly int w,h;
        readonly float scale;
        readonly byte[] ledge,border;
        public readonly int Seed,Duration;
        public readonly float Width,Wind;
        public readonly bool Storm,Lightning;
        public readonly RectangleF[] Cutouts;
        public readonly string Description;

        public Scene(Bitmap image,int seed,Settings settings) {
            w=image.Width; h=image.Height; scale=h/1080f; Width=w/scale;
            Seed=seed; Duration=settings.Duration;
            Storm=settings.Storm; Lightning=settings.Lightning;
            Random rng=new Random(seed);
            Wind=(rng.Next(2)==0?-1:1)*(.112f+.085f*(float)rng.NextDouble());
            if (Storm) Wind*=1.32f;
            Cutouts=Storm ? Taskbar.Detect(image,scale,seed) : new RectangleF[0];
            short[] dx=new short[w*h],dy=new short[w*h];
            int[] mag=new int[w*h];
            Gradients(image,dx,dy,mag);
            byte[] axis=new byte[w*h];
            for (int y=1;y<h-1;y++)
            for (int x=1;x<w-1;x++) {
                int i=y*w+x, v=mag[i];
                if (v<40*40) continue;
                int ax=Math.Abs(dx[i]),ay=Math.Abs(dy[i]);
                if (ay>3*ax && v>mag[i-w] && v>=mag[i+w]) axis[i]=1;
                if (ax>3*ay && v>mag[i-1] && v>=mag[i+1]) axis[i]=2;
            }
            ledge=new byte[w*h]; border=new byte[w*h];
            int shelves=Trace(axis,mag,ledge,1,w,h,1,w);
            int sides=Trace(axis,mag,border,2,h,w,w,1);
            Description=string.Format(CultureInfo.InvariantCulture,
                "Wind dx/dy={0:F4}, ledge pixels={1}, border pixels={2}, storm={3}, lightning={4}, cutouts={5}",
                Wind,shelves,sides,Storm,Lightning,Cutouts.Length);
        }

        // Follow a ridge with one pixel of tolerance. Reject text-sized runs
        // unless the edge continues through a rounded corner or shallow slope.
        int Trace(byte[] axis,int[] mag,byte[] output,int kind,int length,int rows,int step,int stride) {
            int accepted=0, span=Math.Max(8,(int)(16*scale));
            for (int row=1;row<rows-1;row++)
            for (int col=1;col<length-1;col++) {
                int i=col*step+row*stride;
                if (axis[i]!=kind) continue;
                int count=1;
                for (int sign=-1;sign<=1;sign+=2) {
                    int p=i;
                    for (int k=1;k<=span && col+k*sign>0 && col+k*sign<length-1;k++) {
                        p+=sign*step;
                        if (axis[p]!=kind) {
                            if (axis[p+stride]==kind) p+=stride;
                            else if (axis[p-stride]==kind) p-=stride;
                            else break;
                        }
                        count++;
                    }
                }
                if (count<span || (count<2*span && mag[i]<96*96)) continue;
                output[i]=(byte)(count>=2*span ? (mag[i]>100*100?230:132) : 169);
                accepted++;
            }
            return accepted;
        }

        // Sweep the full segment. Even a foreground streak moving 30 pixels
        // per step cannot tunnel through a one-pixel toolbar.
        public bool Hit(float x,float y,float endX,float endY,float chance,out float u,out float v) {
            u=v=0;
            if (endY<=y) return false;
            int last=Math.Min(h-1,(int)Math.Floor(endY*scale));
            float slope=(endX-x)/(endY-y);
            for (int j=Math.Max(1,(int)Math.Floor(y*scale)+1);j<=last;j++) {
                float at=x+(j/scale-y)*slope;
                int col=(int)(at*scale);
                if (col>=0 && col<w && ledge[j*w+col]>chance*255) {
                    u=at; v=j/scale; return true;
                }
            }
            return false;
        }

        public bool FindBorder(ref float x,float y,float radius) {
            int row=(int)(y*scale), col=(int)(x*scale);
            if (row<0 || row>=h) return false;
            for (int k=0;k<=radius*scale;k++) {
                int a=col+k,b=col-k;
                if (a>=0 && a<w && border[row*w+a]!=0) { x=a/scale; return true; }
                if (b>=0 && b<w && border[row*w+b]!=0) { x=b/scale; return true; }
            }
            return false;
        }

        // Take the strongest colour channel's Sobel vector. A blue title bar
        // against a dark background may have almost no luminance contrast.
        unsafe void Gradients(Bitmap source,short[] dx,short[] dy,int[] magnitude) {
            BitmapData bits=source.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            try {
                Parallel.For(1,h-1,y=>{
                    int s=bits.Stride;
                    byte* row=(byte*)bits.Scan0+y*s;
                    for (int x=1;x<w-1;x++) {
                        int i=y*w+x, best=0;
                        byte* q=row+4*x;
                        for (int c=0;c<3;c++,q++) {
                            int a=q[4-s]-q[s-4], b=q[s+4]-q[-s-4];
                            int gx=a+b+2*(q[4]-q[-4]),gy=b-a+2*(q[s]-q[-s]);
                            int v=gx*gx+gy*gy;
                            if (v<=best) continue;
                            best=v; dx[i]=(short)gx; dy[i]=(short)gy;
                        }
                        magnitude[i]=best;
                    }
                });
            } finally { source.UnlockBits(bits); }
        }


    }
}

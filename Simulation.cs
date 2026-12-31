using System;
using System.Globalization;

namespace RainyDesktop
{
    internal sealed class Simulation
    {
        public const int Capacity=8192, Bins=640;
        const float Dt=1f/60, Height=1080;
        const int Rain=0, Spray=1, Bead=2, Film=3, Drip=4, Crown=5, Bubble=6;
        public readonly float[] Sprites=new float[Capacity*8], Surface=new float[4*Bins];
        readonly float[] displacement=new float[Bins], velocity=new float[Bins], froth=new float[Bins];
        readonly Scene scene;
        readonly float spacing;
        struct Drop {
            public float x,y,vx,vy,r,life,maxLife;
            public int kind;
        }
        readonly Drop[] drops=new Drop[Capacity];
        uint random;
        int count,tick,ledgeHits,waterHits,trickles;
        float spawning;
        public float Level { get; private set; }
        public float Time { get { return tick/60f; } }
        public delegate void Impact(float pan,float size,bool water);
        public Simulation(Scene source) {
            scene=source; spacing=scene.Width/(Bins-1);
            Reset();
        }

        float Rand() {
            random^=random<<13; random^=random>>17; random^=random<<5;
            return (random>>8)*(1f/16777216);
        }
        void Reset() {
            count=tick=ledgeHits=waterHits=trickles=0;
            random=(uint)scene.Seed^0x91bc3da5u;
            if (random==0) random=1;
            spawning=0;
            Array.Clear(displacement,0,Bins); Array.Clear(velocity,0,Bins); Array.Clear(froth,0,Bins);
            Waves();
            for (int i=0;i<Math.Min(1000,scene.Width*.25f);i++) Spawn(Rand()*1070);
        }
        void Add(int kind,float x,float y,float vx,float vy,float size,float life) {
            if (count>=Capacity) return;
            drops[count++]=new Drop {kind=kind,x=x,y=y,vx=vx,vy=vy,r=size,life=life,maxLife=life};
        }
        void Spawn(float y) {
            float layer=Rand(), size=layer<.47f?.23f+.19f*Rand():layer<.86f?.46f+.27f*Rand():.78f+.39f*Rand();
            float speed=380+size*1080+Rand()*210;
            Add(Rain,Rand()*scene.Width,y,speed*scene.Wind,speed,size,5);
        }
        int Cell(float x) { return Math.Max(0,Math.Min(Bins-1,(int)(x/spacing))); }
        public float Line(float x) {
            int i=Math.Min(Bins-2,Cell(x));
            float f=Math.Max(0,Math.Min(1,x/spacing-i));
            return Surface[i*4]+(Surface[i*4+4]-Surface[i*4])*f;
        }

        void Waves() {
            Level=5+(Height*.69f-5)*Math.Min(1,Time/scene.Duration);
            // Damped string with a weak restoring force. Limit Courant number
            // for narrow sources. Reflect at the walls and absorb some energy.
            float c=Math.Min(.82f,165*Dt/spacing);
            for (int i=0;i<Bins;i++) {
                int a=Math.Max(0,i-1),b=Math.Min(Bins-1,i+1);
                float lap=displacement[a]+displacement[b]-2*displacement[i];
                velocity[i]=(.963f*velocity[i]+c*c*lap-.006f*displacement[i])*(i==a || i==b?.72f:1);
            }
            float phase=scene.Seed%137;
            for (int i=0;i<Bins;i++) {
                displacement[i]+=velocity[i];
                froth[i]*=.942f;
                float x=i*spacing;
                float swell=(float)(2.65*Math.Sin(x*.018+Time*1.76+phase)+1.7*Math.Sin(x*.032-Time*2.45)+.84*Math.Sin(x*.061+Time*3.03));
                Surface[i*4]=Height-Level+Math.Min(1,Level*.1f)*(swell+displacement[i]);
                Surface[i*4+2]=froth[i];
                Surface[i*4+3]=velocity[i];
            }
            for (int i=0;i<Bins;i++)
                Surface[i*4+1]=(Surface[Math.Min(i+1,Bins-1)*4]-Surface[Math.Max(i-1,0)*4])/(2*spacing);
        }

        void Splash(float x,float y,float r,bool water,Impact sound) {
            if (water) {
                waterHits++;
                int k=Cell(x);
                float impulse=r*r*1.58f;
                for (int d=-3;d<=3;d++) {
                    int j=k+d;
                    if (j<0 || j>=Bins) continue;
                    velocity[j]+=impulse*(d==0?1:Math.Abs(d)==1?.34f:-.42f);
                    froth[j]=Math.Min(1.6f,froth[j]+r*.84f/(1+.42f*d*d));
                }
                if (r>.79f) {
                    Add(Crown,x,y,Rand()-.5f,0,r,.12f+.05f*Rand());
                    if (Rand()<.6f) Add(Bubble,x,y+4,15*Rand()-7,70+65*Rand(),r*(1+Rand()),.52f);
                }
            } else {
                ledgeHits++;
                Add(Film,x,y,0,0,r*(8+Rand()*19),.9f+1.5f*Rand());
                Add(Bead,x,y,0,0,.86f+r*1.76f,.45f+Rand()*2.1f);
                float edge=x;
                if (scene.FindBorder(ref edge,y+9,36) && Rand()<.58f) {
                    Add(Drip,edge,y+6,0,7,1.5f+r,1.2f+Rand()*2.8f);
                    trickles++;
                }
            }
            if (sound!=null) sound(x/scene.Width,r,water);
            int n=water?(int)(r*r*4+Rand()):2+(int)(r*3);
            for (int j=0;j<n;j++) {
                float side=((j&1)==0?-1:1)*(28+Rand()*128)*r;
                float lift=(64+Rand()*(water?251:181))*r;
                Add(Spray,x,y-1,side+scene.Wind*95,-lift,.44f+Rand()*r*1.24f,.23f+Rand()*.41f);
            }
        }

        void Step(Impact sound) {
            tick++;
            Waves();
            spawning+=Dt*Math.Min(2200,scene.Width*.65f)*(.45f+.55f*Math.Min(1,Time/6));
            while (spawning>=1) { Spawn(0); spawning--; }
            // Reverse traversal keeps new spray out of the current tick.
            for (int i=count-1;i>=0;i--) {
                Drop d=drops[i];
                d.life-=Dt;
                bool remove=d.life<=0;
                float x=d.x+d.vx*Dt,y=d.y+d.vy*Dt;
                if (d.kind==Rain) {
                    if (x<0 || x>=scene.Width) {
                        x-=scene.Width*(float)Math.Floor(x/scene.Width);
                        d.x=x-d.vx*Dt;
                    }
                    float surface=Line(x),u,v;
                    if (d.r>.41f && Rand()<.44f && scene.Hit(d.x,d.y,x,y,Rand(),out u,out v) && v<Line(u)) {
                        Splash(u,v,d.r,false,sound); remove=true;
                    } else if (y>=surface) {
                        Splash(x,surface,d.r,true,sound); remove=true;
                    }
                } else if (d.kind==Crown) y=Line(x);
                else if (d.kind==Bubble) { d.vy-=370*Dt; remove|=y<Line(x); }
                else {
                    if (d.kind==Spray) {
                        d.vy+=1480*Dt;
                        if (y>=Line(x) && d.vy>0) velocity[Cell(x)]+=.145f*d.r;
                    } else if (d.kind==Drip) {
                        d.vy=Math.Min(106,d.vy+Dt*66);
                        if (!scene.FindBorder(ref x,y,3) && d.vy>52) {
                            d.kind=Spray; d.life=d.maxLife=.6f;
                        }
                    } else if (d.kind==Bead && remove && Rand()<.09f) {
                        d.kind=Spray; d.life=d.maxLife=.42f; d.vy=8; remove=false;
                    }
                    remove|=y>=Line(x);
                }
                d.x=x; d.y=y;
                if (remove) drops[i]=drops[--count];
                else drops[i]=d;
            }
        }

        public void Advance(double seconds,Impact sound) {
            int target=(int)Math.Floor(seconds*60+1e-7);
            if (target<tick) Reset();
            while (tick<target) Step(sound);
        }

        // Two float4 texels per oriented quad. Read-only evaluation is
        // essential for identical shots regardless of presentation rate.
        public int DrawList(double seconds) {
            Advance(seconds,null);
            for (int i=0;i<count;i++) {
                Drop d=drops[i];
                float x=d.x,y=d.y,w=d.r,h=w,dx=0,dy=1;
                float fade=Math.Min(1,4*d.life/d.maxLife),alpha=fade;
                switch (d.kind) {
                    case Rain:
                        dx=scene.Wind; h=d.vy*.0118f*d.r+4;
                        y-=h; x-=h*dx;
                        alpha=.255f+.53f*d.r;
                        w=.83f+.73f*d.r; break;
                    case Spray:
                        float speed=(float)Math.Sqrt(d.vx*d.vx+d.vy*d.vy+1);
                        dx=d.vx/speed; dy=d.vy/speed;
                        h+=speed*.006f; w+=.34f; alpha*=.88f; break;
                    case Film: h=2.1f; alpha*=.4f; break;
                    case Bead: h=w*.87f; y-=h*.42f; alpha*=.78f; break;
                    case Drip: h=w+d.vy*.176f; y-=h*.72f; break;
                    case Crown:
                        float age=1-d.life/d.maxLife;
                        w*=6+age*14;
                        h*=3+14*(float)Math.Sin(age*3.14159);
                        dx=d.vx*.57f; y-=h*.86f; alpha*=.86f; break;
                    case Bubble: alpha*=.48f; break;
                }
                int k=i*8;
                Sprites[k]=x; Sprites[k+1]=y; Sprites[k+2]=w; Sprites[k+3]=h;
                Sprites[k+4]=dx; Sprites[k+5]=dy; Sprites[k+6]=alpha; Sprites[k+7]=d.kind;
            }
            return count;
        }

        public string Statistics() {
            int spray=0,crowns=0,beads=0,rain=0;
            for (int i=0;i<count;i++) {
                switch (drops[i].kind) {
                    case Spray: spray++; break;
                    case Crown: crowns++; break;
                    case Rain: rain++; break;
                    case Bead: beads++; break;
                }
            }
            float peak=0;
            foreach (float v in displacement) peak=Math.Max(peak,Math.Abs(v));
            return string.Format(CultureInfo.InvariantCulture,
                "{0:0.###}s levelPx={1:F2} wavePeakPx={2:F2} rain={3} spray={4} crowns={5} beads={6} ledgeHits={7} waterHits={8} trickles={9}",
                Time,Level,peak,rain,spray,crowns,beads,ledgeHits,waterHits,trickles);
        }
    }
}

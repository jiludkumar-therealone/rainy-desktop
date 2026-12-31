// Rain synthesis and the resulting audio are dedicated to the public domain
// under CC0-1.0. No samples, files, loop points or mixer changes.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace RainyDesktop
{
    internal sealed class RainSynth
    {
        public const int Hz=48000;
        readonly Simulation sim;
        readonly Simulation.Impact impact;
        readonly double step;
        long clock;
        uint state;
        double Random() {
            state^=state<<13; state^=state>>17; state^=state<<5;
            return state*(1.0/4294967296.0);
        }

        sealed class Channel {
            double low,rumble,mid,high;
            public double Rain(double w,double fill) {
                low+=.026*(w-low);
                rumble+=.004*(low-rumble);
                mid+=.135*(w-mid);
                high+=.46*(w-high);
                return (.49+fill*.31)*(low-rumble)+.19*(mid-low)+.065*(high-mid)+.017*(w-high);
            }
        }

        // A short resonant tick for hard edges. For water use a rising
        // bubble resonance mixed with a longer diffuse spray tail.
        sealed class Voice {
            public double gain,pan,decay,phase,freq,slide,noise,burst;
            public double Tick(double w) {
                phase+=freq;
                freq+=slide;
                noise+=.37*(w-noise);
                double value=gain*(Math.Sin(phase)+burst*noise);
                gain*=decay; burst*=.999;
                return value;
            }
        }
        readonly Channel left=new Channel(),right=new Channel();
        readonly Voice[] voices=new Voice[22];
        readonly bool storm;
        double level,air,flutter,bass,body,sub;
        public RainSynth(Scene scene,double rate) {
            storm=scene.Storm;
            sim=new Simulation(scene);
            impact=OnImpact;
            step=rate/Hz;
            state=(uint)scene.Seed^0xb347af15u;
            if (state==0) state=1;
            for (int i=0;i<voices.Length;i++) voices[i]=new Voice();
        }
        void OnImpact(float x,float size,bool water) {
            // Thin the many small distant hits into the continuous rain bed.
            if (Random()>(water?.032+.094*level:.24)*size*size) return;
            Voice v=voices[0];
            foreach (Voice other in voices) if (other.gain<v.gain) v=other;
            v.pan=.06+.88*x;
            v.gain=size*(.31+.69*Random())*(water?.04+.091*level:.072);
            v.decay=water?.9985+.00076*Random():.991+.006*Random();
            v.phase=v.noise=0;
            v.burst=water?2.9:3.8;
            v.freq=(water?290+Random()*610:1750+Random()*3400)*2*Math.PI/Hz;
            v.slide=water?v.freq*.00056:0;
        }
        static short Pcm(double x) { return (short)(32760*x/(1+Math.Abs(x))); }
        public void Fill(short[] data,int frames) {
            for (int n=0;n<frames;n++,clock++) {
                if (clock%80==0) {
                    sim.Advance(clock*step,impact);
                    level=sim.Level/(1080*.69);
                }
                double common=2*Random()-1;
                air+=.00034*(common-air);
                flutter+=.000085*(air-flutter);
                double envelope=Math.Min(1,clock/23500.0)*(.65+.43*level+flutter*9);
                double l=left.Rain(.55*common+1.61*Random()-.805,level);
                double r=right.Rain(.55*common+1.61*Random()-.805,level);
                // The extra storm impacts come from the shared simulation.
                // Shape the common noise into a soft band of distant thunder
                // without changing the random stream for the other sounds.
                if (storm) { l*=1.26; r*=1.26; }
                bass+=.017*(common-bass);
                body+=.012*(bass-body);
                sub+=.004*(body-sub);
                double roll=1.55*sim.Thunder*(body-sub);
                l+=roll; r+=roll*.93;
                foreach (Voice v in voices) {
                    if (v.gain<.00008) continue;
                    double s=v.Tick(Random()*2-1);
                    l+=s*(1-v.pan); r+=s*v.pan;
                }
                data[n*2]=Pcm(l*envelope);
                data[n*2+1]=Pcm(r*envelope);
            }
        }
    }

    internal sealed unsafe class Sound : IDisposable
    {
        [StructLayout(LayoutKind.Sequential,Pack=2)]
        struct Format {
            public ushort tag,channels;
            public uint rate,bytesPerSecond;
            public ushort blockAlign,bits,extra;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Header {
            public IntPtr data;
            public uint length,recorded;
            public IntPtr user;
            public volatile uint flags;
            public uint loops;
            public IntPtr next,reserved;
        }
        [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr handle,uint device,ref Format fmt,IntPtr callback,IntPtr user,uint flags);
        [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr handle,Header* header,int size);
        [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr handle,Header* header,int size);
        [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr handle);
        [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr handle,Header* header,int size);
        [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr handle);

        const int Frames=1920, Buffers=4;
        readonly RainSynth synth;
        readonly Thread thread;
        readonly ManualResetEvent stop=new ManualResetEvent(false);
        Sound(RainSynth source) {
            synth=source;
            thread=new Thread(Pump) { IsBackground=true, Name="Rain audio" };
        }
        public static Sound Start(Scene scene,double rate) {
            var player=new Sound(new RainSynth(scene,rate));
            player.thread.Start();
            return player;
        }
        void Pump() {
            var fmt=new Format { tag=1,channels=2,rate=RainSynth.Hz,bytesPerSecond=4*RainSynth.Hz,blockAlign=4,bits=16 };
            IntPtr device;
            short[] scratch=new short[Frames*2];
            Header* queue=stackalloc Header[Buffers];
            // No audio endpoint is normal on remote and locked sessions.
            if (waveOutOpen(out device,uint.MaxValue,ref fmt,IntPtr.Zero,IntPtr.Zero,0)!=0) return;
            int prepared=0;
            IntPtr samples=IntPtr.Zero;
            try {
                samples=Marshal.AllocHGlobal(Frames*Buffers*4);
                for (;prepared<Buffers;prepared++) {
                    queue[prepared]=new Header { data=samples+prepared*Frames*4,length=Frames*4 };
                    if (waveOutPrepareHeader(device,queue+prepared,sizeof(Header))!=0) return;
                }
                int current=0;
                while (!stop.WaitOne(0)) {
                    Header* h=queue+current;
                    if ((h->flags&16)!=0) { stop.WaitOne(6); continue; } // WHDR_INQUEUE
                    synth.Fill(scratch,Frames);
                    Marshal.Copy(scratch,0,h->data,scratch.Length);
                    if (waveOutWrite(device,h,sizeof(Header))!=0) return;
                    current=(current+1)%Buffers;
                }
            } finally {
                waveOutReset(device);
                for (int i=0;i<prepared;i++) waveOutUnprepareHeader(device,queue+i,sizeof(Header));
                waveOutClose(device);
                Marshal.FreeHGlobal(samples);
            }
        }
        public void Dispose() {
            stop.Set();
            thread.Join();
            stop.Dispose();
        }

        public static void Export(string path,double seconds,Scene scene,double rate) {
            var synth=new RainSynth(scene,rate);
            int remaining=(int)Math.Round(seconds*RainSynth.Hz);
            short[] samples=new short[Frames*2];
            byte[] bytes=new byte[Frames*4];
            using (var writer=new BinaryWriter(File.Create(path))) {
                writer.Write(0x46464952); writer.Write(36+remaining*4); writer.Write(0x45564157);
                writer.Write(0x20746d66); writer.Write(16); writer.Write((short)1); writer.Write((short)2);
                writer.Write(RainSynth.Hz); writer.Write(RainSynth.Hz*4);
                writer.Write((short)4); writer.Write((short)16);
                writer.Write(0x61746164); writer.Write(remaining*4);
                while (remaining>0) {
                    int n=Math.Min(remaining,Frames);
                    synth.Fill(samples,n);
                    Buffer.BlockCopy(samples,0,bytes,0,n*4);
                    writer.Write(bytes,0,n*4);
                    remaining-=n;
                }
            }
        }
    }
}

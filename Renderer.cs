using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using P = System.IntPtr;

namespace RainyDesktop
{
    // Minimal D3D11 / DXGI binding. Each delegate uses the slot in the named COM
    // interface, including IUnknown. Only the render thread accesses the context.
    internal sealed unsafe class Renderer : IDisposable
    {
        const int BGRA = 87, RGBA = 28, ShaderResource = 8, RenderTarget = 32;
        struct SwapDesc {
            public int width,height,hz,denominator,format,scan,scale,samples,quality,usage,buffers;
            public P window;
            public int windowed,effect,flags;
        }
        struct Texture {
            public int width,height,levels,array,format,samples,quality,usage,bind,cpu,misc;
            public Texture(int w, int h, int format, int flags) : this() {
                width=w; height=h; this.format=format; bind=flags; levels=array=samples=1;
            }
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Mapped { public P data; public int pitch,slice; }

        [DllImport("d3d11.dll")]
        static extern int D3D11CreateDeviceAndSwapChain(P adapter, int driver, P software, int flags,
            int* levels, int count, int sdk, SwapDesc* desc, out P chain, out P device, out int level, out P context);
        [DllImport("d3dcompiler_47.dll")]
        static extern int D3DCompile(byte[] source, P length, string filename, P macros, P include,
            string entry, string profile, int flags, int extra, out P shader, out P error);

        delegate int Create(P self, void* desc, P initial, out P resource);
        delegate int View(P self, P texture, P desc, out P view);
        delegate int MakeShader(P self, P bytes, P size, P linkage, out P shader);
        delegate int CreateState(P self, void* desc, out P sampler);
        delegate P Blob(P self);
        delegate int Adapter(P self, out P adapter);
        delegate int Description(P self, void* desc);
        delegate int Buffer(P self, int index, ref Guid guid, out P buffer);
        delegate int ResizeBuffers(P self, int count, int width, int height, int format, int flags);
        delegate int Present(P self, int sync, int flags);
        delegate void Shader(P self, P shader, P classes, int count);
        delegate void Set(P self, int start, int count, P* objects);
        delegate void Targets(P self, int count, P* targets, P depth);
        delegate void Viewports(P self, int count, float* rect);
        delegate void Topology(P self, int primitive);
        delegate void Update(P self, P dest, int sub, P box, void* data, int pitch, int slice);
        delegate void SingleObject(P self, P obj);
        delegate void Blend(P self,P state,P factors,uint mask);
        delegate void Draw(P self, int vertices, int first);
        delegate void Copy(P self, P dest, P source);
        delegate int Map(P self, P resource, int sub, int type, int flags, out Mapped data);
        delegate void Unmap(P self, P resource, int sub);

        static T Method<T>(P obj, int slot) where T : class {
            P ptr = Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj), slot * P.Size);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(ptr, typeof(T));
        }
        static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }
        static void Release(ref P value) { if (value != P.Zero) { Marshal.Release(value); value=P.Zero; } }

        P device,context,chain,target,rtv,staging,vs,ps,sampler,constants,desktop,noise,wrap;
        P particleVS,particlePS,blendState,sprites,spriteView,waves,waveView;
        readonly Scene scene;
        readonly Simulation sim;
        Blend blend;
        Shader vertex;
        Set vertexResources;
        Targets bind;
        Viewports viewport;
        Shader shader;
        Update update;
        Draw draw;
        Present present;
        int width,height;
        readonly int sourceWidth,sourceHeight;
        public readonly string DeviceName;

        public Renderer(P handle, Size size, Bitmap source, Scene sourceScene) {
            scene=sourceScene;
            sim=new Simulation(scene);
            sourceWidth=source.Width; sourceHeight=source.Height;
            SwapDesc swap = new SwapDesc {width=size.Width,height=size.Height,denominator=1,
                format=BGRA,samples=1,usage=0x20,buffers=2,window=handle,windowed=1};
            int* levels=stackalloc int[4];
            levels[0]=0xb100; levels[1]=0xb000; levels[2]=0xa100; levels[3]=0xa000;
            int level;
            try {
                bool software=false;
                for (int driver=1;;driver=5) {
                    int hr=D3D11CreateDeviceAndSwapChain(P.Zero,driver,P.Zero,0x20,levels,4,7,
                        handle==P.Zero ? null : &swap,out chain,out device,out level,out context);
                    if (hr>=0) break;
                    if (driver==5) Check(hr);
                    software=true;
                }
                DeviceName=software ? "WARP (software)" : GetName();
                update=Method<Update>(context,48);
                draw=Method<Draw>(context,13);
                if (chain!=P.Zero) present=Method<Present>(chain,8);
                bind=Method<Targets>(context,33);
                viewport=Method<Viewports>(context,44);
                shader=Method<Shader>(context,9);
                Resize(size);
                byte[] code;
                using (Stream stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Rain.hlsl"))
                using (var reader=new StreamReader(stream)) code=Encoding.UTF8.GetBytes(reader.ReadToEnd());
                vs=Compile(code,"Vertex","vs_4_0",12);
                ps=Compile(code,"Water","ps_4_0",15);
                vertex=Method<Shader>(context,11);
                vertexResources=Method<Set>(context,25);
                blend=Method<Blend>(context,35);
                particleVS=Compile(code,"ParticleVertex","vs_4_0",12);
                particlePS=Compile(code,"Particle","ps_4_0",15);
                // D3D11_BLEND_DESC, premultiplied alpha.
                int* bd=stackalloc int[66];
                for (int i=0;i<66;i++) bd[i]=0;
                bd[2]=1; bd[3]=bd[6]=2; bd[4]=bd[7]=6; bd[5]=bd[8]=1; bd[9]=15;
                Check(Method<CreateState>(device,20)(device,bd,out blendState));
                sprites=NewTexture(new Texture(2,Simulation.Capacity,2,ShaderResource));
                waves=NewTexture(new Texture(Simulation.Bins,1,2,ShaderResource));
                Check(Method<View>(device,7)(device,sprites,P.Zero,out spriteView));
                Check(Method<View>(device,7)(device,waves,P.Zero,out waveView));
                Method<Shader>(context,9)(context,ps,P.Zero,0);
                Method<Topology>(context,24)(context,4); // triangle list

                int* cb=stackalloc int[6];
                cb[0]=48+Taskbar.Limit*32; cb[1]=0; cb[2]=4; cb[3]=0;
                cb[4]=0; cb[5]=0;
                Check(Method<Create>(device,3)(device,cb,P.Zero,out constants));
                P obj=constants;
                Method<Set>(context,16)(context,0,1,&obj);
                Method<Set>(context,7)(context,0,1,&obj);
                int* sd=stackalloc int[13];
                sd[0]=0x15; sd[1]=3; sd[2]=3; sd[3]=3;
                sd[4]=0; sd[5]=1; sd[6]=1; sd[7]=0;
                sd[8]=0; sd[9]=0; sd[10]=0; sd[11]=0;
                sd[12]=0x7f7fffff;
                Check(Method<CreateState>(device,23)(device,sd,out sampler));
                obj=sampler;
                Method<Set>(context,10)(context,0,1,&obj);

                BitmapData pixels=source.LockBits(new Rectangle(Point.Empty,source.Size),
                    ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
                try { desktop=Upload((void*)pixels.Scan0,pixels.Stride,true); }
                finally { source.UnlockBits(pixels); }
                sd[1]=sd[2]=sd[3]=1;
                Check(Method<CreateState>(device,23)(device,sd,out wrap));
                obj=wrap;
                Method<Set>(context,10)(context,1,1,&obj);
                fixed (byte* bytes=NoiseTile(scene.Seed)) noise=Upload(bytes,256*4,false,256);
                P* resources=stackalloc P[3];
                resources[0]=desktop; resources[1]=noise; resources[2]=waveView;
                Method<Set>(context,8)(context,0,3,resources);
            } catch { Dispose(); throw; }
        }
        string GetName() {
            Guid guid=new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c"); // IDXGIDevice
            P dxgi=P.Zero,adapter=P.Zero;
            try {
                Check(Marshal.QueryInterface(device,ref guid,out dxgi));
                Check(Method<Adapter>(dxgi,7)(dxgi,out adapter));
                byte* desc=stackalloc byte[512];
                Check(Method<Description>(adapter,8)(adapter,desc));
                return new string((char*)desc);
            } finally { Release(ref adapter); Release(ref dxgi); }
        }
        P Compile(byte[] code,string entry,string profile,int slot) {
            P blob,errors,result;
            int hr=D3DCompile(code,(P)code.Length,"Rain.hlsl",P.Zero,P.Zero,entry,profile,
                1<<15,0,out blob,out errors);
            try {
                if (hr<0 && errors!=P.Zero)
                    throw new Exception(Marshal.PtrToStringAnsi(Method<Blob>(errors,3)(errors)));
                Check(hr);
                Check(Method<MakeShader>(device,slot)(device,Method<Blob>(blob,3)(blob),
                    Method<Blob>(blob,4)(blob),P.Zero,out result));
                return result;
            } finally { Release(ref errors); Release(ref blob); }
        }
        P NewTexture(Texture desc) {
            P texture;
            Check(Method<Create>(device,5)(device,&desc,P.Zero,out texture));
            return texture;
        }
        P Upload(void* data,int stride,bool mipmaps,int side=0) {
            Texture desc=new Texture(side==0?sourceWidth:side,side==0?sourceHeight:side,mipmaps?BGRA:RGBA,ShaderResource);
            if (mipmaps) { desc.bind|=RenderTarget; desc.misc=1; desc.levels=0; }
            P tex=NewTexture(desc),view;
            try {
                update(context,tex,0,P.Zero,data,stride,0);
                Check(Method<View>(device,7)(device,tex,P.Zero,out view));
                if (mipmaps) Method<SingleObject>(context,54)(context,view);
                return view;
            } finally { Release(ref tex); }
        }

        public void Resize(Size size) {
            if (size.Width<=0 || size.Height<=0 || (width==size.Width && height==size.Height)) return;
            bool recreate=target!=P.Zero;
            width=size.Width; height=size.Height;

            bind(context,0,null,P.Zero);
            Release(ref rtv); Release(ref target); Release(ref staging);
            if (chain!=P.Zero) {
                if (recreate) Check(Method<ResizeBuffers>(chain,13)(chain,0,width,height,0,0));
                Guid texture=new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
                Check(Method<Buffer>(chain,9)(chain,0,ref texture,out target));
            } else {
                target=NewTexture(new Texture(width,height,BGRA,RenderTarget));
                staging=NewTexture(new Texture(width,height,BGRA,0){usage=3,cpu=0x20000});
            }
            Check(Method<View>(device,9)(device,target,P.Zero,out rtv));
        }

        // Periodic cubic value noise for two components of a normal field.
        // B stores a cellular caustic ridge, A independent foam grain.
        static byte[] NoiseTile(int seed) {
            Random rng=new Random(seed);
            byte[] tile=new byte[256*256*4];
            float[] grid=new float[16*16*2];
            for (int i=0;i<grid.Length;i++) grid[i]=(float)rng.NextDouble();
            for (int y=0;y<256;y++)
            for (int x=0;x<256;x++) {
                int k=(y*256+x)*4, a=x/16,b=y/16;
                float u=x/16f-a,v=y/16f-b;
                float s=u*u*(3-2*u), t=v*v*(3-2*v);
                float first=5, second=5, red=0,green=0;
                for (int j=-1;j<=1;j++)
                for (int i=-1;i<=1;i++) {
                    int p=2*(((b+j)&15)*16+((a+i)&15));
                    float dx=i+.13f+grid[p]*.74f-u,dy=j+.13f+grid[p+1]*.74f-v;
                    float dist=dx*dx+dy*dy;
                    if (dist<first) { second=first; first=dist; }
                    else second=Math.Min(second,dist);
                    if (i<0 || j<0) continue;
                    float weight=(i==0?1-s:s)*(j==0?1-t:t);
                    red+=grid[p]*weight; green+=grid[p+1]*weight;
                }
                tile[k]=(byte)(red*255); tile[k+1]=(byte)(green*255);
                tile[k+2]=(byte)(255*Math.Exp(-13*(second-first)));
                tile[k+3]=(byte)rng.Next(256);
            }
            return tile;
        }

        public void Frame(double seconds) {
            int count=sim.DrawList(seconds);
            fixed (float* values=sim.Surface) update(context,waves,0,P.Zero,values,Simulation.Bins*16,0);
            P view=rtv;
            bind(context,1,&view,P.Zero);
            float* rect=stackalloc float[6];
            rect[0]=rect[1]=rect[4]=0; rect[2]=width; rect[3]=height; rect[5]=1;
            viewport(context,1,rect);
            float* data=stackalloc float[12+Taskbar.Limit*8];
            data[0]=scene.Width; data[1]=1080; data[2]=sim.Time; data[3]=sim.Level;
            data[4]=scene.Width/width; data[5]=1080f/height;
            data[6]=1f/Simulation.Bins; data[7]=scene.Wind;
            data[8]=scene.Storm ? Math.Min(1,sim.Time/scene.Duration*1.4f) : 0;
            data[9]=sim.Flash; data[10]=sim.Floating; data[11]=sim.FloatTop;
            for (int i=0;i<sim.Floats.Length;i++) data[12+i]=sim.Floats[i];
            update(context,constants,0,P.Zero,data,0,0);
            vertex(context,vs,P.Zero,0);
            shader(context,ps,P.Zero,0);
            draw(context,3,0);
            if (count>0) {
                fixed (float* values=sim.Sprites) update(context,sprites,0,P.Zero,values,32,0);
                P resource=spriteView;
                vertexResources(context,3,1,&resource);
                vertex(context,particleVS,P.Zero,0);
                shader(context,particlePS,P.Zero,0);
                blend(context,blendState,P.Zero,0xffffffff);
                draw(context,6*count,0);
                blend(context,P.Zero,P.Zero,0xffffffff);
            }
            if (chain!=P.Zero) Check(present(chain,1,0));
        }
        public string Statistics() { return sim.Statistics(); }
        // Mapping a staging copy waits for all previously submitted GPU work.
        byte[] raw;
        public void Readback(string path,Stream stream=null) {
            Method<Copy>(context,47)(context,staging,target);
            Mapped map;
            Check(Method<Map>(context,14)(context,staging,0,1,0,out map));
            try {
                if (stream!=null) {
                    if (raw==null || raw.Length!=width*height*4) raw=new byte[width*height*4];
                    if (map.pitch==width*4) Marshal.Copy(map.data,raw,0,raw.Length);
                    else for (int y=0;y<height;y++) Marshal.Copy(map.data+y*map.pitch,raw,y*width*4,width*4);
                    stream.Write(raw,0,raw.Length);
                }
                if (path!=null)
                    using (Bitmap image=new Bitmap(width,height,map.pitch,PixelFormat.Format32bppArgb,map.data))
                        image.Save(path,ImageFormat.Png);
            } finally { Method<Unmap>(context,15)(context,staging,0); }
        }
        public void Dispose() {
            Release(ref spriteView); Release(ref sprites); Release(ref waveView); Release(ref waves);
            Release(ref particleVS); Release(ref particlePS); Release(ref blendState);
            Release(ref staging); Release(ref rtv); Release(ref target); Release(ref desktop);
            Release(ref wrap); Release(ref noise); Release(ref constants); Release(ref sampler); Release(ref vs); Release(ref ps);
            Release(ref context); Release(ref chain); Release(ref device);
        }
    }
}

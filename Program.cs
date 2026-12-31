using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly:System.Reflection.AssemblyTitle("Rainy Desktop")]
[assembly:System.Reflection.AssemblyDescription("Rainy Desktop")]
[assembly:System.Reflection.AssemblyVersion("1.0.0.0")]

namespace RainyDesktop
{
    internal sealed class Options
    {
        public bool Full,Configure;
        public IntPtr Parent,Owner;
        public string Image,Report,Wave;
        public double AudioSeconds,VideoSeconds;
        public int Fps;
        public readonly List<KeyValuePair<double,string>> Shots=new List<KeyValuePair<double,string>>();
        public double Rate=1;
        public int? Seed;
        public bool Offline { get { return Shots.Count!=0 || Report!=null || Wave!=null || Fps!=0; } }
        static double Number(string s,double low,double high) {
            double f=double.Parse(s,CultureInfo.InvariantCulture);
            if (!(f>=low && f<=high)) throw new ArgumentException("Invalid value: "+s);
            return f;
        }
        public Options(string[] args,Settings settings) {
            Configure=args.Length==0;
            for (int i=0;i<args.Length;i++) {
                string a=args[i].Trim().ToLowerInvariant();
                if (a.StartsWith("-") && !a.StartsWith("--")) a="/"+a.Substring(1);
                if (a=="/c" || a.StartsWith("/c:")) { Configure=true; if (a.Length>3) Owner=new IntPtr(long.Parse(a.Substring(3))); break; }
                if (a=="/p" || a.StartsWith("/p:")) {
                    Parent=new IntPtr(long.Parse(a.Length>2?a.Substring(3):args[++i]));
                    if (Parent==IntPtr.Zero) throw new ArgumentException("Missing preview handle.");
                    continue;
                }
                switch (a) {
                    case "/s": Full=true; break;
                    case "--windowed": Full=false; break;
                    case "--image": Image=args[++i]; break;
                    case "--screenshot-at":
                        Shots.Add(new KeyValuePair<double,string>(Number(args[++i],0,86400),args[++i]));
                        break;
                    case "--benchmark": Report=args[++i]; break;
                    case "--seed": Seed=int.Parse(args[++i]); break;
                    case "--time-scale": Rate=Number(args[++i],.01,100); break;
                    case "--duration": settings.Duration=(int)Number(args[++i],20,150); break;
                    case "--mute": settings.Mute=true; break;
                    case "--storm": settings.Storm=true; break;
                    case "--no-storm": settings.Storm=false; break;
                    case "--lightning": settings.Lightning=true; break;
                    case "--no-lightning": settings.Lightning=false; break;
                    case "--export-audio":
                        AudioSeconds=Number(args[++i],.01,3600); Wave=args[++i]; break;
                    case "--frames":
                        Fps=(int)Number(args[++i],1,120); VideoSeconds=Number(args[++i],.01,3600); break;
                    default: throw new ArgumentException("Unknown option: "+a);
                }
            }
            if (Parent!=IntPtr.Zero) { Full=false; Rate*=3; }
        }
    }

    internal static class Program
    {
        static bool IsOutput(string arg) {
            switch (arg.Trim().ToLowerInvariant()) {
                case "--screenshot-at": case "--benchmark": case "--frames": case "--export-audio": return true;
                default: return false;
            }
        }
        static Bitmap Source(Options options,Rectangle screen) {
            Bitmap shot;
            if ((options.Offline || options.Parent!=IntPtr.Zero) && options.Image==null) {
                using (Stream stream=typeof(Program).Assembly.GetManifestResourceStream("Sample.png"))
                using (Image sample=Image.FromStream(stream)) return new Bitmap(sample);
            }
            if (options.Image!=null) {
                using (Image file=Image.FromFile(options.Image)) {
                    if (file.Width<3 || file.Height<3 || (long)file.Width*file.Height>33554432)
                        throw new ArgumentException("Please use an image at least 3 pixels across, up to 32 megapixels.");
                    shot=new Bitmap(file.Width,file.Height,PixelFormat.Format32bppArgb);
                    using (Graphics g=Graphics.FromImage(shot)) g.DrawImageUnscaled(file,0,0);
                }
            } else {
                shot=new Bitmap(screen.Width,screen.Height,PixelFormat.Format32bppArgb);
                try {
                    using (Graphics g=Graphics.FromImage(shot))
                        g.CopyFromScreen(screen.Location,Point.Empty,screen.Size,CopyPixelOperation.SourceCopy);
                } catch (System.ComponentModel.Win32Exception) {
                    shot.Dispose();
                    if (options.Full || options.Offline) throw;
                    // Isolated desktops may have no readable screen DC.
                    using (Stream stream=typeof(Program).Assembly.GetManifestResourceStream("Sample.png"))
                    using (Image sample=Image.FromStream(stream))
                        shot=new Bitmap(sample);
                }
            }
            if (options.Parent==IntPtr.Zero || shot.Width<=640) return shot;
            using (shot) {
                Bitmap small=new Bitmap(640,Math.Max(3,640*shot.Height/shot.Width));
                using (Graphics g=Graphics.FromImage(small)) {
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    g.DrawImage(shot,0,0,small.Width,small.Height);
                }
                return small;
            }
        }

        [STAThread]
        static int Main(string[] args) {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try {
                bool offline=Array.Exists(args,IsOutput);
                Settings settings=offline?new Settings():Settings.Load();
                var opt=new Options(args,settings);
                if (opt.Configure && opt.Offline) throw new ArgumentException("Choose configuration or offline output.");
                if (opt.Configure) { settings.Edit(opt.Owner); return 0; }
                Point mouse=opt.Offline?Point.Empty:Cursor.Position;
                Rectangle bounds=opt.Offline?Rectangle.Empty:Screen.PrimaryScreen.Bounds;
                using (Bitmap source=Source(opt,bounds)) {
                    int seed=opt.Seed ?? (opt.Offline?28:Environment.TickCount);
                    Stopwatch watch=Stopwatch.StartNew();
                    var scene=new Scene(source,seed,settings);
                    long build=watch.ElapsedMilliseconds;
                    if (opt.Offline) {
                        if (opt.Wave!=null)
                            Sound.Export(opt.Wave,opt.AudioSeconds,scene,opt.Rate);
                        if (opt.Fps==0 && opt.Report==null && opt.Shots.Count==0) return 0;
                        Size size=opt.Fps==0?source.Size:new Size(1280,Math.Max(2,2*(int)Math.Round(640.0*source.Height/source.Width)));
                        using (var renderer=new Renderer(IntPtr.Zero,size,source,scene)) {
                            if (opt.Fps!=0) using (Stream stream=Console.OpenStandardOutput()) {
                                for (int i=0;i<opt.Fps*opt.VideoSeconds;i++) {
                                    renderer.Frame(i*opt.Rate/opt.Fps);
                                    renderer.Readback(null,stream);
                                }
                            }
                            var stats=new System.Text.StringBuilder();
                            foreach (var shot in opt.Shots) {
                                renderer.Frame(shot.Key*opt.Rate);
                                renderer.Readback(shot.Value);
                                if (opt.Report!=null) stats.AppendLine(renderer.Statistics());
                            }
                            if (opt.Report!=null) {
                                stats.AppendLine(scene.Description);
                                renderer.Frame(settings.Duration*.5);
                                renderer.Readback(null);
                                const int count=180;
                                watch.Restart();
                                for (int i=0;i<count;i++)
                                    renderer.Frame(settings.Duration*.5+(i+1)/60.0);
                                renderer.Readback(null);
                                watch.Stop();
                                File.WriteAllText(opt.Report,string.Format(CultureInfo.InvariantCulture,
                                    "{0}\r\n{1} x {2}, seed {3}, duration {4}s\r\nScene analysis {5} ms\r\n{6} consecutive offscreen frames in {7:F3} s = {8:F1} fps (incl. final readback)\r\n",
                                    renderer.DeviceName,size.Width,size.Height,seed,settings.Duration,build,
                                    count,watch.Elapsed.TotalSeconds,count/watch.Elapsed.TotalSeconds)+stats.ToString());
                            }
                        }
                    } else {
                        using (var form=new Saver(opt,settings,bounds,mouse,source,scene))
                            Application.Run(form);
                    }
                }
                return 0;
            } catch (Exception e) {
                Console.Error.WriteLine(e.ToString());
                if (Array.Exists(args,a=>a=="--windowed") && !Array.Exists(args,IsOutput))
                    MessageBox.Show(e.Message,"Rainy Desktop",MessageBoxButtons.OK,MessageBoxIcon.Error);
                return 1;
            }
        }
    }

    internal sealed class Saver : Form
    {
        [DllImport("user32.dll")] static extern IntPtr SetParent(IntPtr child,IntPtr parent);
        [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr child);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd,int index,int value);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd,int index);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd,out Rectangle rect);
        [DllImport("user32.dll")] static extern bool PeekMessage(out NativeMessage m,IntPtr hwnd,int min,int max,int remove);
        [DllImport("wtsapi32.dll")] static extern bool WTSRegisterSessionNotification(IntPtr hwnd,int flags);
        [DllImport("wtsapi32.dll")] static extern bool WTSUnRegisterSessionNotification(IntPtr hwnd);
        [StructLayout(LayoutKind.Sequential,Size=48)] struct NativeMessage {}

        readonly Options opt;
        readonly Settings settings;
        readonly Point initial;
        readonly Renderer engine;
        readonly Scene scene;
        Sound sound;
        readonly Stopwatch clock=new Stopwatch();
        bool hidden,registered,running;
        bool Preview { get { return opt.Parent!=IntPtr.Zero; } }
        protected override bool ShowWithoutActivation { get { return Preview; } }

        public Saver(Options options,Settings config,Rectangle screen,Point mouse,Bitmap source,Scene scene) {
            this.scene=scene;
            opt=options; settings=config; initial=mouse;
            Text="Rainy Desktop";
            SetStyle(ControlStyles.Opaque|ControlStyles.AllPaintingInWmPaint|ControlStyles.UserPaint,true);
            if (opt.Full || Preview) {
                StartPosition=FormStartPosition.Manual;
                FormBorderStyle=FormBorderStyle.None;
                ShowInTaskbar=false;
                TopMost=opt.Full;
                if (Preview) {
                    Rectangle rect;
                    if (!GetClientRect(opt.Parent,out rect)) throw new ArgumentException("Invalid preview window.");
                    Bounds=rect;
                    int style=GetWindowLong(Handle,-16);
                    SetWindowLong(Handle,-16,(style&0x7fffffff)|0x40000000);
                    SetParent(Handle,opt.Parent);
                    if (GetParent(Handle)!=opt.Parent) throw new Exception("Preview parenting failed.");
                    Location=Point.Empty;
                } else Bounds=screen;
            } else {
                StartPosition=FormStartPosition.CenterScreen;
                double zoom=Math.Min(.76*screen.Width/source.Width,.76*screen.Height/source.Height);
                ClientSize=new Size(Math.Max(160,(int)(source.Width*zoom)),Math.Max(90,(int)(source.Height*zoom)));
            }
            engine=new Renderer(Handle,ClientSize,source,scene);
            engine.Frame(0);
        }

        protected override void OnShown(EventArgs e) {
            base.OnShown(e);
            if (opt.Full) {
                Cursor.Hide(); hidden=true;
                registered=WTSRegisterSessionNotification(Handle,0);
                Activate();
            }
            if (!Preview && !settings.Mute)
                sound=Sound.Start(scene,opt.Rate);
            clock.Start();
            running=true;
            Application.Idle+=Render;
        }
        void Render(object sender,EventArgs args) {
            NativeMessage message;
            while (running && !PeekMessage(out message,IntPtr.Zero,0,0,0)) {
                double start=clock.Elapsed.TotalSeconds;
                if (opt.Full) {
                    Point p=Cursor.Position;
                    if (Math.Abs(p.X-initial.X)>4 || Math.Abs(p.Y-initial.Y)>4) { Close(); return; }
                }
                if (Preview) {
                    Rectangle rect;
                    if (!GetClientRect(opt.Parent,out rect)) { Close(); return; }
                    if (rect.Size!=ClientSize) Size=rect.Size;
                }
                if (WindowState==FormWindowState.Minimized || ClientSize.Width<=0 || ClientSize.Height<=0) {
                    Thread.Sleep(50); continue;
                }
                engine.Resize(ClientSize);
                engine.Frame(start*opt.Rate);
                int rest=(int)((Preview ? 33 : 0)-(clock.Elapsed.TotalSeconds-start)*1000);
                if (rest>0) Thread.Sleep(rest);
            }
        }
        protected override void WndProc(ref Message m) {
            if (running && !Preview) {
                bool key=m.Msg==0x100 || m.Msg==0x104;
                bool click=m.Msg==0x201 || m.Msg==0x204 || m.Msg==0x207 || m.Msg==0x20b || m.Msg==0x20a;
                bool locked=m.Msg==0x2b1 && m.WParam.ToInt32()==7;
                if (opt.Full ? key || click || locked || (m.Msg==0x1c && m.WParam==IntPtr.Zero)
                             : key && m.WParam.ToInt32()==27) {
                    Close(); return;
                }
            }
            base.WndProc(ref m);
        }
        protected override void OnHandleDestroyed(EventArgs e) {
            if (registered) { WTSUnRegisterSessionNotification(Handle); registered=false; }
            running=false;
            Application.Idle-=Render;
            base.OnHandleDestroyed(e);
            if (opt!=null && Preview) Application.ExitThread();
        }
        protected override void Dispose(bool disposing) {
            if (disposing) {
                running=false;
                Application.Idle-=Render;
                if (hidden) { Cursor.Show(); hidden=false; }
                if (sound!=null) { sound.Dispose(); sound=null; }
                if (engine!=null) engine.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
